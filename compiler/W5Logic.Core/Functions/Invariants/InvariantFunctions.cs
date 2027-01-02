using W5Logic.Binding;

namespace W5Logic.Functions.Invariants;

// The built-ins that only an invariant may use: they read what the players see and what the
// engine holds (roles, votes, the winners), which the rules of the game never need. The runtime
// side is Werewolf.Theme.InvariantTools.

/// <summary>A built-in of the invariants with fixed arguments without names.</summary>
internal abstract class InvariantFunction : ICallFunction
{
    public abstract string Name { get; }

    /// <summary>The names and types of the arguments.</summary>
    protected abstract (string Name, Binding.ValueType Type)[] Parameters { get; }

    protected abstract Binding.Type ReturnType { get; }

    protected abstract string Doc { get; }

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (!context.RequireInvariant(name, $"`{Name}`"))
            return ReturnType;
        if (Args.Count != Parameters.Length)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name,
                $"`{Name}` expects {Parameters.Length} argument{(Parameters.Length == 1 ? "" : "s")}: {Signature}");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, "Argument is not allowed to have a name");
        return ReturnType;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        for (var i = 0; i < Args.Count && i < Parameters.Length; i++)
            Args[i].SetPostType(context, Parameters[i].Type);
    }

    public abstract void Write(Output output, List<BoundArgument> Args, Binding.Type expected);

    private string Signature => $"`{Name}({string.Join(", ", Parameters.Select(x => x.Name))})`";

    public void WriteCallDoc(Output output)
        => Registry.WriteCallDoc(
            output,
            $"{Name}({string.Join(", ", Parameters.Select(x => x.Name))})",
            [.. Parameters.Select(x => (x.Name, (Binding.Type)x.Type))],
            ReturnType,
            Doc + "\n\nOnly allowed inside an invariant.");

    /// <summary>Writes <c>Werewolf.Theme.InvariantTools.method(game, args...)</c>.</summary>
    protected static void WriteTool(Output output, string method, List<BoundArgument> args, bool withGame = true)
    {
        output.Write($"Werewolf.Theme.InvariantTools.{method}(");
        if (withGame)
            output.Write("game");
        for (var i = 0; i < args.Count; i++)
        {
            if (withGame || i > 0)
                output.Write(", ");
            output.Emit(args[i]);
        }
        output.Write(")");
    }
}

internal sealed class Role : InvariantFunction
{
    public override string Name => "role";

    protected override (string, Binding.ValueType)[] Parameters { get; } = [("<character>", Binding.ValueType.Character)];

    protected override Binding.Type ReturnType => Binding.ValueType.CharacterType;

    protected override string Doc => "The true role (character type) of `<character>`.";

    public override void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("(");
        output.Emit(Args[0]);
        output.Write(").Character.GetType()");
    }
}

internal sealed class SeenRole : InvariantFunction
{
    public override string Name => "seen_role";

    protected override (string, Binding.ValueType)[] Parameters { get; } =
        [("<viewer>", Binding.ValueType.Character), ("<target>", Binding.ValueType.Character)];

    protected override Binding.Type ReturnType => Binding.ValueType.CharacterType;

    protected override string Doc =>
        """
        The role (character type) the player of `<viewer>` sees for `<target>`, as the game shows
        it: the true role where the game rules show it (the own role, the end of the game, the
        room options for disabled players, `set_visible`), otherwise the result of the `view`
        func of the target. It is always a role, e.g. the `Unknown` character of a mode.
        """;

    public override void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
        => WriteTool(output, "SeenRole", Args);
}

internal sealed class Voters : InvariantFunction
{
    public override string Name => "voters";

    protected override (string, Binding.ValueType)[] Parameters { get; } = [("<voting>", Binding.ValueType.Voting)];

    protected override Binding.Type ReturnType => Binding.ValueType.Character | Binding.ValueType.Collection;

    protected override string Doc => "The characters that are allowed to vote in `<voting>` right now.";

    public override void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
        => WriteTool(output, "Voters", Args);
}

internal sealed class InVoterScope : InvariantFunction
{
    public override string Name => "in_voter_scope";

    protected override (string, Binding.ValueType)[] Parameters { get; } =
        [("<voting>", Binding.ValueType.Voting), ("<character>", Binding.ValueType.Character)];

    protected override Binding.Type ReturnType => Binding.ValueType.Bool;

    protected override string Doc =>
        """
        True if `<character>` belongs to the players who may vote in `<voting>` at all: the
        enabled ones with `voters enabled;` (the default), the disabled ones with
        `voters disabled;`, everyone with `voters all;`. Unlike `voters`, it doesn't apply
        `can_vote`, so it still holds when `can_vote` changes after the vote.
        """;

    public override void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
        => WriteTool(output, "InVoterScope", Args);
}

internal sealed class Choice : InvariantFunction
{
    public override string Name => "choice";

    protected override (string, Binding.ValueType)[] Parameters { get; } =
        [("<voting>", Binding.ValueType.Voting), ("<character>", Binding.ValueType.Character)];

    protected override Binding.Type ReturnType => Binding.ValueType.Option | Binding.ValueType.Optional;

    protected override string Doc =>
        """
        The option `<character>` voted for in `<voting>`; empty if the character didn't vote. With
        several options (`target multi_each`) the first one. The option compares with `==` to a
        character (the option of the character) and to an option type (`option None`).
        """;

    public override void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
        => WriteTool(output, "Choice", Args);
}

internal sealed class Options : InvariantFunction
{
    public override string Name => "options";

    protected override (string, Binding.ValueType)[] Parameters { get; } = [("<voting>", Binding.ValueType.Voting)];

    protected override Binding.Type ReturnType => Binding.ValueType.Option | Binding.ValueType.Collection;

    protected override string Doc =>
        """
        The options of `<voting>`. An option compares with `==` to a character (the option of the
        character) and to an option type:

        ```
        for let $o = options($v) {
            if $o == option None { ... }
        }
        ```
        """;

    public override void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
        => WriteTool(output, "Options", Args, withGame: false);
}

/// <summary>
/// <c>assert(condition, "message", args...)</c>: reports the message and the debug form of the
/// other arguments (by name: <c>character = $x</c>, or by position) if the condition is false.
/// The call is written by the <see cref="CodeEmitter"/>: it needs the invariant and the place of
/// the call.
/// </summary>
internal sealed class Assert : ICallFunction
{
    public string Name => "assert";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        // a report is the effect of an assert: as a statement it is no value without use
        var type = Binding.ValueType.Void | Binding.ValueType.Mutable;
        if (!context.RequireInvariant(name, "`assert`"))
            return type;
        if (Args.Count < 2)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name,
                "`assert` expects a condition and a message: `assert(<condition>, <message>, <args...>)`");
            return type;
        }
        for (var i = 0; i < 2; i++)
            if (Args[i].Name is { } argName)
                context.Diagnostics.Error(DiagnosticCodes.Call, argName,
                    $"The {(i == 0 ? "condition" : "message")} of `assert` is not allowed to have a name");
        var names = new HashSet<string>();
        foreach (var arg in Args.Skip(2))
        {
            if (arg.Name is { } argName && !names.Add(argName.Text))
                context.Diagnostics.Error(DiagnosticCodes.Call, argName, $"The argument `{argName.Text}` is given twice.");
            if (arg.PreType.HasFlag(Binding.ValueType.Void))
                context.Diagnostics.Error(DiagnosticCodes.Call, arg, "An argument of `assert` needs a value: it is shown when the assert fails.");
        }
        return type;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, Binding.ValueType.Bool);
        Args.At(1)?.SetPostType(context, Binding.ValueType.String);
        foreach (var arg in Args.Skip(2))
            arg.SetPostType(context, arg.PreType.Remove(Binding.ValueType.Mutable));
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
        => throw new InvalidOperationException("`assert` is written by the code emitter of the invariant");

    public void WriteCallDoc(Output output)
        => Registry.WriteCallDoc(
            output,
            $"{Name}(<condition>, <message>, <args...>)",
            [
                ("<condition>", Binding.ValueType.Bool),
                ("<message>", Binding.ValueType.String),
                ("<args...>", Binding.ValueType.None),
            ],
            Binding.ValueType.Void,
            """
            Reports a broken rule if `<condition>` is false: the invariant, the place of the
            `assert`, `<message>` and a readable form of `<args...>`. The extra arguments are given
            by position or by name (`character = $x`); they are only computed when the assert
            fails. All failed asserts of a check are reported together.

            ```
            invariant OneMajor {
                let $majors = @character | has(label Major);
                assert(length($majors) <= 1, "at most one major", majors = $majors);
            }
            ```

            Only allowed inside an invariant.
            """);
}

/// <summary><c>@winner</c>: the winning characters.</summary>
internal sealed class Winner : IGlobal
{
    public string Name => "@winner";

    public Binding.Type GetPreType(Identifier name, Context context)
    {
        _ = context.RequireInvariant(name, "`@winner`");
        return Binding.ValueType.Character | Binding.ValueType.Collection;
    }

    public void Write(Output output)
        => output.Write("Werewolf.Theme.InvariantTools.Winners(game)");

    public void WriteGlobalDoc(Output output)
        => Registry.WriteGlobalDoc(
            output,
            Name,
            Binding.ValueType.Character | Binding.ValueType.Collection,
            """
            The characters that won the game; empty while the game runs.

            Only allowed inside an invariant.
            """);
}
