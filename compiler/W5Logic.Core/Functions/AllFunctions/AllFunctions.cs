using W5Logic.Binding;

namespace W5Logic.Functions.AllFunctions;

internal sealed class Has : ICallFunction, IPipedFunction
{
    public string Name => "has";

    public IReadOnlyList<string> Parameters { get; } = [];

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count < 2)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, $"At least two arguments expected: the value and what it is checked for");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Binding.ValueType.Bool;
    }

    public Binding.Type GetPreType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args)
    {
        if (Args.Count == 0)
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "At least one argument expected");
        return consumedType | Binding.ValueType.Collection;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count < 2)
            return;
        Args[0].SetPostType(context, Tools.Common(Args[0], Binding.ValueType.GLOBAL_TYPES));
        var mask = Args[0].PreType.Flag.GetLabelMaskFromValueType();
        for (int i = 1; i < Args.Count; i++)
            Args[i].SetPostType(context, Binding.ValueType.LabelType | Binding.ValueType.ExplicitTypeInfo | mask);
    }

    public Binding.Type SetPostType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        Binding.TypeHelper.Check(context.Diagnostics, name, consumedType,
            Binding.ValueType.Mode | Binding.ValueType.Character | Binding.ValueType.Scene |
            Binding.ValueType.Phase | Binding.ValueType.Voting | Binding.ValueType.Collection);
        var mask = consumedType.Flag.GetLabelMaskFromValueType();
        foreach (var arg in Args)
            arg.SetPostType(context, Binding.ValueType.LabelType | Binding.ValueType.ExplicitTypeInfo | mask);
        return consumedType | Binding.ValueType.Collection;
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        // several labels or types: one check each, joined with ||, in parentheses as a whole
        if (Args.Count > 2)
            output.Write("(");
        for (int i = 1; i < Args.Count; i++)
        {
            if (i > 1)
                output.Write(" || ");
            output.Write("(");
            output.Emit(Args[0]);
            output.Write(").Labels.Contains<");
            output.Emit(Args[i]);
            output.Write(">()");
        }
        if (Args.Count > 2)
            output.Write(")");
    }

    public void Write(Output output, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        output.Write($".Where(_x => ");
        bool first = true;
        foreach (var arg in Args)
        {
            if (first)
                first = false;
            else output.Write(" || ");
            output.Write("_x.Labels.Contains<");
            output.Emit(arg);
            output.Write(">()");
        }
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<item>, <label>, ...)",
            [
                ("<item>", Binding.ValueType.GLOBAL_TYPES),
                ("<label>", Binding.ValueType.LabelType),
                ("...", Binding.ValueType.LabelType),
            ],
            Binding.ValueType.Bool,
            """
            Returns true if `<item>` has at least one of the listed label set.
            """
        );
    }

    public void WritePipedDoc(Output output)
    {
        Registry.WritePipeDoc(
            output,
            $"{Name}(<label>, ...)",
            Binding.ValueType.GLOBAL_TYPES | Binding.ValueType.Collection,
            [
                ("<label>", Binding.ValueType.LabelType),
                ("...", Binding.ValueType.LabelType),
            ],
            Binding.ValueType.GLOBAL_TYPES | Binding.ValueType.Collection,
            """
            Filters the input collection for all elements that have at least one of the listed
            labels set. The returned collection type is identical to the input one.
            """
        );
    }
}

internal sealed class HasNot : ICallFunction, IPipedFunction
{
    public string Name => "has_not";

    public IReadOnlyList<string> Parameters { get; } = [];

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count < 2)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, $"At least two arguments expected: the value and what it is checked for");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Binding.ValueType.Bool;
    }

    public Binding.Type GetPreType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args)
    {
        if (Args.Count == 0)
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "At least one argument expected");
        return consumedType | Binding.ValueType.Collection;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count < 2)
            return;
        Args[0].SetPostType(context, Tools.Common(Args[0], Binding.ValueType.GLOBAL_TYPES));
        var mask = Args[0].PreType.Flag.GetLabelMaskFromValueType();
        for (int i = 1; i < Args.Count; i++)
            Args[i].SetPostType(context, Binding.ValueType.LabelType | Binding.ValueType.ExplicitTypeInfo | mask);
    }

    public Binding.Type SetPostType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        Binding.TypeHelper.Check(context.Diagnostics, name, consumedType,
            Binding.ValueType.Mode | Binding.ValueType.Character | Binding.ValueType.Scene |
            Binding.ValueType.Phase | Binding.ValueType.Voting | Binding.ValueType.Collection);
        var mask = consumedType.Flag.GetLabelMaskFromValueType();
        foreach (var arg in Args)
            arg.SetPostType(context, Binding.ValueType.LabelType | Binding.ValueType.ExplicitTypeInfo | mask);
        return consumedType | Binding.ValueType.Collection;
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count <= 2)
        {
            output.Write("!(");
            output.Emit(Args[0]);
            output.Write(").Labels.Contains<");
            output.Emit(Args[1]);
            output.Write(">()");
            return;
        }
        // several labels: none of them
        output.Write("!(");
        for (int i = 1; i < Args.Count; i++)
        {
            if (i > 1)
                output.Write(" || ");
            output.Write("(");
            output.Emit(Args[0]);
            output.Write(").Labels.Contains<");
            output.Emit(Args[i]);
            output.Write(">()");
        }
        output.Write(")");
    }

    public void Write(Output output, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        // several labels: none of them
        output.Write($".Where(_x => ");
        bool first = true;
        foreach (var arg in Args)
        {
            if (first)
                first = false;
            else output.Write(" && ");
            output.Write("!_x.Labels.Contains<");
            output.Emit(arg);
            output.Write(">()");
        }
        output.Write(")");
    }
    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<item>, <label>, ...)",
            [
                ("<item>", Binding.ValueType.GLOBAL_TYPES),
                ("<label>", Binding.ValueType.LabelType),
                ("...", Binding.ValueType.LabelType),
            ],
            Binding.ValueType.Bool,
            """
            Returns true if `<item>` has none of the listed labels set (the opposite of `has`).
            """
        );
    }

    public void WritePipedDoc(Output output)
    {
        Registry.WritePipeDoc(
            output,
            $"{Name}(<label>, ...)",
            Binding.ValueType.GLOBAL_TYPES | Binding.ValueType.Collection,
            [
                ("<label>", Binding.ValueType.LabelType),
                ("...", Binding.ValueType.LabelType),
            ],
            Binding.ValueType.GLOBAL_TYPES | Binding.ValueType.Collection,
            """
            Filters the input collection for all elements that have none of the listed labels set.
            The returned collection type is identical to the input one.
            """
        );
    }
}

internal sealed class HasCharacter : ICallFunction, IPipedFunction
{
    public string Name => "has_character";

    public IReadOnlyList<string> Parameters { get; } = [];

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count < 2)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, $"At least two arguments expected: the value and what it is checked for");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Binding.ValueType.Bool;
    }

    public Binding.Type GetPreType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args)
    {
        if (Args.Count == 0)
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "At least one argument expected");
        return Binding.ValueType.Character | Binding.ValueType.Collection;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count < 2)
            return;
        Args[0].SetPostType(context, Binding.ValueType.Character);
        for (int i = 1; i < Args.Count; i++)
            Args[i].SetPostType(context, Binding.ValueType.CharacterType | Binding.ValueType.ExplicitTypeInfo);
    }

    public Binding.Type SetPostType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        Binding.TypeHelper.Check(context.Diagnostics, name, consumedType, Binding.ValueType.Character | Binding.ValueType.Scene | Binding.ValueType.Phase | Binding.ValueType.Voting | Binding.ValueType.Collection);
        foreach (var arg in Args)
            arg.SetPostType(context, Binding.ValueType.CharacterType | Binding.ValueType.ExplicitTypeInfo);
        return Binding.ValueType.Character | Binding.ValueType.Collection;
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        // several labels or types: one check each, joined with ||, in parentheses as a whole
        if (Args.Count > 2)
            output.Write("(");
        for (int i = 1; i < Args.Count; i++)
        {
            if (i > 1)
                output.Write(" || ");
            output.Write("(");
            output.Emit(Args[0]);
            output.Write(").Character is ");
            output.Emit(Args[i]);
        }
        if (Args.Count > 2)
            output.Write(")");
    }

    public void Write(Output output, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        output.Write($".Where(_x => _x.Character is ");
        bool first = true;
        foreach (var arg in Args)
        {
            if (first)
                first = false;
            else output.Write(" or ");
            output.Emit(arg);
        }
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<character>, <type>, ...)",
            [
                ("<character>", Binding.ValueType.Character),
                ("<type>", Binding.ValueType.CharacterType),
                ("...", Binding.ValueType.CharacterType),
            ],
            Binding.ValueType.Bool,
            """
            Returns true if `<character>` is at least one of the listed character types.
            """
        );
    }

    public void WritePipedDoc(Output output)
    {
        Registry.WritePipeDoc(
            output,
            $"{Name}(<type>, ...)",
            Binding.ValueType.Character | Binding.ValueType.Collection,
            [
                ("<label>", Binding.ValueType.CharacterType),
                ("...", Binding.ValueType.CharacterType),
            ],
            Binding.ValueType.Character | Binding.ValueType.Collection,
            """
            Filters the input collection for all character that is at least one of the listed
            character types.
            """
        );
    }
}

internal sealed class HasNotCharacter : ICallFunction, IPipedFunction
{
    public string Name => "has_not_character";

    public IReadOnlyList<string> Parameters { get; } = [];

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count < 2)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, $"At least two arguments expected: the value and what it is checked for");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Binding.ValueType.Bool;
    }

    public Binding.Type GetPreType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args)
    {
        if (Args.Count == 0)
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "At least one argument expected");
        return Binding.ValueType.Character | Binding.ValueType.Collection;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count < 2)
            return;
        Args[0].SetPostType(context, Binding.ValueType.Character);
        for (int i = 1; i < Args.Count; i++)
            Args[i].SetPostType(context, Binding.ValueType.CharacterType | Binding.ValueType.ExplicitTypeInfo);
    }

    public Binding.Type SetPostType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        Binding.TypeHelper.Check(context.Diagnostics, name, consumedType, Binding.ValueType.Character | Binding.ValueType.Scene | Binding.ValueType.Phase | Binding.ValueType.Voting | Binding.ValueType.Collection);
        foreach (var arg in Args)
            arg.SetPostType(context, Binding.ValueType.CharacterType | Binding.ValueType.ExplicitTypeInfo);
        return Binding.ValueType.Character | Binding.ValueType.Collection;
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("(");
        output.Emit(Args[0]);
        output.Write(").Character is not ");
        WriteTypes(output, Args.Skip(1));
    }

    public void Write(Output output, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        output.Write(Args.Count <= 1 ? ".Where(_x => _x.Character is  not " : ".Where(_x => _x.Character is not ");
        WriteTypes(output, Args);
        output.Write(")");
    }

    /// <summary>One type, or several in parentheses: <c>(A or B)</c> (the character is none of them).</summary>
    private static void WriteTypes(Output output, IEnumerable<IBoundStatement> types)
    {
        var list = types.ToList();
        if (list.Count > 1)
            output.Write("(");
        for (int i = 0; i < list.Count; i++)
        {
            if (i > 0)
                output.Write(" or ");
            output.Emit(list[i]);
        }
        if (list.Count > 1)
            output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<character>, <type>, ...)",
            [
                ("<character>", Binding.ValueType.Character),
                ("<type>", Binding.ValueType.CharacterType),
                ("...", Binding.ValueType.CharacterType),
            ],
            Binding.ValueType.Bool,
            """
            Returns true if `<character>` is none of the listed character types (the opposite of
            `has_character`).
            """
        );
    }

    public void WritePipedDoc(Output output)
    {
        Registry.WritePipeDoc(
            output,
            $"{Name}(<type>, ...)",
            Binding.ValueType.Character | Binding.ValueType.Collection,
            [
                ("<label>", Binding.ValueType.CharacterType),
                ("...", Binding.ValueType.CharacterType),
            ],
            Binding.ValueType.Character | Binding.ValueType.Collection,
            """
            Filters the input collection for all character that are none of the listed character
            types.
            """
        );
    }
}

internal sealed class SetVisible : ICallFunction, IEffectFunction
{
    public bool HasEffect(int argumentCount) => true;

    public string Name => "set_visible";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 2)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Only two arguments expected");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Binding.ValueType.Void | Binding.ValueType.Mutable;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, Binding.ValueType.Label | Binding.ValueType.TargetCharacter | Binding.ValueType.Character);
        if (Args.Count != 2)
            return;
        if (Args[1].PreType.CollectionDepth > 0)
            Args[1].SetPostType(context, Binding.ValueType.Character | Binding.ValueType.Collection);
        else
            Args[1].SetPostType(context, Binding.ValueType.Character);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.MakeVisible(game, ");
        output.Emit(Args[0]);
        output.Write(", ");
        output.Emit(Args[1]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<target>, <characters>)",
            [
                ("<target>", Binding.ValueType.Label | Binding.ValueType.TargetCharacter | Binding.ValueType.Character),
                ("<character>", Binding.ValueType.Character | Binding.ValueType.Collection),
            ],
            Binding.ValueType.Void | Binding.ValueType.Mutable,
            """
            If `<target>` is a character label: Makes the `<target>` visible for all `<character>`.
            This ignores the default `view` function of the label.

            If `<target>` is a character: Makes the true identity of `<target>` visible for all
            `<character>`. This ignores the default `view` function of the character.

            There is a fast path if `<character>` is not a collection but a single character.
            """
        );
    }
}

internal sealed class SetInvisible : ICallFunction, IEffectFunction
{
    public bool HasEffect(int argumentCount) => true;

    public string Name => "set_invisible";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 2)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Only two arguments expected");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Binding.ValueType.Void | Binding.ValueType.Mutable;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, Binding.ValueType.Label | Binding.ValueType.TargetCharacter | Binding.ValueType.Character);
        if (Args.Count != 2)
            return;
        if (Args[1].PreType.CollectionDepth > 0)
            Args[1].SetPostType(context, Binding.ValueType.Character | Binding.ValueType.Collection);
        else
            Args[1].SetPostType(context, Binding.ValueType.Character);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.MakeInvisible(game, ");
        output.Emit(Args[0]);
        output.Write(", ");
        output.Emit(Args[1]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<target>, <characters>)",
            [
                ("<target>", Binding.ValueType.Label | Binding.ValueType.TargetCharacter | Binding.ValueType.Character),
                ("<character>", Binding.ValueType.Character | Binding.ValueType.Collection),
            ],
            Binding.ValueType.Void | Binding.ValueType.Mutable,
            """
            If `<target>` is a character label: Makes the `<target>` no longer visible for all
            `<character>`. It can still be visible due to the `view` function of the label.

            If `<target>` is a character: Makes the true identity of `<target>` no longer visible
            for all `<character>`.It can still be visible due to the `view` function of the
            character.

            There is a fast path if `<character>` is not a collection but a single character.
            """
        );
    }
}

internal sealed class Filter : IPipedFunction, ICustomArgumentHandler
{
    public string Name => "filter";

    public IReadOnlyList<string> Parameters { get; } = ["variable", "condition"];

    public Binding.Type GetPreType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args)
    {
        if (Args.Count != 2)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "two arguments expected");
            return Binding.ValueType.Void;
        }
        if (!consumedType.HasFlag(Binding.ValueType.Collection))
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Expect a collection to be piped in");
            return Binding.ValueType.Void;
        }
        var varName = Tools.ExpectVariable(context, Args[0]);
        if (varName is null)
            return Binding.ValueType.Void;
        var argContext = new Context(context);
        argContext.Add(varName, consumedType.RemoveCollection());
        _ = Args[1].GetPreType(argContext);
        return consumedType.EnforceCollection();
    }

    public Binding.Type SetPostType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        // the wrong number of arguments is already reported
        if (Args.Count != 2)
            return expected;
        var varName = Tools.ExpectVariable(context, Args[0]);
        if (varName is null)
            return Binding.ValueType.Void;
        var argContext = new Context(context);
        argContext.Add(varName, expected.RemoveCollection());
        Args.At(1)?.SetPostType(argContext, Binding.ValueType.Bool);
        return expected;
    }

    public void Write(Output output, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        output.Write(".Where(");
        output.Emit(Args[0]);
        output.Write(" =>");
        output.WriteLine();
        output.WriteBlockBegin();
        output.Write("return ");
        output.Emit(Args[1]);
        output.WriteLine(";");
        output.Pop();
        output.Write("})");
    }

    public void WritePipedDoc(Output output)
    {
        Registry.WritePipeDoc(
            output,
            $"{Name}(<variable>, <condition>)",
            Binding.ValueType.None | Binding.ValueType.Collection,
            [
                ("<variable>", Binding.ValueType.None),
                ("<condition>", Binding.ValueType.Bool),
            ],
            Binding.ValueType.None | Binding.ValueType.Collection,
            """
            Filters the input for all elements for that `<condition>` returns true. `<variable>`
            is the variable that is only available inside `<condition>`. The arguments can be
            named: `filter(variable = $x, condition = $x != @this)`.

            ```
            let $active = $labels | filter($lbl,
                if let $value = get_with($lbl, label MyLabel, counter) {
                    $value >= 2
                } else {
                    false
                }
            )
            ```
            """
        );
    }
}

internal sealed class Labels : ICallFunction
{
    public string Name => "labels";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 1)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "one argument expected");
            return Binding.ValueType.Void;
        }
        if (Args[0].Name is not null)
            context.Diagnostics.Error(DiagnosticCodes.Call, Args[0], $"Argument is not allowed to have a name");
        return Binding.ValueType.Label | Binding.ValueType.Collection |
            TypeHelper.GetLabelMaskFromValueType(Args[0].PreType.Flag);
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        var allowed = Binding.ValueType.Mode | Binding.ValueType.Character | Binding.ValueType.Scene |
            Binding.ValueType.Phase | Binding.ValueType.Voting;

        if (Args.At(0) is { } first)
            first.SetPostType(context, Tools.Common(first, allowed));
        if (Args.Count > 0)
            Binding.TypeHelper.CheckIfOnlyOneSet(context.Diagnostics, Args[0], Args[0].PreType.Flag, allowed);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("(");
        output.Emit(Args[0]);
        output.Write(").Labels");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<target>)",
            [
                ("<target>", Binding.ValueType.Mode | Binding.ValueType.Character | Binding.ValueType.Scene |
                    Binding.ValueType.Phase | Binding.ValueType.Voting),
            ],
            Binding.ValueType.Label | Binding.ValueType.Collection,
            """
            Returns all stored label to `<target>`.
            """
        );
    }
}

internal sealed class Add : ICallFunction, IEffectFunction
{
    public bool HasEffect(int argumentCount) => true;

    public string Name => "add";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count < 2)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "two or more arguments expected");
            return Binding.ValueType.Void;
        }
        for (int i = 0; i < Args.Count; ++i)
        {
            if (i < 2 && Args[i].Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, Args[i], $"Argument is not allowed to have a name");
            if (i >= 2 && Args[i].Name is null)
                context.Diagnostics.Error(DiagnosticCodes.Call, Args[i], $"Argument must have a name that is associated with the label");
        }
        return Binding.ValueType.Label | Binding.ValueType.Mutable | (Args[0].PreType.Flag & Binding.ValueType.LABEL_TARGET);
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        var allowed = Binding.ValueType.Mode | Binding.ValueType.Character | Binding.ValueType.Scene |
            Binding.ValueType.Phase | Binding.ValueType.Voting;

        if (Args.At(0) is { } first)
            first.SetPostType(context, Tools.Common(first, allowed));
        if (Args.Count > 0)
            Binding.TypeHelper.CheckIfOnlyOneSet(context.Diagnostics, Args[0], Args[0].PreType.Flag, allowed);

        var type = Binding.ValueType.LabelType | Binding.ValueType.ExplicitTypeInfo |
            (Args.Count == 0 ? Binding.ValueType.None : TypeHelper.GetLabelMaskFromValueType(Args[0].PreType.Flag));
        Args.At(1)?.SetPostType(context, type);
        var label = Args.Count < 2 ? null : Tools.ExpectArgAsLabel(context, Args[1]);
        if (label is not null)
        {
            var defined = new HashSet<string>();
            for (int i = 2; i < Args.Count; ++i)
            {
                if (Args[i].Name is null)
                    continue;
                var with = label.GetWith(Args[i].Name!.Text);
                if (with is null)
                {
                    context.Diagnostics.Error(DiagnosticCodes.Call, Args[i].Name!, $"Name {Args[i].Name} not defined for label {label.Name.Text}");
                    continue;
                }
                Args[i].SetPostType(context, with.GetValueType());
                if (!defined.Add(Args[i].Name!.Text))
                {
                    context.Diagnostics.Error(DiagnosticCodes.Call, Args[i].Name!, $"Cannot redefine {Args[i].Name}");
                    continue;
                }
            }
            var missing = label.Withs.Select(x => x.Name.Text)
                .Where(x => !defined.Contains(x))
                .ToList();
            if (missing.Count > 0)
                context.Diagnostics.Error(DiagnosticCodes.Call, name, $"Not all member of label {label.Name.Text} are defined. Missing: {string.Join(", ", missing)}");
        }
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.Add(");
        if (!Args[0].PreType.HasFlag(Binding.ValueType.Mode))
            output.Write("game, ");
        output.Emit(Args[0]);
        output.Write(", new ");
        output.Emit(Args[1]);
        if (Args.Count > 2)
        {
            output.WriteLine("(");
            output.Push();
            for (int i = 2; i < Args.Count; ++i)
            {
                output.Write($"{CSharp.Identifier(Args[i].Name?.Text ?? "")}: ");
                output.Emit(Args[i]);
                if (i + 1 < Args.Count)
                    output.WriteLine(",");
                else output.WriteLine();
            }
            output.Pop();
            output.Write("))");
        }
        else output.Write("())");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<target>, <label>, <args...>)",
            [
                ("<target>", Binding.ValueType.Mode | Binding.ValueType.Character | Binding.ValueType.Scene |
                    Binding.ValueType.Phase | Binding.ValueType.Voting),
                ("<label>", Binding.ValueType.Label),
                ("<args...>", Binding.ValueType.None),
            ],
            Binding.ValueType.Label | Binding.ValueType.Mutable,
            """
            Create a new `<label>`, add it to `<target>` and return it for further usage.
            `<args...>` is the list of all named arguments that are used to define additional meta
            data of the new label. All meta data fields have to be defined at creation!

            ```
            label MyLabel {
                with int num;
                with string name;
                // ...
            }
            // ...
            let $newLabel = add(@target, label MyLabel, num=1, name="name");
            ```
            """
        );
    }
}

internal sealed class GetWith : ICallFunction, ICustomArgumentHandler, ICustomChildrenIterator<BoundArgument>
{
    public string Name => "get_with";

    public IEnumerable<ISourceNode> GetChildren(List<BoundArgument> args)
    {
        if (args.Count >= 1)
            yield return args[0];
        if (args.Count >= 2)
            yield return args[1];
    }

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 3)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "three arguments expected");
            return Binding.ValueType.Void;
        }
        _ = Args[0].GetPreType(context);
        _ = Args[1].GetPreType(context);
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg, $"Argument is not allowed to have a name");
        var label = Tools.ExpectArgAsLabel(context, Args[1]);
        var fieldName = Tools.ExpectName(context, Args[2]);
        if (label is null || fieldName is null)
        {
            return Binding.ValueType.Void;
        }
        var field = label.GetWith(fieldName);
        if (field is null)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, Args[2], $"Field `{fieldName}` is not defined for the label `{label.Name.Text}`.");
            return Binding.ValueType.Void;
        }
        return field.GetValueType() | Binding.ValueType.Optional;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, Binding.ValueType.Label);
        Args.At(1)?.SetPostType(context, Binding.ValueType.LabelType | Binding.ValueType.ExplicitTypeInfo);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.GetField<");
        output.Emit(Args[1]);
        output.Write(", ");
        output.WriteType(expected & ~Binding.ValueType.Optional);
        output.Write(">(");
        output.Emit(Args[0]);
        output.Write(", _x => _x.Member_");
        output.Write((Args[2].Value as BoundName)?.Name.Text ?? "");
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<label>, <type>, <field>)",
            [
                ("<label>", Binding.ValueType.Label),
                ("<type>", Binding.ValueType.LabelType),
                ("<field>", Binding.ValueType.None),
            ],
            Binding.ValueType.None | Binding.ValueType.Optional,
            """
            Access the `<field>` of the specified `<label>` instance, which was set when adding the
            label to its target. If the `<label>` is not of the given `<type>`, this will return
            just an empty value which can be handled using an if-let statement.

            ```
            label MyLabel {
                with string Name;
                //...
            ```

            ```
            if let $name = get_with($label, label MyLabel, Name) {
                notify $name
            }
            ```
            """
        );
    }
}

internal sealed class Remove : ICallFunction, IEffectFunction
{
    public bool HasEffect(int argumentCount) => true;

    public string Name => "remove";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 2)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Only two arguments expected");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Binding.ValueType.Void | Binding.ValueType.Mutable;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        var allowed = Binding.ValueType.Mode | Binding.ValueType.Character | Binding.ValueType.Scene |
            Binding.ValueType.Phase | Binding.ValueType.Voting;
        if (Args.At(0) is { } first)
            first.SetPostType(context, Tools.Common(first, allowed));
        if (Args.Count > 0)
            Binding.TypeHelper.CheckIfOnlyOneSet(context.Diagnostics, Args[0], Args[0].PreType.Flag, allowed);

        if (Args.Count != 2)
            return;
        var type = TypeHelper.GetLabelMaskFromValueType(Args[0].PreType.Flag);
        if (Args[1].PreType.HasFlag(Binding.ValueType.LabelType | Binding.ValueType.Label))
            type |= Binding.ValueType.LabelType | Binding.ValueType.Label;
        else if (Args[1].PreType.HasFlag(Binding.ValueType.LabelType))
            type |= Binding.ValueType.LabelType | Binding.ValueType.ExplicitTypeInfo;
        else if (Args[1].PreType.HasFlag(Binding.ValueType.Label))
            type |= Binding.ValueType.Label;
        else type |= Binding.ValueType.LabelType | Binding.ValueType.Label;
        Args.At(1)?.SetPostType(context, type);

    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args[1].PostType.HasFlag(Binding.ValueType.ExplicitTypeInfo))
        {
            output.Write("Werewolf.Theme.Tools.Remove<");
            output.Emit(Args[1]);
            output.Write(">(");
            if (!Args[0].PreType.HasFlag(Binding.ValueType.Mode))
                output.Write("game, ");
            output.Emit(Args[0]);
            output.Write(")");
        }
        else
        {
            output.Write("Werewolf.Theme.Tools.Remove(");
            if (!Args[0].PreType.HasFlag(Binding.ValueType.Mode))
                output.Write("game, ");
            output.Emit(Args[0]);
            output.Write(", ");
            output.Emit(Args[1]);
            output.Write(")");
        }
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<target>, <label>)",
            [
                ("<target>", Binding.ValueType.Mode | Binding.ValueType.Character | Binding.ValueType.Scene |
                    Binding.ValueType.Phase | Binding.ValueType.Voting),
                ("<label>", Binding.ValueType.Label),
            ],
            Binding.ValueType.Void | Binding.ValueType.Mutable,
            """
            Remove all `<label>` to all `<target>`.
            """
        );
    }
}

internal sealed class Empty : ICallFunction
{
    public string Name => "empty";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 1)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Only one argument expected");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Binding.ValueType.Bool;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, Args[0].PreType.EnforceCollection());
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("!(");
        output.Emit(Args[0]);
        output.Write(").Any()");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<col>)",
            [
                ("<col>", Binding.ValueType.Collection),
            ],
            Binding.ValueType.Bool,
            """
            Returns true if `<col>` is empty.
            """
        );
    }
}

internal sealed class Any : ICallFunction
{
    public string Name => "any";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 1)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Only one argument expected");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Binding.ValueType.Bool;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, Args[0].PreType.EnforceCollection());
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Emit(Args[0]);
        output.Push();
        output.WriteLine(".Any()");
        output.Pop();
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<col>)",
            [
                ("<col>", Binding.ValueType.Collection),
            ],
            Binding.ValueType.Bool,
            """
            Returns true if `<col>` contains at least one element.
            """
        );
    }
}

internal sealed class Length : ICallFunction
{
    public string Name => "length";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 1)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Only one argument expected");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Binding.ValueType.Int;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, Args[0].PreType.EnforceCollection());
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("(");
        output.Emit(Args[0]);
        output.Write(").Count()");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<col>)",
            [
                ("<col>", Binding.ValueType.Collection),
            ],
            Binding.ValueType.Int,
            """
            Returns the length of `<col>`.
            """
        );
    }
}

internal sealed class Rand : ICallFunction, IEffectFunction
{
    public bool HasEffect(int argumentCount) => true;

    public string Name => "rand";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 1)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Only one argument expected");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Binding.ValueType.Int;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, Binding.ValueType.Int);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.GetRandom(");
        output.Emit(Args[0]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<max>)",
            [
                ("<max>", Binding.ValueType.Int),
            ],
            Binding.ValueType.Int,
            """
            Returns a random number between 0 and `<max>`-1.
            """
        );
    }
}
internal sealed class Get : ICallFunction, IPipedFunction
{
    public string Name => "get";

    public IReadOnlyList<string> Parameters { get; } = ["index"];

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 2)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Only two arguments expected");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Args[1].PreType.RemoveCollection() | Binding.ValueType.Optional;
    }

    public Binding.Type GetPreType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args)
    {
        if (Args.Count != 1)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Only one argument expected");
            return Binding.ValueType.Void;
        }
        return consumedType.RemoveCollection().MakeOptional();
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, Binding.ValueType.Int);
        Args.At(1)?.SetPostType(context, Args[1].PreType.EnforceCollection().RemoveOptional());
    }

    public Binding.Type SetPostType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, Binding.ValueType.Int);
        return consumedType.EnforceCollection().RemoveOptional();
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.Get(");
        output.Emit(Args[1]);
        output.Write(", ");
        output.Emit(Args[0]);
        output.Write(")");
    }

    public void Write(Output output, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        output.Write(".Get(");
        output.Emit(Args[0]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<index>, <col>)",
            [
                ("<index>", Binding.ValueType.Int),
                ("<col>", Binding.ValueType.Collection),
            ],
            Binding.ValueType.Optional,
            """
            Returns the `<index>` element from the collection `<col>`.
            """
        );
    }

    public void WritePipedDoc(Output output)
    {
        Registry.WritePipeDoc(
            output,
            $"{Name}(<index>)",
            Binding.ValueType.Collection,
            [
                ("<index>", Binding.ValueType.Int),
            ],
            Binding.ValueType.Optional,
            """
            Returns the `<index>` element from the piped collection. The argument can be named:
            `get(index = 0)`.
            """
        );
    }
}


internal sealed class Get2 : ICallFunction
{
    public string Name => "get2";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 2)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Only two arguments expected");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Args[1].PreType.RemoveCollection();
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, Binding.ValueType.Int);
        Args.At(1)?.SetPostType(context, Args[1].PreType.EnforceCollection(2));
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        // the index of the runtime is an int, the integers of the logic are 64 bit
        output.Write("Werewolf.Theme.Tools.GetCol((int)(");
        output.Emit(Args[0]);
        output.Write("), ");
        output.Emit(Args[1]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<index>, <col>)",
            [
                ("<index>", Binding.ValueType.Int),
                ("<col>", new(Binding.ValueType.Collection, 2)),
            ],
            Binding.ValueType.None,
            """
            Returns the `<index>` collection from the nested collection `<col>`. If `<index>`
            doesn't exist in `<col>` an empty collection will be returned.
            """
        );
    }
}

internal sealed class Shuffle : ICallFunction, IEffectFunction
{
    public bool HasEffect(int argumentCount) => true;

    public string Name => "shuffle";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 1)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Only one argument expected");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Args[0].PreType.EnforceCollection();
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, Args[0].PreType.EnforceCollection());
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.Shuffle(");
        output.Emit(Args[0]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<col>)",
            [
                ("<col>", Binding.ValueType.Collection),
            ],
            Binding.ValueType.Collection,
            """
            Shuffles all entries in `<col>` and returns a collection with all entries in random
            order.
            """
        );
    }
}

internal sealed class Split : ICallFunction
{
    public string Name => "split";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 2)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Only two arguments expected");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Args[1].PreType.AddCollection();
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, Binding.ValueType.Int);
        Args.At(1)?.SetPostType(context, Args[1].PreType.EnforceCollection());
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.Split(");
        output.Emit(Args[0]);
        output.Write(", ");
        output.Emit(Args[1]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<count>, <col>)",
            [
                ("<count>", Binding.ValueType.Int),
                ("<col>", Binding.ValueType.Collection),
            ],
            new(Binding.ValueType.Collection, 2),
            $"""
            Split `<col>` in `<count>` collections and return them in a nested collection. It tries
            to spread the elements evenly. If `<count>` is larger than the number of entries in
            `<col>`, the last elements in the returned collection will be empty. If `<count>` is
            smaller or equal zero, it will behave like you have specified `<count>`=1.

            You can only split up to {int.MaxValue} groups!
            """
        );
    }
}

internal sealed class Enabled : ICallFunction, IEffectFunction
{
    /// <summary>With a second argument it enables or disables the character.</summary>
    public bool HasEffect(int argumentCount) => argumentCount == 2;

    public string Name => "enabled";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count is 0 or > 2)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Only one or two arguments expected");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        return Args.Count == 2 ? Binding.ValueType.Bool | Binding.ValueType.Mutable : Binding.ValueType.Bool;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, Binding.ValueType.Character);
        Args.At(1)?.SetPostType(context, Binding.ValueType.Bool);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("(");
        output.Emit(Args[0]);
        output.Write(").Enabled");
        if (Args.Count == 2)
        {
            output.Write(" = ");
            output.Emit(Args[1]);
        }
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<character>, <state>)",
            [
                ("<character>", Binding.ValueType.Character),
                ("<state>", Binding.ValueType.Bool),
            ],
            Binding.ValueType.Mutable | Binding.ValueType.Bool,
            $"""
            Enable or disable the specified character. The argument `<state>` is optional and if
            omitted the call will just return the current value and doesn't mutate any state.

            Disabling a character removes it from the collection `@character` and enabling it adds
            it to the collection `@character` again. The collection `@all_character` is unchanged.

            The enable state is similar to a label but it is respected by the core systems.
            """
        );
    }
}

internal sealed class Flatten : ICallFunction, IPipedFunction
{
    public string Name => "flatten";

    public IReadOnlyList<string> Parameters { get; } = [];

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count is not 1)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Only one argument expected");
            return Binding.ValueType.Void;
        }
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        CheckNested(name, context, Args[0].PreType);
        return Args[0].PreType.RemoveCollection().EnforceCollection();
    }

    public Binding.Type GetPreType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args)
    {
        if (Args.Count != 0)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "No arguments expected");
            return Binding.ValueType.Void;
        }
        CheckNested(name, context, consumedType);
        return consumedType.RemoveCollection().EnforceCollection();
    }

    /// <summary>Only a collection of collections can be flattened.</summary>
    private static void CheckNested(Identifier name, Context context, Binding.Type type)
    {
        if (type.CollectionDepth < 2 && !type.HasFlag(Binding.ValueType.Void))
            context.Diagnostics.Error(DiagnosticCodes.Type, name,
                $"`flatten` needs a collection of collections, e.g. `flatten({{ {{1}}, {{2}} }})`. (returned: {type})");
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, expected.AddCollection());
    }

    public Binding.Type SetPostType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        return expected.AddCollection();
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("(");
        output.Emit(Args[0]);
        output.Write(").SelectMany(_x => _x)");
    }

    public void Write(Output output, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
    {
        output.Write(".SelectMany(_x => _x)");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<collection>)",
            [
                ("<collection>", new Binding.Type(Binding.ValueType.Collection, 2)),
            ],
            new Binding.Type(Binding.ValueType.Collection, 1),
            $"""
            Flattens the `<collection>` by concatting all contained lists.
            """
        );
    }

    public void WritePipedDoc(Output output)
    {
        Registry.WritePipeDoc(
            output,
            $"{Name}()",
            new Binding.Type(Binding.ValueType.Collection, 2),
            [],
            new Binding.Type(Binding.ValueType.Collection, 1),
            $"""
            Flattens the piped collection by concatting all contained lists.
            """
        );
    }
}

internal sealed class Cancel : ICallFunction, IEffectFunction
{
    public bool HasEffect(int argumentCount) => true;

    public string Name => "cancel";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 1)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "one argument expected");
            return Binding.ValueType.Void;
        }
        if (Args[0].Name is not null)
            context.Diagnostics.Error(DiagnosticCodes.Call, Args[0], $"Argument is not allowed to have a name");
        return Binding.ValueType.Void | Binding.ValueType.Mutable;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        Args.At(0)?.SetPostType(context, Binding.ValueType.Voting);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.Cancel(game, ");
        output.Emit(Args[0]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<voting>)",
            [
                ("<voting>", Binding.ValueType.Voting),
            ],
            Binding.ValueType.Void | Binding.ValueType.Mutable,
            """
            Cancels the referenced `<voting>` instance and removes it from the game. There is no
            voting result handler called.

            If you cancel all existing votings and the game rule `AutoFinishRounds` is active, the
            next scene will be started.

            There is no need to cancel a voting in its result handler, because the voting is
            automatically removed after finishing this handler.
            """
        );
    }
}

/// <summary><c>min(col)</c> and <c>max(col)</c>: the smallest or largest number of a collection.</summary>
internal abstract class Extreme : ICallFunction, IPipedFunction
{
    public abstract string Name { get; }

    /// <summary>The C# method of <c>Werewolf.Theme.Tools</c>.</summary>
    protected abstract string Method { get; }

    /// <summary>"smallest" or "largest".</summary>
    protected abstract string Word { get; }

    public IReadOnlyList<string> Parameters { get; } = [];

    private static readonly Binding.Type Numbers = new(Binding.ValueType.Int | Binding.ValueType.Collection, 1);

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 1)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "One argument expected: a collection of numbers");
            return Binding.ValueType.Void;
        }
        if (Args[0].Name is not null)
            context.Diagnostics.Error(DiagnosticCodes.Call, Args[0].Name!, "Argument is not allowed to have a name");
        return Binding.ValueType.Int | Binding.ValueType.Optional;
    }

    public Binding.Type GetPreType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args)
    {
        if (Args.Count != 0)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, $"No argument expected: `| {Name}()`");
            return Binding.ValueType.Void;
        }
        return Binding.ValueType.Int | Binding.ValueType.Optional;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
        => Args.At(0)?.SetPostType(context, Numbers);

    public Binding.Type SetPostType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
        => Numbers;

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write($"Werewolf.Theme.Tools.{Method}(");
        output.Emit(Args[0]);
        output.Write(")");
    }

    public void Write(Output output, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected)
        => output.Write($".{Method}()");

    private string Doc =>
        $$"""
        Returns the {{Word}} number of `<col>`; empty if `<col>` is empty. Only numbers have an
        order, so `<col>` is a collection of numbers. It can be piped: `<col> | {{Name}}()`.

        ```
        let $numbers = { 3, 1, 2 };
        if let $n = $numbers | {{Name}}() { ... }
        ```
        """;

    public void WriteCallDoc(Output output)
        => Registry.WriteCallDoc(
            output,
            $"{Name}(<col>)",
            [("<col>", Numbers)],
            Binding.ValueType.Int | Binding.ValueType.Optional,
            Doc);

    public void WritePipedDoc(Output output)
        => Registry.WritePipeDoc(
            output,
            $"{Name}()",
            Numbers,
            [],
            Binding.ValueType.Int | Binding.ValueType.Optional,
            Doc);
}

internal sealed class Min : Extreme
{
    public override string Name => "min";

    protected override string Method => "MinOrNone";

    protected override string Word => "smallest";
}

internal sealed class Max : Extreme
{
    public override string Name => "max";

    protected override string Method => "MaxOrNone";

    protected override string Word => "largest";
}

/// <summary><c>unlock_win()</c>: ends the lock of the win conditions at the start of a game.</summary>
internal sealed class UnlockWin : ICallFunction, IEffectFunction
{
    public bool HasEffect(int argumentCount) => true;

    public string Name => "unlock_win";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args.Count != 0)
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "No argument expected: `unlock_win()`");
        return Binding.ValueType.Void | Binding.ValueType.Mutable;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
        => output.Write("Werewolf.Theme.Tools.UnlockWin(game)");

    public void WriteCallDoc(Output output)
        => Registry.WriteCallDoc(
            output,
            $"{Name}()",
            [],
            Binding.ValueType.Void | Binding.ValueType.Mutable,
            """
            Lets the win conditions count. If the code of a mode calls `unlock_win()` anywhere,
            every game of the mode starts with its win conditions locked: nobody wins, also when a
            win condition is true, until the first call. So the logic can finish a preparation
            first, e.g. a role that swaps its card at the start, before the game can end. Later
            calls change nothing.

            ```
            scene GameStart {
                phase Start;
                func start { unlock_win(); }
            }
            ```
            """);
}
