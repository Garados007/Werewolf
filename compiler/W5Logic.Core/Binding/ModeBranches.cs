namespace W5Logic.Binding;

/// <summary>
/// The branches of the <c>#if</c> statements that no real mode takes. The runs of the real modes
/// bind only the chosen branches, so the names in the other branches are checked here: the
/// elements (<c>label X</c>, <c>voting X</c>, a plain name), the functions and the templates.
/// A branch that no real mode takes and a condition with the same value for every real mode are
/// reported as warnings.
/// </summary>
internal static class ModeBranches
{
    /// <param name="program">the whole group, bound with both branches of every <c>#if</c></param>
    /// <param name="conditionals">every <c>#if</c> with the element it is in</param>
    /// <param name="modes">the real modes; none: every <c>#if</c> takes its <c>#else</c> branch</param>
    public static void Check(
        BoundProgram program,
        IReadOnlyList<(BoundConditional Conditional, Symbol? Owner)> conditionals,
        IReadOnlyList<ModeSymbol> modes,
        DiagnosticBag diagnostics)
    {
        var nested = conditionals
            .SelectMany(x => x.Conditional.Success.Concat(x.Conditional.Fail))
            .SelectMany(Direct);
        var direct = new HashSet<BoundConditional>(nested);
        var facts = modes.Count == 0
            ? [ModeFacts.None]
            : modes.Select(x => ModeFacts.Of(program, x)).ToList();
        var owners = conditionals.ToDictionary(x => x.Conditional, x => x.Owner);
        foreach (var (conditional, owner) in conditionals)
            if (!direct.Contains(conditional))
                Visit(program, conditional, owner, facts, warn: modes.Count > 0, owners, diagnostics);
    }

    /// <param name="facts">the facts of the real modes that reach the <c>#if</c></param>
    private static void Visit(
        BoundProgram program,
        BoundConditional conditional,
        Symbol? owner,
        List<ModeFacts> facts,
        bool warn,
        Dictionary<BoundConditional, Symbol?> owners,
        DiagnosticBag diagnostics)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        var success = facts.Where(x => x.Evaluate(conditional.Expression)).ToList();
        var fail = facts.Where(x => !success.Contains(x)).ToList();
        Branch(program, conditional, conditional.Success, "`#if`", owner, success, warn, owners, diagnostics);
        Branch(program, conditional, conditional.Fail, "`#else`", owner, fail, warn, owners, diagnostics);
        // an unused branch with code has its own warning
        if (warn && facts.Count > 1 && conditional.Expression is not null
            && (success.Count == 0 || fail.Count == 0)
            && (success.Count == 0 ? conditional.Success : conditional.Fail).Count == 0)
            diagnostics.Warning(DiagnosticCodes.ModeCondition, conditional.Expression,
                $"The condition is {(success.Count > 0 ? "true" : "false")} for every real mode that reaches it ({Names(facts)}): the `#if` isn't needed.");
    }

    private static void Branch(
        BoundProgram program,
        BoundConditional conditional,
        List<IBoundStatement> statements,
        string kind,
        Symbol? owner,
        List<ModeFacts> facts,
        bool warn,
        Dictionary<BoundConditional, Symbol?> owners,
        DiagnosticBag diagnostics)
    {
        if (facts.Count > 0)
        {
            // the runs of the modes check this branch; an #if in it is checked with the modes
            // that take the branch
            foreach (var inner in statements.SelectMany(Direct))
                Visit(program, inner, (owners.TryGetValue(inner, out var innerOwner) ? innerOwner : owner), facts, warn, owners, diagnostics);
            return;
        }
        if (statements.Count == 0)
            return;
        if (warn && conditional.Expression is not null)
            diagnostics.Warning(DiagnosticCodes.ModeCondition, conditional.Expression,
                $"No real mode takes the {kind} branch of this condition: its code is never used.");
        foreach (var statement in statements)
            foreach (var node in statement.GetAll(_ => true))
                CheckName(program, node, owner, diagnostics);
    }

    /// <summary>The <c>#if</c> in the node that are not in a branch of another one.</summary>
    private static IEnumerable<BoundConditional> Direct(ISourceNode node)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        if (node is BoundConditional conditional)
            return [conditional];
        if (node is IBoundParent parent)
            return parent.GetChildren().SelectMany(Direct);
        return [];
    }

    private static void CheckName(BoundProgram program, ISourceNode node, Symbol? owner, DiagnosticBag diagnostics)
    {
        switch (node)
        {
            case BoundTypedName x:
                var table = Table(program, x.Type);
                if (!table.TryGetValue(x.Name.Text, out var symbol))
                    diagnostics.Error(DiagnosticCodes.UnknownReference, x.Name, $"{x.Type} {x.Name.Text} not found");
                else if (symbol.IsAbstract)
                    diagnostics.Error(DiagnosticCodes.UnknownReference, x.Name, $"{x.Type} {x.Name.Text} is defined as abstract and therefore cannot be referenced.");
                return;
            case BoundName x:
                if (!Kinds.Any(y => program.Table(y).ContainsKey(x.Name.Text)))
                    diagnostics.Error(DiagnosticCodes.UnknownReference, x.Name, $"Name {x.Name.Text} not found");
                return;
            case BoundCall x:
                if (x.Function is null)
                    diagnostics.Error(DiagnosticCodes.UnknownReference, x.Name, $"Function `{x.Name.Text}` not defined");
                return;
            case BoundPipeCall x:
                if (x.Function is null)
                    diagnostics.Error(DiagnosticCodes.UnknownReference, x.Name, $"Function `{x.Name.Text}` not defined");
                return;
            case BoundTemplateCall x:
                if (!HasTemplate(program, x.Name.Text, owner))
                    diagnostics.Error(DiagnosticCodes.UnknownReference, x.Name, $"Template `{x.Display}` not defined.");
                return;
            case BoundSpawnVoting x:
                if (!program.Votings.ContainsKey(x.Name.Text))
                    diagnostics.Error(DiagnosticCodes.UnknownReference, x.Name, $"Voting {x.Name.Text} not found");
                return;
            case BoundSpawnSequence x:
                if (!program.Sequences.ContainsKey(x.Name.Text))
                    diagnostics.Error(DiagnosticCodes.UnknownReference, x.Name, $"Sequence {x.Name.Text} not found");
                return;
            case BoundNotify { Sequence: { } sequence }:
                if (!program.Sequences.ContainsKey(sequence.Text))
                    diagnostics.Error(DiagnosticCodes.UnknownReference, sequence, $"Sequence {sequence.Text} not found");
                return;
        }
    }

    /// <summary>A template of the name in the element, in its bases or at the root.</summary>
    private static bool HasTemplate(BoundProgram program, string name, Symbol? owner)
    {
        if (program.Templates.ContainsKey(name))
            return true;
        if (owner is null)
            return false;
        var table = program.Table(owner.Kind);
        var visited = new HashSet<Symbol> { owner };
        var pending = new Stack<Symbol>();
        pending.Push(owner);
        while (pending.Count > 0)
        {
            var symbol = pending.Pop();
            if (symbol.Templates.Any(x => x.Name.Text == name))
                return true;
            foreach (var @base in symbol.Bases)
                if (table.TryGetValue(@base.Text, out var baseSymbol) && visited.Add(baseSymbol))
                    pending.Push(baseSymbol);
        }
        return false;
    }

    private static readonly SymbolKind[] Kinds =
    [
        SymbolKind.Mode, SymbolKind.Character, SymbolKind.Win, SymbolKind.Phase, SymbolKind.Scene,
        SymbolKind.Voting, SymbolKind.Sequence, SymbolKind.Event, SymbolKind.Option, SymbolKind.Label,
        SymbolKind.Faction,
    ];

    private static IReadOnlyDictionary<string, Symbol> Table(BoundProgram program, NameType type)
        => program.Table((SymbolKind)Enum.Parse(typeof(SymbolKind), type.ToString()));

    private static string Names(List<ModeFacts> facts)
        => string.Join(", ", facts.Select(x => $"`{x.Name}`"));
}
