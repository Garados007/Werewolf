using W5Logic.Binding;

namespace W5Logic.Functions.Invariants;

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
