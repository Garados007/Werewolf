namespace W5Logic.GrammarCheck.Tests;

internal enum SymbolKind
{
    Terminal,
    Nonterminal,
    /// <summary>A zero-width lookahead on one terminal (<c>&amp;t</c>); removed by
    /// <see cref="Bnf.EliminateLookahead"/> before the grammar goes to the LR builder.</summary>
    Lookahead,
}

internal readonly record struct Symbol(SymbolKind Kind, string Name)
{
    public static Symbol T(string name) => new(SymbolKind.Terminal, name);

    public static Symbol N(string name) => new(SymbolKind.Nonterminal, name);

    public override string ToString() => Kind == SymbolKind.Lookahead ? "&" + Name : Name;
}

/// <summary>
/// Why a shift-reduce conflict on the ε production of an optional item is wanted: the item is
/// greedy because its alternative is marked with <c>prefer</c>.
/// </summary>
internal sealed record GreedyOptional(string Description, Symbol Item);

internal sealed class Production(string head, List<Symbol> members)
{
    public string Head { get; } = head;

    public List<Symbol> Members { get; set; } = members;

    /// <summary>Set on the ε production of an optional item inside a <c>prefer</c>
    /// alternative.</summary>
    public GreedyOptional? Greedy { get; init; }

    /// <summary>A contextual keyword read as a name (<c>Name|contextual → 'word'</c>).</summary>
    public bool ContextualName { get; init; }

    public override string ToString()
        => $"{Head} → {(Members.Count == 0 ? "ε" : string.Join(" ", Members))}";
}

/// <param name="Rule">the Pratt rule</param>
/// <param name="Level">0 for the operands, 1 for the operator that binds tightest, …</param>
internal sealed record PrattLevel(string Rule, int Level);

internal sealed class Nonterminal(string name)
{
    public string Name { get; } = name;

    public List<Production> Productions { get; } = [];

    /// <summary>The level of a Pratt rule this nonterminal is (also for its restricted and
    /// lookahead variants).</summary>
    public PrattLevel? Pratt { get; init; }
}

/// <summary>
/// A set of terminals a restricted nonterminal may start with: the listed ones, or all but the
/// listed ones.
/// </summary>
internal sealed record Restriction(bool Exclude, IReadOnlyList<string> Terminals)
{
    public static Restriction Only(IEnumerable<string> terminals) => new(false, [.. terminals.Distinct().Order(StringComparer.Ordinal)]);

    public static Restriction Except(IEnumerable<string> terminals) => new(true, [.. terminals.Distinct().Order(StringComparer.Ordinal)]);

    public bool Allows(string terminal) => Terminals.Contains(terminal) != Exclude;

    public override string ToString() => (Exclude ? "!{" : "&{") + string.Join(",", Terminals) + "}";
}

/// <summary>
/// A context-free grammar in plain BNF: nonterminals with productions of terminals and
/// nonterminals. It is the common ground between the w5logic grammar model and the LR builder.
/// </summary>
internal sealed class Bnf
{
    private readonly Dictionary<string, Nonterminal> nonterminals = new(StringComparer.Ordinal);
    private readonly List<Nonterminal> order = [];
    private readonly Dictionary<string, Nonterminal> restricted = new(StringComparer.Ordinal);
    private Dictionary<string, HashSet<string>> first = new(StringComparer.Ordinal);
    private HashSet<string> nullable = new(StringComparer.Ordinal);

    public required string Start { get; init; }

    public IReadOnlyList<Nonterminal> Nonterminals => order;

    public IEnumerable<Production> Productions => order.SelectMany(x => x.Productions);

    public Nonterminal this[string name] => nonterminals[name];

    public bool Contains(string name) => nonterminals.ContainsKey(name);

    public Nonterminal Add(string name, PrattLevel? pratt = null)
    {
        if (nonterminals.ContainsKey(name))
            throw new InvalidOperationException($"nonterminal '{name}' exists twice");
        var nonterminal = new Nonterminal(name) { Pratt = pratt };
        nonterminals[name] = nonterminal;
        order.Add(nonterminal);
        return nonterminal;
    }

    /// <summary>A name that is not used yet: <paramref name="name"/>, else with a number.</summary>
    public string FreeName(string name)
    {
        if (!nonterminals.ContainsKey(name))
            return name;
        for (int i = 2; ; i++)
            if (!nonterminals.ContainsKey($"{name}#{i}"))
                return $"{name}#{i}";
    }

    // ------------------------------------------------------------ FIRST and nullable

    /// <summary>
    /// Computes FIRST and nullable of every nonterminal. A lookahead symbol has zero width: it is
    /// nullable and adds nothing to FIRST.
    /// </summary>
    public void Analyze()
    {
        first = order.ToDictionary(x => x.Name, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        nullable = new HashSet<string>(StringComparer.Ordinal);
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (var production in Productions)
            {
                var set = first[production.Head];
                var all = true;
                foreach (var member in production.Members)
                {
                    if (member.Kind == SymbolKind.Lookahead)
                        continue;
                    if (member.Kind == SymbolKind.Terminal)
                    {
                        changed |= set.Add(member.Name);
                        all = false;
                        break;
                    }
                    foreach (var terminal in first[member.Name])
                        changed |= set.Add(terminal);
                    if (!nullable.Contains(member.Name))
                    {
                        all = false;
                        break;
                    }
                }
                if (all)
                    changed |= nullable.Add(production.Head);
            }
        }
    }

    public bool IsNullable(Symbol symbol)
        => symbol.Kind == SymbolKind.Lookahead || (symbol.Kind == SymbolKind.Nonterminal && nullable.Contains(symbol.Name));

    public IReadOnlySet<string> First(Symbol symbol)
        => symbol.Kind switch
        {
            SymbolKind.Terminal => new HashSet<string>([symbol.Name], StringComparer.Ordinal),
            SymbolKind.Nonterminal => first[symbol.Name],
            _ => new HashSet<string>(StringComparer.Ordinal),
        };

    /// <summary>FIRST of a sequence, and whether the whole sequence is nullable.</summary>
    public (HashSet<string> First, bool Nullable) First(IEnumerable<Symbol> sequence)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var symbol in sequence)
        {
            result.UnionWith(First(symbol));
            if (!IsNullable(symbol))
                return (result, false);
        }
        return (result, true);
    }

    // ------------------------------------------------------------ restriction

    /// <summary>
    /// Restricts a sequence to the inputs that start with a terminal the restriction allows.
    /// A nullable symbol at the start is split: the sequence with its non-empty forms
    /// (restricted), and the rest of the sequence on its own (the symbol derives nothing).
    /// </summary>
    /// <returns>the restricted forms of the sequence: the sequence itself if all its starts are
    /// allowed, none if no start is</returns>
    /// <exception cref="NotSupportedException">the whole sequence is nullable: whether it starts
    /// with an allowed terminal would depend on what follows it</exception>
    public List<List<Symbol>> Restrict(List<Symbol> sequence, Restriction restriction)
    {
        if (First(sequence).Nullable)
            throw new NotSupportedException($"can't restrict '{string.Join(" ", sequence)}' to {restriction}: it can be empty");
        return RestrictNonEmpty(sequence, restriction);
    }

    /// <summary>The non-empty forms of a sequence that start with an allowed terminal.</summary>
    private List<List<Symbol>> RestrictNonEmpty(List<Symbol> sequence, Restriction restriction)
    {
        if (sequence.Count == 0)
            return [];
        var head = First(sequence[0]);
        var result = new List<List<Symbol>>();
        if (head.All(restriction.Allows) && !IsNullable(sequence[0]))
            result.Add(sequence);
        else if (head.Any(restriction.Allows))
            result.Add([RestrictNonterminal(sequence[0].Name, restriction), .. sequence.Skip(1)]);
        if (IsNullable(sequence[0]))
            result.AddRange(RestrictNonEmpty([.. sequence.Skip(1)], restriction));
        return result;
    }

    /// <summary>A copy of a nonterminal with its non-empty forms that start with an allowed
    /// terminal.</summary>
    private Symbol RestrictNonterminal(string name, Restriction restriction)
    {
        var key = name + restriction;
        if (restricted.TryGetValue(key, out var existing))
            return Symbol.N(existing.Name);
        var source = nonterminals[name];
        var copy = Add(FreeName(key), source.Pratt);
        restricted[key] = copy;
        first[copy.Name] = [.. first[name].Where(restriction.Allows)];
        foreach (var production in source.Productions)
        {
            foreach (var members in RestrictNonEmpty(production.Members, restriction))
                copy.Productions.Add(new Production(copy.Name, members) { Greedy = production.Greedy, ContextualName = production.ContextualName });
        }
        return Symbol.N(copy.Name);
    }

    // ------------------------------------------------------------ lookahead

    /// <summary>
    /// Removes the zero-width lookahead symbols <c>&amp;t</c>, which may only end a production;
    /// a lookahead on several tokens is one production per token. For each token <c>t</c> and
    /// each nonterminal <c>N</c> that can end with <c>&amp;t</c>, <c>N</c> keeps only the forms
    /// that don't, and a variant <c>N@t</c> holds the forms that end with the lookahead (the
    /// lookahead removed). <c>N@t</c> is used exactly where the input after <c>N</c> starts with
    /// <c>t</c>: in front of the literal <c>t</c>, or in front of the forms of the following
    /// symbols that start with <c>t</c> (<see cref="Restrict"/>). The lookahead then holds by
    /// construction. Everywhere else it can't hold, so those forms are left out. A nonterminal
    /// left without any form is removed with every production that uses it.
    /// </summary>
    /// <exception cref="NotSupportedException">a lookahead that is not at the end of a production,
    /// or a place where the rest of the production can be empty (whether <c>t</c> follows would
    /// depend on the enclosing rules)</exception>
    public void EliminateLookahead()
    {
        Analyze();
        var terminals = Productions.SelectMany(x => x.Members).Where(x => x.Kind == SymbolKind.Lookahead).Select(x => x.Name).Distinct().ToList();
        foreach (var production in Productions)
        {
            for (int i = 0; i < production.Members.Count - 1; i++)
                if (production.Members[i].Kind == SymbolKind.Lookahead)
                    throw new NotSupportedException($"a lookahead must end the production: {production}");
        }
        foreach (var t in terminals)
        {
            var lookahead = new Symbol(SymbolKind.Lookahead, t);
            // the nonterminals that can end with &t
            var ending = new HashSet<string>(StringComparer.Ordinal);
            for (bool changed = true; changed;)
            {
                changed = false;
                foreach (var production in Productions)
                {
                    if (production.Members.Count > 0 && production.Members[^1] is var last
                        && (last == lookahead || (last.Kind == SymbolKind.Nonterminal && ending.Contains(last.Name))))
                        changed |= ending.Add(production.Head);
                }
            }
            var variants = ending.ToDictionary(x => x, x => Add(FreeName($"{x}@{t}"), nonterminals[x].Pratt), StringComparer.Ordinal);
            foreach (var name in ending)
            {
                var nonterminal = nonterminals[name];
                foreach (var production in nonterminal.Productions)
                {
                    if (production.Members.Count == 0)
                        continue;
                    var last = production.Members[^1];
                    if (last == lookahead)
                        variants[name].Productions.Add(new Production(variants[name].Name, production.Members[..^1]));
                    else if (last.Kind == SymbolKind.Nonterminal && ending.Contains(last.Name))
                        variants[name].Productions.Add(new Production(variants[name].Name, [.. production.Members[..^1], Symbol.N(variants[last.Name].Name)]));
                }
                _ = nonterminal.Productions.RemoveAll(x => x.Members.Count > 0 && x.Members[^1] == lookahead);
            }
            Analyze();
            // N in front of input that starts with t: N@t can stand there too
            foreach (var production in Productions.ToList())
            {
                for (int i = 0; i < production.Members.Count - 1; i++)
                {
                    if (production.Members[i].Kind != SymbolKind.Nonterminal || !ending.Contains(production.Members[i].Name))
                        continue;
                    var rest = production.Members.Skip(i + 1).ToList();
                    var (set, isNullable) = First(rest);
                    if (isNullable)
                        throw new NotSupportedException($"&{t} after {production.Members[i]} depends on what follows {production.Head}: {production}");
                    if (!set.Contains(t))
                        continue;
                    foreach (var restricted in Restrict(rest, Restriction.Only([t])))
                        nonterminals[production.Head].Productions.Add(new Production(production.Head, [.. production.Members.Take(i), Symbol.N(variants[production.Members[i].Name].Name), .. restricted]));
                }
            }
        }
        RemoveEmpty();
        Analyze();
    }

    /// <summary>Removes the nonterminals without productions and every production that uses
    /// one.</summary>
    private void RemoveEmpty()
    {
        for (bool changed = true; changed;)
        {
            var empty = order.Where(x => x.Productions.Count == 0).Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
            changed = false;
            foreach (var nonterminal in order)
                changed |= nonterminal.Productions.RemoveAll(x => x.Members.Any(m => m.Kind == SymbolKind.Nonterminal && empty.Contains(m.Name))) > 0;
        }
        if (nonterminals[Start].Productions.Count == 0)
            throw new NotSupportedException("the start rule has no form without a lookahead");
    }

    /// <summary>The nonterminals reachable from the start.</summary>
    public IReadOnlyList<Nonterminal> Reachable()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { Start };
        var queue = new Queue<string>([Start]);
        while (queue.TryDequeue(out var name))
        {
            foreach (var member in nonterminals[name].Productions.SelectMany(x => x.Members))
                if (member.Kind == SymbolKind.Nonterminal && seen.Add(member.Name))
                    queue.Enqueue(member.Name);
        }
        return [.. order.Where(x => seen.Contains(x.Name))];
    }
}
