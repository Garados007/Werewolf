using System;
using System.Collections.Generic;
using System.Linq;
using W5Logic.GrammarGen.Resolve;

namespace W5Logic.GrammarGen.Automata;

/// <summary>
/// A nondeterministic automaton over character classes (Thompson construction). State 0 is the
/// start state; <see cref="Accept"/> maps an accepting state to the index of its token.
/// </summary>
internal sealed class Nfa
{
    public List<List<int>> Epsilon { get; } = [];

    public List<List<(int Class, int To)>> Edges { get; } = [];

    public Dictionary<int, int> Accept { get; } = [];

    /// <summary>The token each state belongs to (-1 for the start state).</summary>
    public List<int> Owner { get; } = [];

    /// <summary>The token of the states added next.</summary>
    public int CurrentOwner { get; set; } = -1;

    public int AddState()
    {
        Epsilon.Add([]);
        Edges.Add([]);
        Owner.Add(CurrentOwner);
        return Epsilon.Count - 1;
    }

    public SortedSet<int> Closure(IEnumerable<int> states)
    {
        var result = new SortedSet<int>(states);
        var stack = new Stack<int>(result);
        while (stack.Count > 0)
        {
            foreach (var next in Epsilon[stack.Pop()])
                if (result.Add(next))
                    stack.Push(next);
        }
        return result;
    }
}

/// <summary>
/// A deterministic automaton over character classes: <c>Next[state][class]</c> is the next
/// state or -1 (no transition). <see cref="Accept"/> is the token index of a state or -1.
/// </summary>
internal sealed class Dfa
{
    public required IReadOnlyList<CharSet> Classes { get; init; }

    public required List<int[]> Next { get; init; }

    public required List<int> Accept { get; init; }

    public int Start { get; init; }

    /// <summary>
    /// For every state: it is inside a delimited token (one with a non-greedy pattern, like a
    /// block comment) that isn't finished yet. Reaching the end of the input there makes the rest
    /// one bad token: an unterminated comment, not a row of punctuation.
    /// </summary>
    public List<bool> Unterminated { get; set; } = [];

    public int StateCount => Next.Count;

    /// <summary>The class of a character, or -1 if no token uses it.</summary>
    public int ClassOf(char c)
    {
        for (int i = 0; i < Classes.Count; i++)
            if (Classes[i].Contains(c))
                return i;
        return -1;
    }

    /// <summary>
    /// The reference semantics of the lexer (the emitted code must agree): the longest match from
    /// <paramref name="position"/>. Returns the token index and length, or token -1 when no
    /// token matches; then the length is the length of the bad token: the longest prefix the
    /// automaton could read (at least one character, unknown characters in a row together).
    /// </summary>
    public (int Token, int Length) Match(string text, int position)
    {
        int state = Start;
        int lastToken = -1, lastEnd = position, furthest = position;
        int i = position;
        while (i < text.Length)
        {
            var cls = ClassOf(text[i]);
            var next = cls < 0 ? -1 : Next[state][cls];
            if (next < 0)
                break;
            state = next;
            i++;
            furthest = i;
            if (Accept[state] >= 0)
            {
                lastToken = Accept[state];
                lastEnd = i;
            }
        }
        if (i == text.Length && furthest > lastEnd && Unterminated.Count > 0 && Unterminated[state])
            return (-1, furthest - position);
        if (lastToken >= 0)
            return (lastToken, lastEnd - position);
        if (furthest > position)
            return (-1, furthest - position);
        // unknown characters: the ones in a row that can't start any token
        int end = position + 1;
        while (end < text.Length && StartsNothing(text[end]))
            end++;
        return (-1, end - position);
    }

    public bool StartsNothing(char c)
    {
        var cls = ClassOf(c);
        return cls < 0 || Next[Start][cls] < 0;
    }
}

/// <summary>
/// Builds the lexer automaton of a grammar: token patterns → NFA → DFA (subset construction) →
/// minimal DFA (Hopcroft). Priority: when several tokens match the same longest text, the token
/// with the lower <see cref="TokenDef.Priority"/> wins (keywords, then tokens in file order). A
/// token with a non-greedy pattern (<c>*?</c>, <c>+?</c>) ends at its shortest match: once it
/// accepts, its own paths stop; other tokens can still continue (longest match).
/// </summary>
internal sealed class LexerAutomaton
{
    private readonly ResolvedGrammar grammar;
    private readonly DiagnosticBag diagnostics;

    /// <summary>The tokens of the automaton (trivia and doc tokens included), by priority.</summary>
    public List<TokenDef> Tokens { get; }

    public Dfa Dfa { get; private set; } = null!;

    /// <summary>Before minimization, for the tests.</summary>
    public Dfa Unminimized { get; private set; } = null!;

    /// <summary>The token each contextual keyword is lexed as (an identifier token).</summary>
    public Dictionary<string, TokenDef> ContextualBase { get; } = new(StringComparer.Ordinal);

    private LexerAutomaton(ResolvedGrammar grammar, DiagnosticBag diagnostics)
    {
        this.grammar = grammar;
        this.diagnostics = diagnostics;
        Tokens = [.. grammar.Tokens.OrderBy(x => x.Priority)];
    }

    /// <summary>More states than this after the subset construction is an error (some patterns
    /// grow exponentially, e.g. <c>(a|b)* a (a|b)(a|b)...</c>).</summary>
    public const int MaxStates = 20000;

    public static LexerAutomaton Build(ResolvedGrammar grammar, DiagnosticBag diagnostics, System.Threading.CancellationToken cancellation = default)
    {
        var automaton = new LexerAutomaton(grammar, diagnostics);
        automaton.Run(cancellation);
        return automaton;
    }

    private void Run(System.Threading.CancellationToken cancellation)
    {
        var classes = CharSet.Partition(Tokens.SelectMany(x => CharSets(x.Pattern, 0)));
        var nonGreedy = Tokens.Select(x => HasNonGreedy(x.Pattern, 0)).ToList();
        var nfa = BuildNfa(classes);
        if (Determinize(nfa, classes, nonGreedy, cancellation) is not { } dfa)
        {
            diagnostics.Error("GG0303", Tokens.Count > 0 ? Tokens[0].Span : default, $"the token patterns need more than {MaxStates} automaton states; simplify them");
            Unminimized = Dfa = new Dfa { Classes = classes, Next = [new int[classes.Count]], Accept = [-1], Start = 0 };
            return;
        }
        Unminimized = dfa;
        Dfa = Minimize(Unminimized);
        Unminimized.Unterminated = Unterminated(Unminimized, nonGreedy);
        Dfa.Unterminated = Unterminated(Dfa, nonGreedy);

        // checks on the result
        var accepted = new HashSet<int>(Dfa.Accept.Where(x => x >= 0));
        for (int t = 0; t < Tokens.Count; t++)
        {
            if (nfa.Closure([0]).Any(s => nfa.Accept.TryGetValue(s, out var tok) && tok == t))
                diagnostics.Error("GG0301", Tokens[t].Span, $"token '{Tokens[t].Name}' can match the empty text");
            else if (!accepted.Contains(t))
                diagnostics.Error("GG0300", Tokens[t].Span, $"token '{Tokens[t].Name}' is never produced: every text it matches is matched by a token with higher priority (keywords first, then file order)");
        }
        foreach (var word in grammar.Contextual)
        {
            var (token, length) = Dfa.Match(word, 0);
            if (token < 0 || length != word.Length || Tokens[token].IsKeyword || Tokens[token].Role != TokenRole.Token)
                diagnostics.Error("GG0302", grammar.ContextualSpans[word], $"the contextual keyword '{word}' must be lexed as one token that is not a keyword (e.g. an identifier)");
            else ContextualBase[word] = Tokens[token];
        }
    }

    /// <summary>
    /// The states from which an accepting state of a non-greedy token can be reached, and that
    /// don't accept that token themselves.
    /// </summary>
    private static List<bool> Unterminated(Dfa dfa, List<bool> nonGreedy)
    {
        var reaches = Enumerable.Range(0, dfa.StateCount).Select(s => dfa.Accept[s] >= 0 && nonGreedy[dfa.Accept[s]]).ToList();
        var changed = true;
        while (changed)
        {
            changed = false;
            for (int s = 0; s < dfa.StateCount; s++)
            {
                if (reaches[s])
                    continue;
                if (dfa.Next[s].Any(t => t >= 0 && reaches[t]))
                {
                    reaches[s] = true;
                    changed = true;
                }
            }
        }
        return [.. Enumerable.Range(0, dfa.StateCount).Select(s => reaches[s] && s != dfa.Start && !(dfa.Accept[s] >= 0 && nonGreedy[dfa.Accept[s]]))];
    }

    // ------------------------------------------------------------ patterns

    private Regex? Fragment(string name)
        => grammar.Fragments.TryGetValue(name, out var fragment) ? fragment.Pattern : null;

    /// <summary>Guard against fragment cycles (reported by the resolver).</summary>
    private const int MaxDepth = 64;

    private IEnumerable<CharSet> CharSets(Regex regex, int depth)
    {
        if (depth > MaxDepth)
            yield break;
        switch (regex)
        {
            case RegexLiteral literal:
                foreach (var c in literal.Text)
                    yield return CharSet.Single(c);
                break;
            case RegexClass cls:
                yield return cls.Set;
                break;
            case RegexReference reference:
                if (Fragment(reference.Name.Text) is { } fragment)
                    foreach (var set in CharSets(fragment, depth + 1))
                        yield return set;
                break;
            case RegexSequence seq:
                foreach (var set in seq.Items.SelectMany(x => CharSets(x, depth)))
                    yield return set;
                break;
            case RegexChoice choice:
                foreach (var set in choice.Options.SelectMany(x => CharSets(x, depth)))
                    yield return set;
                break;
            case RegexRepeat repeat:
                foreach (var set in CharSets(repeat.Item, depth))
                    yield return set;
                break;
        }
    }

    private bool HasNonGreedy(Regex regex, int depth) => depth <= MaxDepth && regex switch
    {
        RegexRepeat repeat => !repeat.Greedy || HasNonGreedy(repeat.Item, depth),
        RegexSequence seq => seq.Items.Any(x => HasNonGreedy(x, depth)),
        RegexChoice choice => choice.Options.Any(x => HasNonGreedy(x, depth)),
        RegexReference reference => Fragment(reference.Name.Text) is { } f && HasNonGreedy(f, depth + 1),
        _ => false,
    };

    // ------------------------------------------------------------ NFA

    private Nfa BuildNfa(List<CharSet> classes)
    {
        var nfa = new Nfa();
        var start = nfa.AddState();
        for (int t = 0; t < Tokens.Count; t++)
        {
            nfa.CurrentOwner = t;
            var (s, e) = Build(nfa, classes, Tokens[t].Pattern, 0);
            nfa.Epsilon[start].Add(s);
            nfa.Accept[e] = t;
        }
        return nfa;
    }

    private static IEnumerable<int> ClassesOf(List<CharSet> classes, CharSet set)
    {
        for (int i = 0; i < classes.Count; i++)
            if (classes[i].Overlaps(set))
                yield return i;
    }

    /// <returns>start and end state of the fragment</returns>
    private (int Start, int End) Build(Nfa nfa, List<CharSet> classes, Regex regex, int depth)
    {
        int start = nfa.AddState();
        int end;
        switch (regex)
        {
            case RegexLiteral literal:
                end = start;
                foreach (var c in literal.Text)
                {
                    var next = nfa.AddState();
                    foreach (var cls in ClassesOf(classes, CharSet.Single(c)))
                        nfa.Edges[end].Add((cls, next));
                    end = next;
                }
                break;
            case RegexClass set:
                end = nfa.AddState();
                foreach (var cls in ClassesOf(classes, set.Set))
                    nfa.Edges[start].Add((cls, end));
                break;
            case RegexReference reference:
                end = nfa.AddState();
                if (depth <= MaxDepth && Fragment(reference.Name.Text) is { } fragment)
                {
                    var (s, e) = Build(nfa, classes, fragment, depth + 1);
                    nfa.Epsilon[start].Add(s);
                    nfa.Epsilon[e].Add(end);
                }
                break;
            case RegexSequence seq:
                end = start;
                foreach (var item in seq.Items)
                {
                    var (s, e) = Build(nfa, classes, item, depth);
                    nfa.Epsilon[end].Add(s);
                    end = e;
                }
                break;
            case RegexChoice choice:
                end = nfa.AddState();
                foreach (var option in choice.Options)
                {
                    var (s, e) = Build(nfa, classes, option, depth);
                    nfa.Epsilon[start].Add(s);
                    nfa.Epsilon[e].Add(end);
                }
                break;
            case RegexRepeat repeat:
                {
                    end = nfa.AddState();
                    var (s, e) = Build(nfa, classes, repeat.Item, depth);
                    nfa.Epsilon[start].Add(s);
                    nfa.Epsilon[e].Add(end);
                    if (repeat.Min == 0)
                        nfa.Epsilon[start].Add(end);
                    if (repeat.Unbounded)
                        nfa.Epsilon[e].Add(s);
                    break;
                }
            default:
                throw new InvalidOperationException(regex.GetType().Name);
        }
        return (start, end);
    }

    // ------------------------------------------------------------ DFA

    /// <returns><c>null</c> if the automaton gets more than <see cref="MaxStates"/> states</returns>
    private static Dfa? Determinize(Nfa nfa, List<CharSet> classes, List<bool> nonGreedy, System.Threading.CancellationToken cancellation)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var sets = new List<SortedSet<int>>();
        var next = new List<int[]>();
        var accept = new List<int>();
        int Add(SortedSet<int> set)
        {
            var key = string.Join(",", set);
            if (ids.TryGetValue(key, out var id))
                return id;
            id = sets.Count;
            ids[key] = id;
            sets.Add(set);
            next.Add([.. Enumerable.Repeat(-1, classes.Count)]);
            var tokens = set.Where(nfa.Accept.ContainsKey).Select(x => nfa.Accept[x]).ToList();
            accept.Add(tokens.Count == 0 ? -1 : tokens.Min());
            return id;
        }
        _ = Add(nfa.Closure([0]));
        for (int d = 0; d < sets.Count; d++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (sets.Count > MaxStates)
                return null;
            // a non-greedy token ends as soon as it accepts: its paths stop here
            var finished = new HashSet<int>(sets[d]
                .Where(x => nfa.Accept.TryGetValue(x, out var t) && nonGreedy[t])
                .Select(x => nfa.Accept[x]));
            for (int cls = 0; cls < classes.Count; cls++)
            {
                var targets = new List<int>();
                foreach (var state in sets[d].Where(x => !finished.Contains(nfa.Owner[x])))
                    foreach (var (c, to) in nfa.Edges[state])
                        if (c == cls)
                            targets.Add(to);
                if (targets.Count > 0)
                    next[d][cls] = Add(nfa.Closure(targets));
            }
        }
        return new Dfa { Classes = classes, Next = next, Accept = accept, Start = 0 };
    }

    /// <summary>
    /// Hopcroft's partition refinement. The missing transitions go to an implicit dead state
    /// (index <c>n</c>), which is dropped again at the end.
    /// </summary>
    internal static Dfa Minimize(Dfa dfa)
    {
        int n = dfa.StateCount;
        int classCount = dfa.Classes.Count;
        int dead = n;
        int Target(int state, int cls) => state == dead ? dead : dfa.Next[state][cls] is var t && t >= 0 ? t : dead;

        // inverse transitions
        var inverse = new List<int>[n + 1, classCount];
        for (int s = 0; s <= n; s++)
            for (int c = 0; c < classCount; c++)
                inverse[s, c] = [];
        for (int s = 0; s <= n; s++)
            for (int c = 0; c < classCount; c++)
                inverse[Target(s, c), c].Add(s);

        // initial partition: by accepted token (the dead state is not accepting)
        var blockOf = new int[n + 1];
        var blocks = new List<HashSet<int>>();
        foreach (var group in Enumerable.Range(0, n + 1).GroupBy(s => s == dead ? -1 : dfa.Accept[s]).OrderBy(g => g.Key))
        {
            foreach (var s in group)
                blockOf[s] = blocks.Count;
            blocks.Add([.. group]);
        }
        var work = new Queue<(int Block, int Class)>();
        var inWork = new HashSet<(int, int)>();
        for (int b = 0; b < blocks.Count; b++)
            for (int c = 0; c < classCount; c++)
                if (inWork.Add((b, c)))
                    work.Enqueue((b, c));

        while (work.Count > 0)
        {
            var (splitter, cls) = work.Dequeue();
            _ = inWork.Remove((splitter, cls));
            // states with a transition on cls into the splitter
            var predecessors = new HashSet<int>();
            foreach (var s in blocks[splitter])
                foreach (var p in inverse[s, cls])
                    _ = predecessors.Add(p);
            foreach (var b in predecessors.Select(p => blockOf[p]).Distinct().ToList())
            {
                var inside = blocks[b].Where(predecessors.Contains).ToList();
                if (inside.Count == blocks[b].Count)
                    continue;
                // split b into inside / outside; the new block gets the smaller part
                var outside = blocks[b].Where(x => !predecessors.Contains(x)).ToList();
                var smaller = inside.Count <= outside.Count ? inside : outside;
                var newBlock = blocks.Count;
                blocks.Add([.. smaller]);
                foreach (var s in smaller)
                {
                    _ = blocks[b].Remove(s);
                    blockOf[s] = newBlock;
                }
                for (int c = 0; c < classCount; c++)
                {
                    if (inWork.Contains((b, c)))
                    {
                        if (inWork.Add((newBlock, c)))
                            work.Enqueue((newBlock, c));
                    }
                    else
                    {
                        var add = blocks[b].Count <= blocks[newBlock].Count ? b : newBlock;
                        if (inWork.Add((add, c)))
                            work.Enqueue((add, c));
                    }
                }
            }
        }

        // number the blocks in the order they are reached from the start (stable output)
        var number = new Dictionary<int, int>();
        var order = new List<int>();
        var queue = new Queue<int>();
        var deadBlock = blockOf[dead];
        number[blockOf[dfa.Start]] = 0;
        order.Add(blockOf[dfa.Start]);
        queue.Enqueue(blockOf[dfa.Start]);
        while (queue.Count > 0)
        {
            var b = queue.Dequeue();
            var representative = blocks[b].First();
            for (int c = 0; c < classCount; c++)
            {
                var target = blockOf[Target(representative, c)];
                if (target == deadBlock || number.ContainsKey(target))
                    continue;
                number[target] = order.Count;
                order.Add(target);
                queue.Enqueue(target);
            }
        }
        var next = new List<int[]>();
        var accept = new List<int>();
        foreach (var b in order)
        {
            var representative = blocks[b].First();
            var row = new int[classCount];
            for (int c = 0; c < classCount; c++)
            {
                var target = blockOf[Target(representative, c)];
                row[c] = target == deadBlock ? -1 : number[target];
            }
            next.Add(row);
            accept.Add(dfa.Accept[representative]);
        }
        return new Dfa { Classes = dfa.Classes, Next = next, Accept = accept, Start = 0 };
    }
}
