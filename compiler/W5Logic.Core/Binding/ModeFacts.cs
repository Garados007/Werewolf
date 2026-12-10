namespace W5Logic.Binding;

/// <summary>
/// The facts of one real mode that an <c>#if</c> tests at compile time: the mode itself and its
/// bases (<c>mode Name</c>), the characters and wins it lists (<c>character Name</c>,
/// <c>win Name</c>) and the flags it sets (a plain name). The lists of the bases count as well. A
/// condition combines facts with <c>!</c>, <c>&amp;&amp;</c>, <c>||</c>, <c>true</c> and
/// <c>false</c>; <see cref="Check"/> reports everything else.
/// </summary>
internal sealed class ModeFacts
{
    private readonly HashSet<string> modes = new(StringComparer.Ordinal);
    private readonly HashSet<string> characters = new(StringComparer.Ordinal);
    private readonly HashSet<string> wins = new(StringComparer.Ordinal);
    private readonly HashSet<string> flags = new(StringComparer.Ordinal);

    private ModeFacts(string? name)
    {
        Name = name;
    }

    /// <summary>The name of the real mode; <c>null</c> for <see cref="None"/>.</summary>
    public string? Name { get; }

    /// <summary>
    /// The facts of a group without a real mode: every fact is false, so an <c>#if</c> takes its
    /// <c>#else</c> branch.
    /// </summary>
    public static ModeFacts None { get; } = new(null);

    /// <summary>
    /// The facts of <paramref name="mode"/> with the lists of its bases. A missing base or a loop
    /// is skipped here (the inheritance check reports it).
    /// </summary>
    public static ModeFacts Of(BoundProgram program, ModeSymbol mode)
    {
        var facts = new ModeFacts(mode.Name.Text);
        var pending = new Stack<ModeSymbol>();
        pending.Push(mode);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!facts.modes.Add(current.Name.Text))
                continue;
            facts.characters.UnionWith(current.Characters.Select(x => x.Text));
            facts.wins.UnionWith(current.Wins.Select(x => x.Text));
            facts.flags.UnionWith(current.Flags.Select(x => x.Text));
            foreach (var @base in current.Bases)
                if (program.Modes.TryGetValue(@base.Text, out var symbol))
                    pending.Push(symbol);
        }
        return facts;
    }

    /// <summary>The value of a condition that <see cref="Check"/> accepted.</summary>
    public bool Evaluate(IBoundExpression? condition) => condition switch
    {
        BoundBool x => x.Value,
        BoundNot x => !Evaluate(x.Value),
        BoundBinary { Op: BinaryOp.And } x => Evaluate(x.Left) && Evaluate(x.Right),
        BoundBinary { Op: BinaryOp.Or } x => Evaluate(x.Left) || Evaluate(x.Right),
        BoundTypedName { Type: NameType.Mode } x => modes.Contains(x.Name.Text),
        BoundTypedName { Type: NameType.Character } x => characters.Contains(x.Name.Text),
        BoundTypedName { Type: NameType.Win } x => wins.Contains(x.Name.Text),
        BoundName x => flags.Contains(x.Name.Text),
        _ => false,
    };

    /// <summary>
    /// Reports the parts of an <c>#if</c> condition that are no facts of a real mode and the
    /// names that no element or mode defines.
    /// </summary>
    public static void Check(BoundProgram program, IBoundExpression? condition, DiagnosticBag diagnostics)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (condition)
        {
            case null:
            case BoundBool:
                return;
            case BoundNot x:
                Check(program, x.Value, diagnostics);
                return;
            case BoundBinary { Op: BinaryOp.And or BinaryOp.Or } x:
                Check(program, x.Left, diagnostics);
                Check(program, x.Right, diagnostics);
                return;
            case BoundTypedName { Type: NameType.Mode } x:
                if (!program.Modes.ContainsKey(x.Name.Text))
                    diagnostics.Error(DiagnosticCodes.UnknownReference, x.Name, $"`#if` tests the mode `{x.Name.Text}`, but there is no mode `{x.Name.Text}`.");
                return;
            case BoundTypedName { Type: NameType.Character } x:
                if (!program.Characters.ContainsKey(x.Name.Text))
                    diagnostics.Error(DiagnosticCodes.UnknownReference, x.Name, $"`#if` tests the character `{x.Name.Text}`, but there is no character `{x.Name.Text}`.");
                return;
            case BoundTypedName { Type: NameType.Win } x:
                if (!program.Wins.ContainsKey(x.Name.Text))
                    diagnostics.Error(DiagnosticCodes.UnknownReference, x.Name, $"`#if` tests the win `{x.Name.Text}`, but there is no win `{x.Name.Text}`.");
                return;
            case BoundTypedName x:
                diagnostics.Error(DiagnosticCodes.ModeCondition, x,
                    $"A mode doesn't list its {x.Type.ToString().ToLowerInvariant()}s: `#if` can't test `{x.Type.ToString().ToLowerInvariant()} {x.Name.Text}`. {Allowed}");
                return;
            case BoundName x:
                if (program.Modes.Values.Any(y => y.Flags.Any(z => z.Text == x.Name.Text)))
                    return;
                var element = program.All.FirstOrDefault(y => y.Name.Text == x.Name.Text && y.Kind is SymbolKind.Mode or SymbolKind.Character or SymbolKind.Win);
                diagnostics.Error(DiagnosticCodes.UnknownReference, x.Name, element is null
                    ? $"No mode sets the flag `{x.Name.Text}` (`flag {{ {x.Name.Text} }}` in a mode)."
                    : $"No mode sets the flag `{x.Name.Text}`. To test the {element.KindName}, write `{element.KindName} {x.Name.Text}`.");
                return;
            default:
                diagnostics.Error(DiagnosticCodes.ModeCondition, condition, $"`#if` tests facts of the real mode, not values of a game. {Allowed}");
                return;
        }
    }

    private const string Allowed = "A condition is made of `mode Name`, `character Name`, `win Name`, flags of the mode, `true` and `false`, with `!`, `&&` and `||`.";
}
