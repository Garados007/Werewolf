using W5Logic.Binding;
using Type = W5Logic.Binding.Type;
using ValueType = W5Logic.Binding.ValueType;

namespace W5Logic;

/// <summary>
/// Writes the C# code of the bound tree: code blocks, statements and expressions. A node is
/// written with its pre type (what it returns) converted to its post type (what its parent
/// expects).
/// </summary>
internal static class CodeEmitter
{
    /// <summary>
    /// Writes the statements of a block; with <paramref name="hasReturn"/> the last one is
    /// returned. Nothing for <c>null</c>.
    /// </summary>
    /// <param name="optional">the value is returned as this optional type (see
    /// <see cref="EmitBlock(Output, BoundBlock, bool, bool, Binding.Type?)"/>)</param>
    public static void EmitBlock(this Output output, BoundBlock? block, bool hasReturn, Binding.Type? optional = null)
    {
        if (block is null)
            return;
        if (block.Parts.Count > 0)
        {
            // a merged block: each part in its own C# block (the variables of a part are its
            // own); the values of the parts of the bases are unused, the last part gives the value
            for (var i = 0; i < block.Parts.Count; i++)
            {
                var part = block.Parts[i];
                var last = i + 1 == block.Parts.Count;
                output.WriteBlockBegin();
                output.EmitBlock(part, hasReturn && last, !last && !part.PostType.HasFlag(ValueType.Void), last ? optional : null);
                output.WriteBlockEnd();
            }
            return;
        }
        output.EmitBlock(block, hasReturn, false, optional);
    }

    /// <param name="discard">the value of the last statement is not used: <c>_ = value;</c></param>
    private static void EmitBlock(this Output output, BoundBlock block, bool hasReturn, bool discard)
        => output.EmitBlock(block, hasReturn, discard, null);

    /// <summary>
    /// Writes the statements of a block. With <paramref name="optional"/> the returned value is
    /// made this optional type, unless it is already optional: C# has no implicit conversion from
    /// an interface (a collection) to a OneOf, and a collection literal needs its own type.
    /// </summary>
    private static void EmitBlock(this Output output, BoundBlock block, bool hasReturn, bool discard, Binding.Type? optional)
    {
        output.WriteLine($"// pre:  {block.PreType}");
        output.WriteLine($"// post: {block.PostType}");
        var statements = block.Statements;
        for (int i = 0; i < statements.Count; i++)
        {
            output.BeginStatement(statements[i]);
            var unused = false;
            var wrap = false;
            if (hasReturn && i + 1 == statements.Count)
            {
                output.Write("return ");
                if (optional is { } type && !statements[i].PreType.HasFlag(ValueType.Optional))
                {
                    wrap = true;
                    output.WriteType(type);
                    output.Write(".FromT0(");
                }
            }
            else if (discard && i + 1 == statements.Count)
                output.Write("_ = ");
            else if (IsUnusedValue(statements[i]))
            {
                // a value without effect is no C# statement (CS0201)
                unused = true;
                output.Write("_ = (");
            }
            output.Emit(statements[i]);
            if (unused || wrap)
                output.Write(")");
            if (statements[i] is IBoundExpression ||
                (statements[i] is BoundIfLet ifLet && !ifLet.PostType.HasFlag(ValueType.Void)) ||
                (statements[i] is BoundIf @if && !@if.PostType.HasFlag(ValueType.Void))
            )
                output.WriteLine(";");
            output.EndStatement();
        }
    }

    /// <summary>
    /// An expression statement whose value is not used and that changes nothing (<c>1</c> in
    /// <c>{ add(...); 1 }</c> where no value is expected). The statements that are written as C#
    /// statements (<c>if</c>, <c>for</c>, a block) and the calls with an effect are none.
    /// </summary>
    private static bool IsUnusedValue(IBoundStatement statement)
        => statement is IBoundExpression and not (BoundIf or BoundIfLet or BoundFor or BoundBlockExpression)
            && statement.PostType.HasFlag(ValueType.Void)
            && !statement.PreType.HasFlag(ValueType.Void)
            && !statement.PreType.HasFlag(ValueType.Mutable);

    /// <summary>
    /// Writes the statements of a block; the last one is returned unless the block is expected to
    /// be void.
    /// </summary>
    public static void EmitBlock(this Output output, BoundBlock? block)
        => output.EmitBlock(block, block is not null && !block.PostType.HasFlag(ValueType.Void));

    /// <summary>Writes a statement, an expression, an argument (its value) or a block.</summary>
    public static void Emit(this Output output, IBoundStatement node)
    {
        switch (node)
        {
            case BoundStatement statement:
                Emit(output, statement);
                break;
            case BoundBlock block:
                output.EmitBlock(block);
                break;
            case BoundArgument argument:
                if (argument.Value is not null)
                    output.Emit(argument.Value);
                break;
            default:
                throw new InvalidOperationException($"Unexpected node {node.GetType().Name}");
        }
    }

    private static void Emit(Output output, BoundStatement node)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        var preType = node.PreType;
        var postType = node.PostType;
        uint rewrap = preType.CollectionDepth < postType.CollectionDepth ? postType.CollectionDepth - preType.CollectionDepth : 0u;
        bool mapCharacterInOption = postType.HasFlag(ValueType.OptionType) && !preType.HasFlag(ValueType.OptionType)
            && preType.HasFlag(ValueType.Character);

        for (uint i = 0; i < rewrap; i++)
            output.Write("Werewolf.Theme.Tools.Rewrap(");
        if (mapCharacterInOption && preType.CollectionDepth == 0)
            output.Write("new CharacterOption(game, ");
        EmitNode(output, node);
        if (mapCharacterInOption)
        {
            if (preType.CollectionDepth > 0)
            {
                output.Push();
                output.Write(".Select(_x => (Werewolf.Theme.VoteOption)new CharacterOption(game, _x)");
                output.Pop();
            }
            output.Write(")");
        }
        for (uint i = 0; i < rewrap; i++)
            output.Write(")");
    }

    private static void EmitNode(Output output, BoundStatement node)
    {
        switch (node)
        {
            case BoundSpawnVoting x: SpawnVoting(output, x); break;
            case BoundSpawnSequence x: SpawnSequence(output, x); break;
            case BoundSpawnEvent: output.WriteLine("game.AddRandomEvent();"); break;
            case BoundNotifyCharacters x: NotifyCharacters(output, x); break;
            case BoundNotify x: Notify(output, x); break;
            case BoundIfLet x: IfLet(output, x); break;
            case BoundIf x: If(output, x); break;
            case BoundFor x: For(output, x); break;
            case BoundLet x: Let(output, x); break;
            case BoundPipe x: Pipe(output, x); break;
            case BoundComparison x: Comparison(output, x); break;
            case BoundBinary x: Binary(output, x); break;
            case BoundIn x: In(output, x); break;
            case BoundNot x:
                output.Write("!(");
                EmitOptional(output, x.Value);
                output.Write(")");
                break;
            case BoundNegate x:
                output.Write("-(");
                EmitOptional(output, x.Value);
                output.Write(")");
                break;
            case BoundCollection x: Collection(output, x); break;
            case BoundGlobal x: x.Global?.Write(output); break;
            case BoundVariable x: output.Write(Variable(x)); break;
            case BoundName x: Name(output, x); break;
            case BoundCall { Function: Functions.Invariants.Assert } x: Assert(output, x); break;
            case BoundCall x: x.Function?.Write(output, x.Values, x.PostType); break;
            case BoundString x: output.Write(x.Value.Text); break;
            case BoundBool x: output.Write(x.Value ? "true" : "false"); break;
            // the integers of the logic are 64 bit
            case BoundInteger x: output.Write(x.Value.Text + "L"); break;
            case BoundTypedName x: TypedName(output, x); break;
            case BoundBlockExpression x: BlockExpression(output, x); break;
            default:
                throw new InvalidOperationException($"Unexpected node {node.GetType().Name}");
        }
    }

    /// <summary>
    /// Writes a value at a place that gives a C# collection expression no type (the receiver of
    /// <c>.Select</c>, the collection of a <c>foreach</c>): an empty collection is written with its
    /// type, every other value as usual.
    /// </summary>
    private static void EmitReceiver(this Output output, IBoundStatement node)
    {
        if (node is BoundCollection { Values.Count: 0 } collection)
        {
            output.Write("new ");
            output.WriteType(collection.PostType, true);
            output.Write("()");
        }
        else output.Emit(node);
    }

    private static void EmitOptional(Output output, IBoundStatement? node)
    {
        if (node is not null)
            output.Emit(node);
    }

    /// <summary>
    /// The C# name of a variable. <c>@this</c> of a character is the player of the role instance,
    /// like every other character value.
    /// </summary>
    private static string Variable(BoundVariable variable)
        => variable.Declaration is { } declaration ? Name(declaration, variable.Name.Text)
            : Validator.BuiltinVariables.TryGetValue(variable.Name.Text, out var builtin)
                ? (builtin != "this" ? "@" + builtin
                    : variable.PostType.HasFlag(ValueType.Character) ? "(this.Player!)" : "this")
            : CompilerNames.IsGenerated(variable.Name.Text) ? CompilerNames.CSharpUnique(variable.Name.Text)
            : $"@{variable.Name.Text[1..]}";

    /// <summary>The C# name of a declared variable (see <see cref="VariableNames"/>).</summary>
    private static string Name(IVariableDeclaration declaration, string name)
        => (declaration.CSharpName ?? name[1..]) is var csharp && csharp == "_" ? csharp : "@" + csharp;

    /// <summary>
    /// Writes the body of a func or step: a block with the C# names of its variables
    /// (<see cref="VariableNames"/>).
    /// </summary>
    public static void EmitBody(this Output output, BoundBlock? block, bool hasReturn)
    {
        if (block is null)
            return;
        VariableNames.Assign(block);
        output.EmitBlock(block, hasReturn);
    }

    /// <inheritdoc cref="EmitBody(Output, BoundBlock?, bool)"/>
    public static void EmitBody(this Output output, BoundBlock? block)
        => output.EmitBody(block, block is not null && !block.PostType.HasFlag(ValueType.Void));

    private static void SpawnVoting(Output output, BoundSpawnVoting node)
    {
        if (node.OutputEach)
        {
            if (node.With.TryGetValue("targets", out var tar))
            {
                output.Write($"foreach (var _target in ");
                output.EmitReceiver(tar);
                output.WriteLine($")");
            }
            else output.WriteLine($"foreach (var _target in Voting_{node.Name.Text}.GetTargets(game))");
            output.WriteBlockBegin();
        }
        output.Write($"game.AddVoting(new Voting_{node.Name.Text}(game");
        if (node.OutputEach)
            output.Write(", _target");
        if (node.With.TryGetValue("choices", out var exp))
        {
            output.Write(", choices: ");
            output.EmitReceiver(exp);
            // (an empty collection is written with the type of the options)
            if (BoundSpawnVoting.IsRoles(exp.PreType))
            {
                output.Push();
                output.WriteLine(".Select(_x => (Werewolf.Theme.VoteOption)new Werewolf.Theme.RoleOption(game, _x))");
                output.Pop();
            }
            else if (!exp.PreType.Flag.HasFlag(ValueType.Option) && exp is not BoundCollection { Values.Count: 0 })
            {
                output.Push();
                output.WriteLine(".Select(_x => (Werewolf.Theme.VoteOption)new Werewolf.Theme.CharacterOption(game, _x))");
                output.Pop();
            }
        }
        if (node.With.TryGetValue("eligable", out exp))
        {
            output.Write(", eligable: ");
            output.Emit(exp);
        }
        if (node.With.TryGetValue("viewer", out exp))
        {
            output.Write(", viewer: ");
            output.Emit(exp);
        }
        output.WriteLine("));");
        if (node.OutputEach)
        {
            output.WriteBlockEnd();
        }
    }

    private static void SpawnSequence(Output output, BoundSpawnSequence node)
    {
        output.Write($"game.AddSequence(new Sequence_{node.Name.Text}(game, ");
        EmitOptional(output, node.Value);
        output.WriteLine("));");
    }

    private static void NotifyCharacters(Output output, BoundNotifyCharacters node)
    {
        output.WriteLine($"game.SendEvent(new Werewolf.Theme.Events.PlayerNotification(\"{node.Name.Text}\",");
        output.Push();
        if (node.Value is not null)
            output.EmitReceiver(node.Value);
        output.WriteLine();
        output.WriteLine(".Select(x => game.TryGetId(x))");
        output.WriteLine(".Where(x => x.HasValue)");
        output.WriteLine(".Select(x => x!.Value)");
        output.WriteLine(".ToArray()");
        output.Pop();
        output.WriteLine("));");
    }

    private static void Notify(Output output, BoundNotify node)
    {
        output.Write("game.SendEvent(new Werewolf.Theme.Events.CoreNotification(");
        if (node.Sequence != null)
            output.Write($"\"{node.Sequence.Text}\"");
        else output.Write("null");
        output.Write(", ");
        if (node.Variable is not null)
            output.Emit(node.Variable);
        else if (node.Name.Text.StartsWith('"'))
            output.Write($"\"{node.Name.Text[1..^1]}\"");
        else output.Write($"\"{node.Name.Text}\"");
        output.WriteLine("));");
    }

    private static void IfLet(Output output, BoundIfLet node)
    {
        var hasReturn = !node.PostType.HasFlag(ValueType.Void);
        if (hasReturn)
        {
            output.Write("(new Func<");
            output.WriteType(node.PostType);
            output.Write(">(() =>");
            output.WriteBlockBegin();
        }
        output.Write("if ((");
        EmitOptional(output, node.Value);
        if (node.Name.Text == "$_")
            output.WriteLine($").TryPickT0(out _, out _))");
        else output.WriteLine($").TryPickT0(out var {Name(node, node.Name.Text)}, out _))");
        output.WriteBlockBegin();
        output.EmitBlock(node.Success, hasReturn, hasReturn && node.Fail is null ? node.PostType : null);
        output.WriteBlockEnd();
        if (hasReturn && node.Fail is null)
        {
            output.WriteLine("else");
            output.WriteBlockBegin();
            output.WriteLine("return new OneOf.Types.None();");
            output.WriteBlockEnd();
        }
        else if (node.Fail is not null)
        {
            output.WriteLine("else");
            output.WriteBlockBegin();
            output.EmitBlock(node.Fail, hasReturn);
            output.WriteBlockEnd();
        }
        if (hasReturn)
        {
            output.WriteBlockEnd();
            output.Write("))()");
        }
    }

    private static void If(Output output, BoundIf node)
    {
        var hasReturn = !node.PostType.HasFlag(ValueType.Void);
        if (hasReturn)
        {
            output.Write("(new Func<");
            output.WriteType(node.PostType);
            output.Write(">(() =>");
            output.WriteBlockBegin();
        }
        output.Write("if (");
        EmitOptional(output, node.Expression);
        output.WriteLine(")");
        output.WriteBlockBegin();
        output.EmitBlock(node.Success, hasReturn, hasReturn && node.Fail is null ? node.PostType : null);
        output.WriteBlockEnd();
        if (hasReturn && node.Fail is null)
        {
            output.WriteLine("else");
            output.WriteBlockBegin();
            output.WriteLine("return new OneOf.Types.None();");
            output.WriteBlockEnd();
        }
        else if (node.Fail is not null)
        {
            output.WriteLine("else");
            output.WriteBlockBegin();
            output.EmitBlock(node.Fail, hasReturn);
            output.WriteBlockEnd();
        }
        if (hasReturn)
        {
            output.WriteBlockEnd();
            output.Write("))()");
        }
    }

    /// <summary>
    /// An inlined template: a C# block, or with a value a lambda that is called at once (like
    /// <c>if</c>). The statements of the block map to the template (<c>#line</c>).
    /// </summary>
    private static void BlockExpression(Output output, BoundBlockExpression node)
    {
        if (node.PostType.HasFlag(ValueType.Void))
        {
            output.WriteBlockBegin();
            output.EmitBlock(node.Block, hasReturn: false);
            output.WriteBlockEnd();
            return;
        }
        output.Write("(new Func<");
        output.WriteType(node.PostType);
        output.Write(">(() =>");
        output.WriteBlockBegin();
        output.EmitBlock(node.Block, hasReturn: true);
        output.WriteBlockEnd();
        output.Write("))()");
    }

    private static void For(Output output, BoundFor node)
    {
        var hasReturn = !node.PostType.HasFlag(ValueType.Void);
        if (hasReturn)
        {
            output.Write("(");
            EmitOptional(output, node.Value);
            output.WriteLine(")");
            output.Push();
            output.WriteLine($".Select({Name(node, node.Name.Text)} =>");
        }
        else
        {
            output.Write($"foreach (var {Name(node, node.Name.Text)} in ");
            EmitOptional(output, node.Value);
            output.WriteLine(")");
        }
        output.WriteBlockBegin();
        output.EmitBlock(node.Loop, hasReturn);
        if (hasReturn)
        {
            output.Pop();
            output.Write("})");
            output.Pop();
        }
        else
        {
            output.WriteBlockEnd();
        }
    }

    private static void Let(Output output, BoundLet node)
    {
        if (!node.Redefinition)
            output.Write("var ");
        output.Write($"{Name(node.Redefinition && node.Target is { } target ? target : node, node.Name.Text)} = (");
        EmitOptional(output, node.Value);
        if (node.Value is { } value && value.PostType.HasFlag(ValueType.Collection)
            && !value.PostType.HasFlag(ValueType.Optional))
            output.Write(").AsList(");
        output.WriteLine(");");
    }

    private static void Pipe(Output output, BoundPipe node)
    {
        EmitOptional(output, node.Left);
        output.Push();
        var consumed = node.Left?.PostType ?? ValueType.Void;
        foreach (var call in node.Right)
        {
            output.WriteLine();
            call.Function?.Write(output, consumed, call.Args, call.PostType);
            consumed = call.PostType;
        }
        output.Pop();
        output.WriteLine();
    }

    private static void Comparison(Output output, BoundComparison node)
    {
        // perform the special case
        if (node.TypeValueComparison)
        {
            var (obj, type) = node.TypeValueSides;
            // a player is compared by the type of their current role
            var role = obj?.PostType is { } objType && objType.HasFlag(ValueType.Character) && !objType.HasFlag(ValueType.Option) ? ".Character" : "";
            // a type ref is a C# type pattern; a computed type (`role($c)`) a System.Type, checked
            // the same way: the value is of the type or of a type derived from it
            void EmitValue()
            {
                if (role.Length == 0)
                {
                    EmitOptional(output, obj);
                    return;
                }
                output.Write("(");
                EmitOptional(output, obj);
                output.Write($"){role}");
            }
            if (type is BoundTypedName)
            {
                EmitValue();
                output.Write(node.Op is CompOp.Unequal ? " is not " : " is ");
                EmitOptional(output, type);
            }
            else
            {
                output.Write(node.Op is CompOp.Unequal ? "!(" : "(");
                EmitOptional(output, type);
                output.Write(").IsInstanceOfType(");
                EmitValue();
                output.Write(")");
            }
            return;
        }

        // an option (a VoteOption) and a character: the option of the character
        if (node.Op is CompOp.Equal or CompOp.Unequal && OptionAndCharacter(node) is var (option, character))
        {
            if (node.Op is CompOp.Unequal)
                output.Write("!");
            output.Write("Werewolf.Theme.Tools.IsOptionOf(");
            EmitOptional(output, option);
            output.Write(", ");
            EmitOptional(output, character);
            output.Write(")");
            return;
        }

        output.Write("(");
        EmitOptional(output, node.Left);
        output.Write(" ");
        output.Write(node.Op switch
        {
            CompOp.Equal => "==",
            CompOp.Unequal => "!=",
            CompOp.GreaterOrEqual => ">=",
            CompOp.LowerOrEqual => "<=",
            CompOp.Greater => ">",
            CompOp.Lower => "<",
            _ => "",
        });
        output.Write(" ");
        EmitOptional(output, node.Right);
        output.Write(")");
    }

    /// <summary>
    /// The sides of a comparison of an option (C# <c>VoteOption</c>: its type has
    /// <see cref="ValueType.Option"/>) with a character (C# <c>Character</c>), which C# can't
    /// compare with <c>==</c>; <c>null</c> for other comparisons.
    /// </summary>
    private static (IBoundExpression Option, IBoundExpression Character)? OptionAndCharacter(BoundComparison node)
    {
        static bool IsOption(IBoundExpression? x)
            => x is not null && x.PreType.CollectionDepth == 0 && x.PreType.HasFlag(ValueType.Option);
        static bool IsCharacter(IBoundExpression? x)
            => x is not null && x.PreType.CollectionDepth == 0
                && x.PreType.HasFlag(ValueType.Character) && !x.PreType.HasFlag(ValueType.Option);
        if (IsOption(node.Left) && IsCharacter(node.Right))
            return (node.Left!, node.Right!);
        if (IsCharacter(node.Left) && IsOption(node.Right))
            return (node.Right!, node.Left!);
        return null;
    }

    /// <summary>
    /// <c>path:line</c> of a place in the w5logic sources, the path relative to
    /// <paramref name="root"/> (the folder of the sources); <c>?</c> without a place.
    /// </summary>
    public static string SourceLocation(Location? place, string root)
    {
        if (place is null)
            return "?";
        var path = place.File.Path.Replace('\\', '/');
        if (root.Length > 0 && path.StartsWith(root, StringComparison.Ordinal))
            path = path[root.Length..];
        return $"{path}:{place.Position.Line}";
    }

    /// <summary>
    /// <c>assert(condition, message, args...)</c> in an invariant:
    /// <c>_report.Assert(game, condition, "Invariant", "path:line", message, () => [args])</c>.
    /// The path is relative to the folder of the sources.
    /// </summary>
    private static void Assert(Output output, BoundCall node)
    {
        var (invariant, root) = output.Invariant
            ?? throw new InvalidOperationException("`assert` outside of an invariant");
        var location = SourceLocation(node.Location, root);
        output.Write("_report.Assert(game, ");
        output.Emit(node.Values[0]);
        output.Write($", {CSharp.String(invariant)}, {CSharp.String(location)}, ");
        output.Emit(node.Values[1]);
        if (node.Values.Count > 2)
        {
            output.WriteLine(", () =>");
            output.Push();
            output.WriteLine("[");
            output.Push();
            foreach (var arg in node.Values.Skip(2))
            {
                output.Write("new Werewolf.Theme.InvariantArgument(");
                output.Write(arg.Name is { } name ? CSharp.String(name.Text) : "null");
                output.Write(", ");
                output.Emit(arg);
                output.WriteLine("),");
            }
            output.Pop();
            output.Write("]");
            output.Pop();
        }
        output.Write(")");
    }

    private static void Binary(Output output, BoundBinary node)
    {
        output.Write("(");
        EmitOptional(output, node.Left);
        output.Write(node.Op switch
        {
            BinaryOp.Or => " || ",
            BinaryOp.And => " && ",
            BinaryOp.Add => " + ",
            BinaryOp.Sub => " - ",
            BinaryOp.Mul => " * ",
            BinaryOp.Div => " / ",
            BinaryOp.Mod => " % ",
            _ => throw new InvalidOperationException($"Unexpected operator {node.Op}"),
        });
        EmitOptional(output, node.Right);
        output.Write(")");
    }

    private static void In(Output output, BoundIn node)
    {
        output.Write("System.Linq.Enumerable.Contains");
        // the empty collection `[]` needs a type
        if (node.Right is BoundCollection { Values.Count: 0 } && node.Left is not null)
        {
            output.Write("<");
            output.WriteType(node.Left.PostType);
            output.Write(">");
        }
        output.Write("(");
        EmitOptional(output, node.Right);
        output.Write(", ");
        EmitOptional(output, node.Left);
        output.Write(")");
    }

    private static void Collection(Output output, BoundCollection node)
    {
        if (node.Values.Count == 0)
        {
            output.WriteLine("[]");
            return;
        }
        output.Write("new ");
        output.WriteType(node.PostType.RemoveOptional(), true);
        output.WriteLine("()");
        output.WriteBlockBegin();
        foreach (var exp in node.Values)
        {
            output.Emit(exp);
            if (exp.PostType.CollectionDepth > 0)
            {
                output.WriteLine();
                output.Push();
                output.WriteLine(".AsList(),");
                output.Pop();
            }
            else
            {
                output.WriteLine(",");
            }
        }
        output.Pop();
        output.Write("}");
    }

    private static void Name(Output output, BoundName node)
    {
        if (node.CalculatedType is not null)
            output.Emit(node.CalculatedType);
    }

    private static void TypedName(Output output, BoundTypedName node)
    {
        // a faction has no subtypes: its reference is its only instance
        if (node.Type == NameType.Faction)
            output.Write($"Faction_{node.Name.Text}.Instance");
        else if ((node.PostType.Flag & ValueType.GLOBAL_TYPES) != ValueType.None)
            output.Write($"new {node.Type}_{node.Name.Text}()");
        else if (node.PostType.HasFlag(ValueType.ExplicitTypeInfo))
            output.Write($"{node.Type}_{node.Name.Text}");
        else output.Write($"typeof({node.Type}_{node.Name.Text})");
    }

    /// <summary>Writes the C# type of a value (with <paramref name="concrete"/> a list instead of an enumerable).</summary>
    public static void WriteType(this Output output, Type type, bool concrete = false)
    {
        if (type.HasFlag(ValueType.Optional))
            output.Write("OneOf.OneOf<");

        if (type.CollectionDepth > 0)
            output.Write(concrete ? "List<" : "IEnumerable<");
        for (var i = 1; i < type.CollectionDepth; i++)
            output.Write("List<");

        if (type.HasFlag(ValueType.Void))
            output.Write("void");
        else if (type.HasFlag(ValueType.Character | ValueType.OptionType))
            output.Write("Werewolf.Theme.VoteOption");
        else
        {
            var matches = new List<(ValueType, string)>
            {
                (ValueType.Bool, "bool"),
                (ValueType.Int, "long"),
                (ValueType.String, "string"),
                (ValueType.Mode, "Werewolf.Theme.GameRoom"),
                (ValueType.Phase, "Werewolf.Theme.Phase"),
                (ValueType.Scene, "Werewolf.Theme.Scene"),
                (ValueType.Label, "Werewolf.Theme.Labels.ILabel"),
                (ValueType.Character, "Werewolf.Theme.Player"),
                (ValueType.Voting, "Werewolf.Theme.Voting"),
                (ValueType.Option, "Werewolf.Theme.VoteOption"),
                (ValueType.Win, ""),
                (ValueType.Sequence, "Werewolf.Theme.Sequence"),
                (ValueType.Event, "Werewolf.Theme.Event"),
                (ValueType.ChatId, "Werewolf.Theme.Chats.ChatId"),
                (ValueType.Faction, "Werewolf.Theme.Faction"),
                (ValueType.GLOBAL_TYPE_INFO, "System.Type"),
            }
                .Where(x => (type.Flag & x.Item1) != ValueType.None)
                .ToList();
            output.Write(matches.Count switch
            {
                0 => "void",
                1 => matches[0].Item2,
                _ => $"OneOf<{string.Join(", ", matches.Select(x => x.Item2))}>",
            });
        }

        for (var i = 0; i < type.CollectionDepth; i++)
            output.Write(">");

        if (type.HasFlag(ValueType.Optional))
            output.Write(", OneOf.Types.None>");
    }
}
