using W5Logic.Binding;

namespace W5Logic.Functions.AllFunctions;

/// <summary>A function with exactly one argument, a character, and no named arguments.</summary>
internal abstract class CharacterFunction : ICallFunction
{
    public abstract string Name { get; }

    /// <summary>The C# expression with the character in place of <c>{0}</c>.</summary>
    protected abstract string Code { get; }

    protected abstract Binding.Type Result { get; }

    protected abstract string Doc { get; }

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        if (Args.Count != 1)
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Expected one argument: the character");
        return Result;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count == 1)
            Args[0].SetPostType(context, Binding.ValueType.Character);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        var code = Code;
        var index = code.IndexOf("{0}", StringComparison.Ordinal);
        output.Write(code.Substring(0, index));
        output.Emit(Args[0]);
        output.Write(code.Substring(index + 3));
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<character>)",
            [("<character>", Binding.ValueType.Character)],
            Result,
            Doc
        );
    }
}

internal sealed class HideRole : CharacterFunction, IEffectFunction
{
    public bool HasEffect(int argumentCount) => true;

    public override string Name => "hide_role";

    protected override string Code => "Werewolf.Theme.Tools.HideRole({0})";

    protected override Binding.Type Result => Binding.ValueType.Void | Binding.ValueType.Mutable;

    protected override string Doc =>
        """
        Hides the role of `<character>` while it is disabled: the room option that shows the
        roles of disabled players to everyone skips it, so the others see what the `view` of the
        role shows. The player, disabled players who may see all roles, the game master who
        doesn't play and everyone at the game end still see the role. `show_role` undoes it.
        """;
}

internal sealed class ShowRole : CharacterFunction, IEffectFunction
{
    public bool HasEffect(int argumentCount) => true;

    public override string Name => "show_role";

    protected override string Code => "Werewolf.Theme.Tools.ShowRole({0})";

    protected override Binding.Type Result => Binding.ValueType.Void | Binding.ValueType.Mutable;

    protected override string Doc =>
        """
        Undoes `hide_role`: the role of the disabled `<character>` is shown again as the room
        options allow.
        """;
}

internal sealed class RoleHidden : CharacterFunction
{
    public override string Name => "role_hidden";

    protected override string Code => "({0}).RoleHidden";

    protected override Binding.Type Result => Binding.ValueType.Bool;

    protected override string Doc =>
        """
        Whether the role of `<character>` is hidden by `hide_role`.
        """;
}

internal sealed class PhaseCount : ICallFunction
{
    public string Name => "phase_count";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        if (Args.Count != 1)
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Expected one argument: the phase (`phase Name`)");
        return Binding.ValueType.Int;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count == 1)
            Args[0].SetPostType(context, Binding.ValueType.PhaseType);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.PhaseCount(game, ");
        output.Emit(Args[0]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(phase <name>)",
            [("<name>", Binding.ValueType.PhaseType)],
            Binding.ValueType.Int,
            """
            How many times the game entered exactly the phase `<name>` (a phase derived from it
            counts on its own), the current one included: 1 in the first night, 2 in the second.
            A phase counts once it is entered, so in `func next` of the phase before it the count
            doesn't include the phase about to start. It also counts a phase that was skipped at
            once because none of its scenes had anything to do. 0 before the phase started the
            first time; every game starts again at 0.

            ```
            if phase_count(phase Night) > 1 { ... }
            ```
            """
        );
    }
}
