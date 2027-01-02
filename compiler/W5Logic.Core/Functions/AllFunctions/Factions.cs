using W5Logic.Binding;

namespace W5Logic.Functions.AllFunctions;

/// <summary>
/// The arguments of the faction functions. A mode group without <c>faction</c> elements can't use
/// them.
/// </summary>
internal static class FactionArgs
{
    /// <summary>Reports a call in a mode group without factions; true if the group has factions.</summary>
    public static bool Require(Identifier name, Context context)
    {
        if (context.Program.Factions.Count > 0)
            return true;
        _ = BoundTypedName.NoFactions(context, name);
        return false;
    }

    /// <summary>Checks that no argument has a name and that there are at least <paramref name="min"/>.</summary>
    public static bool CheckCount(Identifier name, Context context, List<BoundArgument> args, int min, int max, string expected)
    {
        foreach (var arg in args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        if (args.Count >= min && args.Count <= max)
            return true;
        context.Diagnostics.Error(DiagnosticCodes.Call, name, $"Expected {expected}");
        return false;
    }

    /// <summary>Writes the factions as the arguments of a C# <c>params</c> parameter.</summary>
    public static void WriteFactions(Output output, IEnumerable<IBoundStatement> factions)
    {
        foreach (var faction in factions)
        {
            output.Write(", ");
            output.Emit(faction);
        }
    }
}

internal sealed class FactionOf : ICallFunction
{
    public string Name => "faction_of";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        _ = FactionArgs.Require(name, context);
        _ = FactionArgs.CheckCount(name, context, Args, 1, 1, "one argument: the character");
        return Binding.ValueType.Faction;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count == 1)
            Args[0].SetPostType(context, Binding.ValueType.Character);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.FactionOf(");
        output.Emit(Args[0]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<character>)",
            [("<character>", Binding.ValueType.Character)],
            Binding.ValueType.Faction,
            """
            The current faction of `<character>`. A character starts with the default faction of
            its role (`faction Name;` in the character) and keeps its faction when it dies;
            `set_faction` changes it.

            ```
            if faction_of(@viewer) == faction Wolves { character Werewolf } else { character Unknown }
            ```

            Only in a mode group that declares factions.
            """
        );
    }
}

internal sealed class SetFaction : ICallFunction, IEffectFunction
{
    public bool HasEffect(int argumentCount) => true;

    public string Name => "set_faction";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        _ = FactionArgs.Require(name, context);
        _ = FactionArgs.CheckCount(name, context, Args, 2, 2, "two arguments: the character and the faction");
        return Binding.ValueType.Void | Binding.ValueType.Mutable;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count != 2)
            return;
        Args[0].SetPostType(context, Binding.ValueType.Character);
        Args[1].SetPostType(context, Binding.ValueType.Faction);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.SetFaction(");
        output.Emit(Args[0]);
        output.Write(", ");
        output.Emit(Args[1]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<character>, <faction>)",
            [
                ("<character>", Binding.ValueType.Character),
                ("<faction>", Binding.ValueType.Faction),
            ],
            Binding.ValueType.Void | Binding.ValueType.Mutable,
            """
            Moves `<character>` to `<faction>` (e.g. `set_faction($child, faction Wolves)`). The
            change shows nothing by itself: what the players see is still decided by the `view`
            funcs and the labels. The faction wins use the faction a character has at the end of
            the game.

            Only in a mode group that declares factions.
            """
        );
    }
}

/// <summary><c>has_faction</c> and <c>has_not_faction</c>: whether a character is in any or none of the factions.</summary>
internal abstract class FactionFilter : ICallFunction, IPipedFunction
{
    public abstract string Name { get; }

    /// <summary><c>has_not_faction</c>: the character is in none of the factions.</summary>
    protected abstract bool Negate { get; }

    protected abstract string CallDoc { get; }

    protected abstract string PipeDoc { get; }

    public IReadOnlyList<string> Parameters { get; } = [];

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        _ = FactionArgs.Require(name, context);
        _ = FactionArgs.CheckCount(name, context, Args, 2, int.MaxValue, "at least two arguments: the character and a faction");
        return Binding.ValueType.Bool;
    }

    public Binding.Type GetPreType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args)
    {
        _ = FactionArgs.Require(name, context);
        if (Args.Count == 0)
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "At least one argument expected: a faction");
        return Elements(consumedType) | Binding.ValueType.Collection;
    }

    /// <summary>Characters, or role values (<c>character X</c>) if the value is one.</summary>
    private static Binding.ValueType Elements(Binding.Type type)
        => type.HasFlag(Binding.ValueType.CharacterType) && !type.HasFlag(Binding.ValueType.Character)
            ? Binding.ValueType.CharacterType : Binding.ValueType.Character;

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count < 2)
            return;
        Args[0].SetPostType(context, Elements(Args[0].PreType));
        for (var i = 1; i < Args.Count; i++)
            Args[i].SetPostType(context, Binding.ValueType.Faction);
    }

    public Binding.Type SetPostType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        var elements = Elements(consumedType) | Binding.ValueType.Collection;
        TypeHelper.Check(context.Diagnostics, name, consumedType, elements);
        foreach (var arg in Args)
            arg.SetPostType(context, Binding.ValueType.Faction);
        return elements;
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write(Negate ? "!Werewolf.Theme.Tools.HasFaction(" : "Werewolf.Theme.Tools.HasFaction(");
        if (Elements(Args[0].PreType) == Binding.ValueType.CharacterType)
            output.Write("game, ");
        output.Emit(Args[0]);
        FactionArgs.WriteFactions(output, Args.Skip(1));
        output.Write(")");
    }

    public void Write(Output output, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        var game = Elements(consumedType) == Binding.ValueType.CharacterType ? "game, " : "";
        output.Write(Negate ? $".Where(_x => !Werewolf.Theme.Tools.HasFaction({game}_x" : $".Where(_x => Werewolf.Theme.Tools.HasFaction({game}_x");
        FactionArgs.WriteFactions(output, Args);
        output.Write("))");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<character>, <faction>, ...)",
            [
                ("<character>", Binding.ValueType.Character),
                ("<faction>", Binding.ValueType.Faction),
                ("...", Binding.ValueType.Faction),
            ],
            Binding.ValueType.Bool,
            CallDoc
        );
    }

    public void WritePipedDoc(Output output)
    {
        Registry.WritePipeDoc(
            output,
            $"{Name}(<faction>, ...)",
            Binding.ValueType.Character | Binding.ValueType.Collection,
            [
                ("<faction>", Binding.ValueType.Faction),
                ("...", Binding.ValueType.Faction),
            ],
            Binding.ValueType.Character | Binding.ValueType.Collection,
            PipeDoc
        );
    }
}

internal sealed class HasFaction : FactionFilter
{
    public override string Name => "has_faction";

    protected override bool Negate => false;

    protected override string CallDoc =>
        """
        Returns true if `<character>` is in at least one of the listed factions (its current
        faction, see `faction_of`). For a role value (`character X`, a spare card) it tests the
        default faction of the role. Only in a mode group that declares factions.
        """;

    protected override string PipeDoc =>
        """
        Filters the input collection for the characters that are in at least one of the listed
        factions, e.g. `@character | has_faction(faction Wolves)`; a collection of role values
        (e.g. `@pool`) by the default faction of the roles. Only in a mode group that declares
        factions.
        """;
}

internal sealed class HasNotFaction : FactionFilter
{
    public override string Name => "has_not_faction";

    protected override bool Negate => true;

    protected override string CallDoc =>
        """
        Returns true if `<character>` is in none of the listed factions (the opposite of
        `has_faction`). Only in a mode group that declares factions.
        """;

    protected override string PipeDoc =>
        """
        Filters the input collection for the characters that are in none of the listed factions.
        Only in a mode group that declares factions.
        """;
}
