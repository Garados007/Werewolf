using System;
using System.Collections.Generic;
using System.Linq;
using W5Logic.GrammarGen.Resolve;

namespace W5Logic.GrammarGen.Analysis;

/// <summary>
/// A set of terminals: token names and contextual keywords (<c>ctx:word</c>). A contextual
/// keyword is lexed as an identifier, but at a decision the parser checks its text first, so it
/// counts as a terminal of its own.
/// </summary>
internal sealed class TerminalSet : SortedSet<string>
{
    public TerminalSet() : base(StringComparer.Ordinal) { }

    public TerminalSet(IEnumerable<string> items) : base(items, StringComparer.Ordinal) { }

    public static string Contextual(string word) => "ctx:" + word;
}

internal enum AlternativeShape
{
    /// <summary>An ordinary alternative (an operand of a Pratt rule).</summary>
    Primary,
    /// <summary><c>op R</c></summary>
    Prefix,
    /// <summary><c>R op R</c></summary>
    Infix,
    /// <summary><c>R op</c></summary>
    Postfix,
}

/// <summary>
/// An alternative of a Pratt rule (a rule with an alternative that starts with itself).
/// </summary>
/// <param name="Precedence">operator alternatives in file order: 1 binds tightest; 0 for
/// primary alternatives</param>
/// <param name="Operator">the items between the leading and the trailing operand (prefix: before
/// the operand; postfix: after it)</param>
internal sealed record PrattAlternative(Alternative Alternative, AlternativeShape Shape, int Precedence, IReadOnlyList<Syntax> Operator);

/// <summary>
/// Nullable, FIRST and FOLLOW of every rule, the Pratt rules, and every LL(1) conflict of the
/// grammar. All conflicts are reported, not only the first.
/// </summary>
internal sealed class GrammarAnalysis
{
    private readonly ResolvedGrammar grammar;
    private readonly DiagnosticBag diagnostics;
    private readonly Dictionary<string, bool> nullable = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TerminalSet> first = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TerminalSet> follow = new(StringComparer.Ordinal);

    /// <summary>The end of the input; in FOLLOW of the start rule.</summary>
    public const string EndOfFile = "EndOfFile";

    public Dictionary<string, IReadOnlyList<PrattAlternative>> Pratt { get; } = new(StringComparer.Ordinal);

    private readonly LineMap? lines;

    private GrammarAnalysis(ResolvedGrammar grammar, DiagnosticBag diagnostics, LineMap? lines)
    {
        this.grammar = grammar;
        this.diagnostics = diagnostics;
        this.lines = lines;
    }

    /// <param name="lines">resolves lines for messages that name a second place</param>
    public static GrammarAnalysis Analyze(ResolvedGrammar grammar, DiagnosticBag diagnostics, LineMap? lines = null)
    {
        var analysis = new GrammarAnalysis(grammar, diagnostics, lines);
        analysis.Run();
        return analysis;
    }

    public bool IsNullable(string rule) => nullable[rule];

    public TerminalSet First(string rule) => first[rule];

    public TerminalSet Follow(string rule) => follow[rule];

    private void Run()
    {
        if (grammar.Rules.Count == 0)
            return;
        FindPrattRules();
        foreach (var rule in grammar.Rules)
        {
            nullable[rule.Name] = false;
            first[rule.Name] = [];
            follow[rule.Name] = [];
        }
        ComputeFirst();
        ComputeFollow();
        CheckLeftRecursion();
        foreach (var rule in grammar.Rules)
            CheckRule(rule);
    }

    // ------------------------------------------------------------ helpers

    private Symbol? SymbolOf(Syntax syntax)
        => grammar.Symbols.TryGetValue(syntax, out var symbol) ? symbol : null;

    private static Syntax Unlabel(Syntax syntax)
        => syntax is SyntaxLabel label ? Unlabel(label.Item) : syntax;

    private bool IsRule(Syntax syntax, string rule)
        => Unlabel(syntax) is SyntaxReference reference && SymbolOf(reference) is RuleSymbol { Rule.Name: var name } && name == rule;

    private string Describe(string terminal)
    {
        if (terminal.StartsWith("ctx:", StringComparison.Ordinal))
            return $"'{terminal.Substring(4)}' (contextual)";
        if (terminal == EndOfFile)
            return "the end of the file";
        var token = grammar.Tokens.FirstOrDefault(x => x.Name == terminal);
        return token?.Literal is { } literal ? $"'{literal}'" : terminal;
    }

    private string DescribeList(IEnumerable<string> terminals)
    {
        var list = terminals.ToList();
        var shown = string.Join(", ", list.Take(3).Select(Describe));
        return list.Count > 3 ? $"{shown} (and {list.Count - 3} more)" : shown;
    }

    // ------------------------------------------------------------ Pratt rules

    private void FindPrattRules()
    {
        foreach (var rule in grammar.Rules)
        {
            var alternatives = rule.Declaration.Alternatives;
            if (!alternatives.Any(x => x.Body.AsSequence() is { Count: > 0 } items && IsRule(items[0], rule.Name)))
                continue;
            var result = new List<PrattAlternative>();
            int precedence = 0;
            foreach (var alternative in alternatives)
            {
                var items = alternative.Body.AsSequence();
                var leading = IsRule(items[0], rule.Name);
                var trailing = items.Count > 1 && IsRule(items[^1], rule.Name);
                var shape = (leading, trailing) switch
                {
                    (true, true) => AlternativeShape.Infix,
                    (true, false) => AlternativeShape.Postfix,
                    (false, true) => AlternativeShape.Prefix,
                    _ => AlternativeShape.Primary,
                };
                IReadOnlyList<Syntax> op = shape switch
                {
                    AlternativeShape.Infix => [.. items.Skip(1).Take(items.Count - 2)],
                    AlternativeShape.Postfix => [.. items.Skip(1)],
                    AlternativeShape.Prefix => [.. items.Take(items.Count - 1)],
                    _ => [],
                };
                if (shape != AlternativeShape.Primary && op.Count == 0)
                {
                    diagnostics.Error("GG0204", alternative.Span, $"this alternative of the Pratt rule '{rule.Name}' has no operator");
                    continue;
                }
                if (shape == AlternativeShape.Primary && alternative.Associativity != Associativity.Left)
                    diagnostics.Error("GG0204", alternative.Span, "right and nonassoc are only for operator alternatives (R op R)");
                if (shape is AlternativeShape.Prefix or AlternativeShape.Postfix && alternative.Associativity == Associativity.NonAssoc)
                    diagnostics.Error("GG0204", alternative.Span, "nonassoc is only for infix alternatives (R op R)");
                result.Add(new PrattAlternative(alternative, shape, shape == AlternativeShape.Primary ? 0 : ++precedence, op));
            }
            Pratt[rule.Name] = result;
        }
    }

    // ------------------------------------------------------------ FIRST and nullable

    /// <summary>
    /// FIRST of a sequence of items, and whether all of them are nullable.
    /// </summary>
    internal (TerminalSet First, bool Nullable) FirstOfSequence(IEnumerable<Syntax> items)
    {
        var result = new TerminalSet();
        foreach (var item in items)
        {
            var (f, n) = FirstOf(item);
            result.UnionWith(f);
            if (!n)
                return (result, false);
        }
        return (result, true);
    }

    internal (TerminalSet First, bool Nullable) FirstOf(Syntax syntax)
    {
        switch (syntax)
        {
            case SyntaxLabel label:
                return FirstOf(label.Item);
            case SyntaxSequence seq:
                return FirstOfSequence(seq.Items);
            case SyntaxChoice choice:
                {
                    var result = new TerminalSet();
                    var anyNullable = false;
                    foreach (var option in choice.Options)
                    {
                        var (f, n) = FirstOf(option);
                        result.UnionWith(f);
                        anyNullable |= n;
                    }
                    return (result, anyNullable);
                }
            case SyntaxRepeat repeat:
                {
                    var (f, n) = FirstOf(repeat.Item);
                    return (f, n || repeat.Kind != RepeatKind.OneOrMore);
                }
            case SyntaxLookahead lookahead:
                // the tokens it needs; checked by the parser like an item, so not empty
                return (FirstOf(lookahead.Item).First, false);
            default:
                return SymbolOf(syntax) switch
                {
                    TokenSymbol token => (new TerminalSet([token.Token.Name]), false),
                    ContextualSymbol ctx => (new TerminalSet([TerminalSet.Contextual(ctx.Word)]), false),
                    RuleSymbol rule => (new TerminalSet(first[rule.Rule.Name]), nullable[rule.Rule.Name]),
                    // an unresolved name was reported already
                    _ => (new TerminalSet(), false),
                };
        }
    }

    /// <summary>The alternatives that decide FIRST: all of a normal rule, the operand
    /// alternatives (primary and prefix) of a Pratt rule.</summary>
    private IEnumerable<Alternative> StartAlternatives(RuleDef rule)
        => Pratt.TryGetValue(rule.Name, out var pratt)
            ? pratt.Where(x => x.Shape is AlternativeShape.Primary or AlternativeShape.Prefix).Select(x => x.Alternative)
            : rule.Declaration.Alternatives;

    private void ComputeFirst()
    {
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var rule in grammar.Rules)
            {
                var set = first[rule.Name];
                var isNullable = nullable[rule.Name];
                foreach (var alternative in StartAlternatives(rule))
                {
                    var (f, n) = FirstOf(alternative.Body);
                    foreach (var t in f)
                        changed |= set.Add(t);
                    if (n && !isNullable)
                    {
                        isNullable = true;
                        changed = true;
                    }
                }
                nullable[rule.Name] = isNullable;
            }
        }
    }

    // ------------------------------------------------------------ FOLLOW

    /// <summary>
    /// FOLLOW of every rule. The operators of a Pratt rule after its own leading operand are not
    /// added to its FOLLOW: the Pratt loop consumes them, they never end the rule.
    /// </summary>
    private void ComputeFollow()
    {
        follow[grammar.Start.Name].Add(EndOfFile);
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var rule in grammar.Rules)
            {
                if (Pratt.TryGetValue(rule.Name, out var pratt))
                {
                    changed |= AddPrattFollow(rule.Name, pratt);
                    continue;
                }
                foreach (var alternative in rule.Declaration.Alternatives)
                    changed |= AddFollow(alternative.Body.AsSequence(), follow[rule.Name]);
            }
        }
    }

    /// <summary>
    /// The first tokens of the operators of a Pratt rule (infix and postfix): they can come
    /// right after any operand.
    /// </summary>
    internal TerminalSet OperatorFirst(IReadOnlyList<PrattAlternative> pratt)
        => new(pratt.Where(x => x.Shape is AlternativeShape.Infix or AlternativeShape.Postfix)
            .SelectMany(x => FirstOfSequence(x.Operator).First));

    /// <summary>
    /// What can follow the items inside a Pratt rule: an operand can be followed by what follows
    /// the rule and by every operator. The leading and trailing operands are the rule itself and
    /// add nothing (the operators are not in the rule's own FOLLOW: the Pratt loop takes them).
    /// </summary>
    private bool AddPrattFollow(string rule, IReadOnlyList<PrattAlternative> pratt)
    {
        var afterOperand = new TerminalSet(follow[rule]);
        afterOperand.UnionWith(OperatorFirst(pratt));
        var changed = false;
        foreach (var alternative in pratt)
        {
            var items = alternative.Alternative.Body.AsSequence();
            changed |= alternative.Shape switch
            {
                // the inner items are followed by the trailing operand
                AlternativeShape.Infix => AddFollow([.. items.Skip(1).Take(items.Count - 2)], first[rule]),
                AlternativeShape.Prefix => AddFollow([.. items.Take(items.Count - 1)], first[rule]),
                AlternativeShape.Postfix => AddFollow([.. items.Skip(1)], afterOperand),
                _ => AddFollow(items, afterOperand),
            };
        }
        return changed;
    }

    /// <summary>Adds the FOLLOW contributions of the items of a sequence that is followed by
    /// <paramref name="after"/>.</summary>
    private bool AddFollow(IReadOnlyList<Syntax> items, TerminalSet after)
    {
        var changed = false;
        for (int i = 0; i < items.Count; i++)
        {
            var (restFirst, restNullable) = FirstOfSequence(items.Skip(i + 1));
            var itemFollow = new TerminalSet(restFirst);
            if (restNullable)
                itemFollow.UnionWith(after);
            changed |= AddFollowOf(items[i], itemFollow);
        }
        return changed;
    }

    private bool AddFollowOf(Syntax syntax, TerminalSet after)
    {
        switch (syntax)
        {
            case SyntaxLabel label:
                return AddFollowOf(label.Item, after);
            case SyntaxSequence seq:
                return AddFollow(seq.Items, after);
            case SyntaxChoice choice:
                return choice.Options.Aggregate(false, (c, o) => AddFollowOf(o, after) | c);
            case SyntaxRepeat { Separator: { } separator } list:
                {
                    // item (sep item)* sep?: an item is followed by a separator or the end, a
                    // separator by an item or the end
                    var afterItem = new TerminalSet(after);
                    afterItem.UnionWith(FirstOf(separator).First);
                    var afterSeparator = new TerminalSet(after);
                    afterSeparator.UnionWith(FirstOf(list.Item).First);
                    return AddFollowOf(list.Item, afterItem) | AddFollowOf(separator, afterSeparator);
                }
            case SyntaxRepeat repeat:
                {
                    var inner = new TerminalSet(after);
                    if (repeat.Kind != RepeatKind.Optional)
                        inner.UnionWith(FirstOf(repeat.Item).First);
                    return AddFollowOf(repeat.Item, inner);
                }
            case SyntaxLookahead:
                return false;
            default:
                if (SymbolOf(syntax) is RuleSymbol { Rule.Name: var name })
                {
                    var before = follow[name].Count;
                    follow[name].UnionWith(after);
                    return follow[name].Count != before;
                }
                return false;
        }
    }

    // ------------------------------------------------------------ left recursion

    /// <summary>
    /// Left recursion is only allowed as the leading operand of a Pratt rule. Any other way a
    /// rule can start with itself (also through other rules or nullable items) is an error.
    /// </summary>
    private void CheckLeftRecursion()
    {
        // rule -> rules it can start with, with the place of the reference
        var edges = new Dictionary<string, List<(string Rule, TextSpan Span)>>(StringComparer.Ordinal);
        foreach (var rule in grammar.Rules)
        {
            var list = edges[rule.Name] = [];
            foreach (var alternative in rule.Declaration.Alternatives)
            {
                IEnumerable<Syntax> items = alternative.Body.AsSequence();
                if (Pratt.ContainsKey(rule.Name) && IsRule(items.First(), rule.Name))
                    items = items.Skip(1);
                CollectLeading(items, list);
            }
        }
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in grammar.Rules)
        {
            // search a path back to the rule
            var path = FindPath(rule.Name, rule.Name, edges, []);
            if (path is null || !reported.Add(string.Join(",", path.Select(x => x.Rule).OrderBy(x => x, StringComparer.Ordinal))))
                continue;
            var cycle = string.Join(" -> ", path.Select(x => x.Rule).Prepend(rule.Name));
            diagnostics.Error("GG0202", path[0].Span, $"left recursion: {cycle}; only an alternative of a Pratt rule may start with the rule itself (R op R)");
        }
    }

    private void CollectLeading(IEnumerable<Syntax> items, List<(string, TextSpan)> list)
    {
        foreach (var item in items)
        {
            CollectLeadingOf(item, list);
            if (!FirstOf(item).Nullable)
                return;
        }
    }

    private void CollectLeadingOf(Syntax syntax, List<(string, TextSpan)> list)
    {
        switch (syntax)
        {
            case SyntaxLabel label:
                CollectLeadingOf(label.Item, list);
                break;
            case SyntaxSequence seq:
                CollectLeading(seq.Items, list);
                break;
            case SyntaxChoice choice:
                foreach (var option in choice.Options)
                    CollectLeadingOf(option, list);
                break;
            case SyntaxRepeat repeat:
                CollectLeadingOf(repeat.Item, list);
                break;
            case SyntaxLookahead:
                break;
            default:
                if (SymbolOf(syntax) is RuleSymbol { Rule.Name: var name })
                    list.Add((name, syntax.Span));
                break;
        }
    }

    private static List<(string Rule, TextSpan Span)>? FindPath(string from, string target,
        Dictionary<string, List<(string Rule, TextSpan Span)>> edges, HashSet<string> visited)
    {
        if (!visited.Add(from))
            return null;
        foreach (var edge in edges[from])
        {
            if (edge.Rule == target)
                return [edge];
            if (FindPath(edge.Rule, target, edges, visited) is { } rest)
                return [edge, .. rest];
        }
        return null;
    }

    // ------------------------------------------------------------ explanations

    /// <summary>
    /// An example of why the first clashing token can follow: if it comes from the FOLLOW of the
    /// current rule, the place where it follows the rule, e.g. " (';' follows Expr in rule Let,
    /// line 12)", through other rules if needed. Empty if the token comes from the rule itself.
    /// </summary>
    private string Explain(IEnumerable<string> clash)
    {
        var token = clash.First();
        if (currentRule is null || !follow[currentRule.Name].Contains(token))
            return "";
        var chain = FollowPlace(currentRule.Name, token, new HashSet<string>(StringComparer.Ordinal));
        return chain is null ? "" : $" ({chain})";
    }

    private string? FollowPlace(string rule, string token, HashSet<string> visited)
    {
        if (!visited.Add(rule))
            return null;
        if (rule == grammar.Start.Name && token == EndOfFile)
            return $"the file can end after {rule}";
        string? viaOther = null;
        foreach (var other in grammar.Rules)
        {
            foreach (var alternative in other.Declaration.Alternatives)
            {
                foreach (var (items, index) in References(alternative.Body, rule))
                {
                    var (restFirst, restNullable) = FirstOfSequence(items.Skip(index + 1));
                    if (restFirst.Contains(token))
                        return $"{Describe(token)} follows {rule} in rule {other.Name}, line {Line(items[index].Span)}";
                    if (restNullable && viaOther is null && follow[other.Name].Contains(token)
                        && FollowPlace(other.Name, token, visited) is { } deeper)
                        viaOther = $"{rule} ends rule {other.Name}, line {Line(items[index].Span)}; {deeper}";
                }
            }
        }
        return viaOther;
    }

    /// <summary>Every sequence (with the index) that has a reference to the rule as an item.</summary>
    private IEnumerable<(IReadOnlyList<Syntax> Items, int Index)> References(Syntax syntax, string rule)
    {
        var items = syntax.AsSequence();
        for (int i = 0; i < items.Count; i++)
        {
            var item = Unlabel(items[i]);
            while (item is SyntaxRepeat { Separator: null } repeat)
                item = Unlabel(repeat.Item);
            if (IsRule(item, rule))
                yield return (items, i);
            else if (item is not SyntaxReference and not SyntaxLiteral)
                foreach (var nested in NestedBodies(item).SelectMany(x => References(x, rule)))
                    yield return nested;
        }
    }

    private static IEnumerable<Syntax> NestedBodies(Syntax syntax) => syntax switch
    {
        SyntaxChoice choice => choice.Options,
        SyntaxSequence seq => [seq],
        SyntaxRepeat repeat => repeat.Separator is { } separator ? [repeat.Item, separator] : [repeat.Item],
        SyntaxLabel label => [label.Item],
        _ => [],
    };

    // ------------------------------------------------------------ LL(1) conflicts

    /// <summary>The rule being checked, for the explanation of FOLLOW conflicts.</summary>
    private RuleDef? currentRule;

    /// <summary>Inside an alternative with <c>@prefer</c>: a token that can start an optional
    /// or repeated item or follow it enters the item (greedy) instead of being an error.</summary>
    private bool greedy;

    /// <summary>The <c>@prefer</c> alternatives that resolved a conflict.</summary>
    private readonly HashSet<Alternative> preferUsed = [];

    private Alternative? currentAlternative;

    /// <summary>A "start or follow" conflict: resolved (greedy) inside a <c>@prefer</c>
    /// alternative, otherwise an error.</summary>
    private bool Greedy()
    {
        if (greedy && currentAlternative is not null)
            _ = preferUsed.Add(currentAlternative);
        return greedy;
    }

    private void CheckRule(RuleDef rule)
    {
        currentRule = rule;
        var ruleFollow = follow[rule.Name];
        var alternatives = rule.Declaration.Alternatives;
        if (Pratt.TryGetValue(rule.Name, out var pratt))
            CheckPratt(rule, pratt, ruleFollow);
        else
        {
            CheckChoice($"rule '{rule.Name}'", [.. alternatives.Select(x => (x.Body, x.Span))], ruleFollow,
                [.. alternatives.Select(x => x.Prefer)], alternatives);
            foreach (var alternative in alternatives)
                CheckAlternative(alternative, () => Check(alternative.Body, ruleFollow));
        }
        foreach (var alternative in alternatives.Where(x => x.Prefer && !preferUsed.Contains(x)))
            diagnostics.Warning("GG0205", alternative.Span, "prefer has no effect: this alternative has no conflict to resolve");
    }

    private void CheckAlternative(Alternative alternative, Action check)
    {
        (greedy, currentAlternative) = (alternative.Prefer, alternative);
        check();
        (greedy, currentAlternative) = (false, null);
    }

    private void CheckPratt(RuleDef rule, IReadOnlyList<PrattAlternative> pratt, TerminalSet ruleFollow)
    {
        var operands = pratt.Where(x => x.Shape is AlternativeShape.Primary or AlternativeShape.Prefix).ToList();
        if (operands.Count == 0)
            diagnostics.Error("GG0204", rule.Declaration.Name.Span, $"the Pratt rule '{rule.Name}' has no alternative that doesn't start with itself");
        CheckChoice($"rule '{rule.Name}'", operands.Select(x => (x.Alternative.Body, x.Alternative.Span)).ToList(), ruleFollow);

        // the operators after an operand decide the Pratt loop
        var operators = pratt.Where(x => x.Shape is AlternativeShape.Infix or AlternativeShape.Postfix).ToList();
        var seen = new List<(PrattAlternative Alt, TerminalSet First)>();
        foreach (var op in operators)
        {
            var (opFirst, opNullable) = FirstOfSequence(op.Operator);
            if (opNullable)
                diagnostics.Error("GG0204", op.Alternative.Span, $"the operator of this alternative of '{rule.Name}' can be empty");
            foreach (var (other, otherFirst) in seen)
            {
                var both = opFirst.Intersect(otherFirst).ToList();
                if (both.Count > 0)
                    diagnostics.Error("GG0200", op.Alternative.Span, $"LL(1) conflict in the Pratt rule '{rule.Name}': this operator and the one in line {Line(other.Alternative.Span)} both start with {DescribeList(both)}");
            }
            seen.Add((op, opFirst));
            var clash = opFirst.Intersect(ruleFollow).ToList();
            if (clash.Count > 0 && op.Alternative.Prefer)
                _ = preferUsed.Add(op.Alternative);
            else if (clash.Count > 0)
                diagnostics.Error("GG0201", op.Alternative.Span, $"LL(1) conflict in the Pratt rule '{rule.Name}': {DescribeList(clash)} can continue the expression (this operator) or follow it{Explain(clash)}");
        }
        var afterOperand = new TerminalSet(ruleFollow);
        afterOperand.UnionWith(OperatorFirst(pratt));
        foreach (var alternative in pratt)
        {
            var items = alternative.Alternative.Body.AsSequence();
            // the inner items, followed by what follows the alternative
            IEnumerable<Syntax> inner = alternative.Shape switch
            {
                AlternativeShape.Infix => items.Skip(1).Take(items.Count - 2),
                AlternativeShape.Postfix => items.Skip(1),
                AlternativeShape.Prefix => items.Take(items.Count - 1),
                _ => items,
            };
            var after = alternative.Shape is AlternativeShape.Infix or AlternativeShape.Prefix ? first[rule.Name] : afterOperand;
            CheckAlternative(alternative.Alternative, () => CheckSequence([.. inner], after));
        }
    }

    /// <summary>Line of a span, for messages that point to a second place.</summary>
    private int Line(TextSpan span) => lines?.Position(span.Start).Line ?? 0;

    private void Check(Syntax syntax, TerminalSet after)
    {
        switch (syntax)
        {
            case SyntaxLabel label:
                Check(label.Item, after);
                break;
            case SyntaxSequence seq:
                CheckSequence(seq.Items, after);
                break;
            case SyntaxChoice choice:
                CheckChoice("this group", choice.Options.Select(x => (x, x.Span)).ToList(), after);
                foreach (var option in choice.Options)
                    Check(option, after);
                break;
            case SyntaxLookahead lookahead:
                CheckLookahead(lookahead);
                break;
            case SyntaxRepeat { Separator: { } separator } list:
                {
                    var (itemFirst, itemNullable) = FirstOf(list.Item);
                    var (separatorFirst, separatorNullable) = FirstOf(separator);
                    if (itemNullable)
                        diagnostics.Error("GG0203", list.Item.Span, "an item of a separated list can't be empty");
                    if (separatorNullable)
                        diagnostics.Error("GG0203", separator.Span, "the separator of a list can't be empty");
                    var clash = separatorFirst.Intersect(after).ToList();
                    if (clash.Count > 0 && !Greedy())
                        diagnostics.Error("GG0201", separator.Span, $"LL(1) conflict: {DescribeList(clash)} can be the separator of this list or follow the list{Explain(clash)}");
                    clash = [.. itemFirst.Intersect(after)];
                    if (clash.Count > 0 && !Greedy())
                        diagnostics.Error("GG0201", list.Item.Span, $"LL(1) conflict: {DescribeList(clash)} can start the next item of this list or follow the list{Explain(clash)}");
                    var afterItem = new TerminalSet(after);
                    afterItem.UnionWith(separatorFirst);
                    var afterSeparator = new TerminalSet(after);
                    afterSeparator.UnionWith(itemFirst);
                    Check(list.Item, afterItem);
                    Check(separator, afterSeparator);
                    break;
                }
            case SyntaxRepeat repeat:
                {
                    var (bodyFirst, bodyNullable) = FirstOf(repeat.Item);
                    if (bodyNullable)
                        diagnostics.Error("GG0203", repeat.Span, "the repeated or optional item can be empty, so the parser can't decide whether to enter it");
                    if (repeat.Item.Descendants().Any(x => x is SyntaxLookahead))
                        diagnostics.Error("GG0206", repeat.Span, "a lookahead (&) can't be repeated or optional");
                    var clash = bodyFirst.Intersect(after).ToList();
                    if (clash.Count > 0 && !Greedy())
                        diagnostics.Error("GG0201", repeat.Span, $"LL(1) conflict: {DescribeList(clash)} can start this {Kind(repeat.Kind)} item or follow it{Explain(clash)}");
                    var inner = new TerminalSet(after);
                    if (repeat.Kind != RepeatKind.Optional)
                        inner.UnionWith(bodyFirst);
                    Check(repeat.Item, inner);
                    break;
                }
        }
    }

    /// <summary>A lookahead stands for tokens: a token, a keyword, or a choice of them.</summary>
    private void CheckLookahead(SyntaxLookahead lookahead)
    {
        var parts = lookahead.Item.Descendants().ToList();
        if (parts.Any(x => x is not (SyntaxChoice or SyntaxLiteral or SyntaxReference))
            || parts.Any(x => x is SyntaxLiteral or SyntaxReference && SymbolOf(x) is not (TokenSymbol or ContextualSymbol)))
            diagnostics.Error("GG0206", lookahead.Span, "a lookahead (&) stands for tokens: a token or a choice of tokens");
    }

    private static string Kind(RepeatKind kind) => kind switch
    {
        RepeatKind.Optional => "optional",
        _ => "repeated",
    };

    private void CheckSequence(IReadOnlyList<Syntax> items, TerminalSet after)
    {
        for (int i = 0; i < items.Count; i++)
        {
            if (i < items.Count - 1 && items[i] is SyntaxLookahead lookahead)
            {
                // `&x rest`: the next token is x, so x must be able to start the rest
                var (rest, restEmpty) = FirstOfSequence(items.Skip(i + 1));
                if (restEmpty)
                    rest.UnionWith(after);
                if (FirstOf(lookahead).First.Any(x => !rest.Contains(x)))
                    diagnostics.Error("GG0206", lookahead.Span, "this lookahead (&) can never match: its tokens can't start what follows it");
            }
            else if (i < items.Count - 1 && items[i].Descendants().Any(x => x is SyntaxLookahead))
                diagnostics.Error("GG0206", items[i].Span, "a lookahead (&) inside a group must be at the end of the sequence");
            var (restFirst, restNullable) = FirstOfSequence(items.Skip(i + 1));
            var itemFollow = new TerminalSet(restFirst);
            if (restNullable)
                itemFollow.UnionWith(after);
            Check(items[i], itemFollow);
        }
    }

    /// <summary>
    /// The options of a choice must start with different terminals; at most one may be empty,
    /// and what can follow the choice must not start another option.
    /// </summary>
    /// <param name="prefer">per option: it wins on the tokens it shares with later options</param>
    private void CheckChoice(string where, IReadOnlyList<(Syntax Body, TextSpan Span)> options, TerminalSet after, IReadOnlyList<bool>? prefer = null,
        IReadOnlyList<Alternative>? alternatives = null)
    {
        var firsts = options.Select(x => FirstOf(x.Body)).ToList();
        for (int i = 0; i < options.Count; i++)
        {
            for (int j = 0; j < i; j++)
            {
                var both = firsts[i].First.Intersect(firsts[j].First).ToList();
                if (prefer is not null && prefer[j])
                {
                    if (both.Count > 0 && alternatives is not null)
                        _ = preferUsed.Add(alternatives[j]);
                    continue;
                }
                if (both.Count > 0)
                    diagnostics.Error("GG0200", options[i].Span, $"LL(1) conflict in {where}: this alternative and the one in line {Line(options[j].Span)} both start with {DescribeList(both)}");
            }
        }
        var empty = Enumerable.Range(0, options.Count).Where(i => firsts[i].Nullable).ToList();
        if (empty.Count > 1)
            diagnostics.Error("GG0201", options[empty[1]].Span, $"LL(1) conflict in {where}: this alternative and the one in line {Line(options[empty[0]].Span)} can both be empty");
        if (empty.Count > 0)
        {
            for (int i = 0; i < options.Count; i++)
            {
                if (i == empty[0])
                    continue;
                var clash = firsts[i].First.Intersect(after).ToList();
                if (clash.Count > 0)
                    diagnostics.Error("GG0201", options[i].Span, $"LL(1) conflict in {where}: {DescribeList(clash)} can start this alternative or follow the empty alternative in line {Line(options[empty[0]].Span)}{Explain(clash)}");
            }
        }
    }
}
