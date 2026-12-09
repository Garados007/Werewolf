using Farkle.Builder;
using Farkle.Diagnostics;
using Farkle.Diagnostics.Builder;
using Farkle.Grammars;
using Farkle.Grammars.StateMachines;

namespace W5Logic.GrammarCheck.Tests;

/// <summary>An LR conflict as text, and the <c>prefer</c> that resolves it on purpose (if
/// any).</summary>
internal sealed record Conflict(string Text, string? ExplainedBy)
{
    public override string ToString() => ExplainedBy is null ? Text : $"{Text}  [{ExplainedBy}]";
}

internal sealed record LalrResult(IReadOnlyList<Conflict> Conflicts, IReadOnlyList<string> ContextualOverlaps, IReadOnlyList<string> Errors, string Summary)
{
    public IEnumerable<Conflict> Unexplained => Conflicts.Where(x => x.ExplainedBy is null);
}

/// <summary>
/// Builds the LALR(1) table of a <see cref="Bnf"/> grammar with Farkle and classifies its
/// conflicts. No operator precedence is declared, so Farkle resolves no conflict itself.
/// </summary>
internal static class LalrCheck
{
    public static LalrResult Run(Bnf grammar, IReadOnlyList<PreferredOperator> preferredOperators)
    {
        var reachable = grammar.Reachable();
        var terminals = new Dictionary<string, IGrammarSymbol>(StringComparer.Ordinal);
        var nonterminals = reachable.ToDictionary(x => x.Name, x => Farkle.Builder.Nonterminal.CreateUntyped(x.Name), StringComparer.Ordinal);
        var productions = new Dictionary<string, Production>(StringComparer.Ordinal);
        foreach (var nonterminal in reachable)
        {
            var builders = new List<ProductionBuilder>();
            foreach (var production in nonterminal.Productions)
            {
                var members = production.Members.Select(member => member.Kind switch
                {
                    SymbolKind.Terminal => terminals.TryGetValue(member.Name, out var t) ? t : terminals[member.Name] = Terminal.Virtual(member.Name),
                    SymbolKind.Nonterminal => (object)nonterminals[member.Name],
                    _ => throw new InvalidOperationException($"lookahead left in {production}"),
                }).ToArray();
                builders.Add(new ProductionBuilder(members));
                productions.Add(production.ToString(), production);
            }
            nonterminals[nonterminal.Name].SetProductions([.. builders]);
        }

        var conflicts = new List<Conflict>();
        var errors = new List<string>();
        var summary = "";
        var options = new BuilderOptions();
        options.OnDiagnostic += diagnostic =>
        {
            if (diagnostic.Message is LrConflict conflict)
                conflicts.Add(Describe(conflict, productions, grammar, preferredOperators));
            else if (diagnostic.Severity >= DiagnosticSeverity.Error)
                errors.Add(diagnostic.ToString());
            else if (diagnostic.Severity == DiagnosticSeverity.Information)
                summary = diagnostic.ToString() ?? "";
        };
        var result = nonterminals[grammar.Start]
            .WithParserGenerationAlgorithm(ParserGenerationAlgorithm.Lalr1)
            .BuildSyntaxCheck<object>(BuilderOutputs.GrammarLrStateMachine, options);
        var overlaps = new List<string>();
        if (result.Grammar?.LrStateMachine is not { } machine)
            errors.Add("Farkle built no LR state machine");
        else
        {
            if (machine.HasConflicts && conflicts.Count == 0)
                errors.Add("the LR state machine has conflicts, but Farkle reported none");
            overlaps.AddRange(ContextualOverlaps(result.Grammar, machine, productions));
        }
        return new LalrResult(conflicts, overlaps, errors, summary);
    }

    /// <summary>
    /// The places where a contextual keyword can be read both as the keyword and as a name.
    /// After shifting the word as a name only, the state holds the single item
    /// <c>Name → 'word' •</c> and has no other action than that reduce. Any other action means
    /// that the word was also shifted as the keyword: a recursive descent parser, which takes the
    /// keyword there, would then reject input the grammar allows.
    /// </summary>
    private static IEnumerable<string> ContextualOverlaps(Grammar g, LrStateMachine machine, Dictionary<string, Production> productions)
    {
        foreach (var state in machine)
        {
            foreach (var (terminal, action) in state.Actions)
            {
                if (!action.IsShift)
                    continue;
                var target = machine[action.ShiftState];
                var reduces = target.Actions.Where(x => x.Value.IsReduce).Select(x => x.Value.ReduceProduction)
                    .Concat(target.EndOfFileActions.Where(x => x.IsReduce).Select(x => x.ReduceProduction))
                    .Select(x => Lookup(g, x, productions))
                    .Distinct()
                    .ToList();
                if (reduces.FirstOrDefault(x => x.ContextualName) is not { } name)
                    continue;
                var other = target.Actions.Any(x => x.Value.IsShift)
                    || target.Gotos.Count > 0
                    || target.EndOfFileActions.Any(x => x.IsAccept)
                    || reduces.Count > 1;
                if (other)
                    yield return $"{terminal.Name} is a keyword and a name after state {state.StateIndex} ({name})";
            }
        }
    }

    private static Conflict Describe(LrConflict conflict, Dictionary<string, Production> productions, Bnf grammar, IReadOnlyList<PreferredOperator> preferredOperators)
    {
        var g = conflict.Grammar;
        var terminal = conflict.TerminalOrEndOfInput.HasValue ? g.GetTokenSymbol(conflict.TerminalOrEndOfInput).Name : "end of input";
        var reduce = Lookup(g, conflict.ReduceProduction, productions);
        switch (conflict.Kind)
        {
            case LrConflictKind.ShiftReduce:
            {
                var text = $"shift-reduce on {terminal}: shift, or reduce {reduce}";
                return new Conflict(text, ExplainShift(terminal, reduce, grammar, preferredOperators));
            }
            case LrConflictKind.ReduceReduce:
                return new Conflict($"reduce-reduce on {terminal}: reduce {reduce}, or reduce {Lookup(g, conflict.ReduceProduction2, productions)}", null);
            default:
                return new Conflict($"accept-reduce: reduce {reduce}", null);
        }
    }

    /// <summary>
    /// A shift-reduce conflict is wanted when shifting is what the <c>prefer</c> asks for:
    /// <list type="bullet">
    /// <item>the reduce ends an optional item of a <c>prefer</c> alternative empty, and the token
    /// starts the item (the item is greedy);</item>
    /// <item>the reduce builds a level of a Pratt rule looser than an operator with
    /// <c>prefer</c>, and the token starts that operator (the operator continues the
    /// expression).</item>
    /// </list>
    /// </summary>
    private static string? ExplainShift(string terminal, Production reduce, Bnf grammar, IReadOnlyList<PreferredOperator> preferredOperators)
    {
        if (reduce.Greedy is { } greedy && grammar.First(greedy.Item).Contains(terminal))
            return greedy.Description;
        if (grammar[reduce.Head].Pratt is { } level)
        {
            foreach (var op in preferredOperators)
            {
                if (op.Rule == level.Rule && level.Level > op.Level && grammar.First(op.Operator).First.Contains(terminal))
                    return op.Description;
            }
        }
        return null;
    }

    private static Production Lookup(Grammar g, ProductionHandle handle, Dictionary<string, Production> productions)
    {
        var definition = g.GetProduction(handle);
        var members = new List<string>();
        foreach (var member in definition.Members)
        {
            members.Add(member.IsTokenSymbol
                ? g.GetTokenSymbol((TokenSymbolHandle)member).Name
                : g.GetNonterminal((NonterminalHandle)member).Name);
        }
        var key = $"{definition.Head.Name} → {(members.Count == 0 ? "ε" : string.Join(" ", members))}";
        return productions.TryGetValue(key, out var production)
            ? production
            : throw new InvalidOperationException($"unknown production {key}");
    }
}
