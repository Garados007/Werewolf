using W5Logic.Syntax;

namespace W5Logic.Binding;

// The bound tree: the statements and expressions of the code blocks with their names resolved
// and their types. The types are computed in two passes (see Validator.HandleCodeBlock): the
// pre type bottom up (what a node returns, GetPreType) and then the post type top down (what its
// parent expects, SetPostType). The emitter writes C# from both.

/// <summary>A node with children (for searches in the tree).</summary>
internal interface IBoundParent
{
    IEnumerable<ISourceNode> GetChildren();
}

internal static class BoundParentExtensions
{
    /// <summary>
    /// Uses a depth search to find all nodes that match the specified condition. Does also include
    /// the start node if it also matches the condition.
    /// </summary>
    /// <param name="checker">the filter function</param>
    /// <returns>the sequence of all elements that matches the condition</returns>
    public static IEnumerable<ISourceNode> GetAll(this IBoundParent node, Func<ISourceNode, bool> checker)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        if (node is ISourceNode source && checker(source))
            yield return source;
        foreach (var child in node.GetChildren())
        {
            if (child is IBoundParent parent)
                foreach (var sub in parent.GetAll(checker))
                    yield return sub;
        }
    }
}

/// <summary>A node of the bound tree with its syntax.</summary>
internal abstract class BoundNode : ISourceNode
{
    /// <summary>The syntax of the node; <c>null</c> for nodes that the compiler creates.</summary>
    public SyntaxElement? Syntax { get; init; }

    public Location? Location { get; set; }
}

internal interface IBoundStatement : ISourceNode, IBoundParent
{
    /// <summary>
    /// The type that is parsed and computed bottom up
    /// </summary>
    Type PreType { get; set; }

    /// <summary>
    /// The type that is expected from its parent and provided top down
    /// </summary>
    Type PostType { get; set; }

    Type GetPreType(Context context);

    void SetPostType(Context context, Type type);
}

internal abstract class BoundStatement : BoundNode, IBoundStatement
{
    /// <summary>
    /// The type that is parsed and computed bottom up
    /// </summary>
    public Type PreType { get; set; }

    /// <summary>
    /// The type that is expected from its parent and provided top down
    /// </summary>
    public Type PostType { get; set; }

    public Type GetPreType(Context context)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        return PreType = CalcPreType(context);
    }

    public void SetPostType(Context context, Type type)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        PostType = type;
        TypeHelper.Check(context.Diagnostics, this, PreType, type);
        CalcPostType(context, type);
    }

    protected abstract Type CalcPreType(Context context);

    protected abstract void CalcPostType(Context context, Type type);

    public abstract IEnumerable<ISourceNode> GetChildren();
}

internal interface IBoundExpression : IBoundStatement
{ }

internal abstract class BoundExpression : BoundStatement, IBoundExpression
{ }

/// <summary><c>{ statements }</c>: the value is the value of the last statement.</summary>
internal sealed class BoundBlock : BoundNode, IBoundStatement
{
    private Type preType;
    private Type postType;

    public List<IBoundStatement> Statements { get; } = [];

    /// <summary>
    /// The blocks of a merged func or step (see <see cref="Combine"/>), the one of the bases first;
    /// empty for a block of the source.
    /// </summary>
    public List<BoundBlock> Parts { get; } = [];

    /// <summary>The type of the block; of a merged block the one of its last part.</summary>
    public Type PreType
    {
        get => Parts.Count > 0 ? Parts[^1].PreType : preType;
        set => preType = value;
    }

    /// <inheritdoc cref="PreType"/>
    public Type PostType
    {
        get => Parts.Count > 0 ? Parts[^1].PostType : postType;
        set => postType = value;
    }

    /// <summary>
    /// The merged block of a func or step and the ones of the same name of its bases:
    /// <paramref name="blocks"/> in the order of <see cref="Inheritance.Order"/>. Its parts run
    /// one after the other in this order and the last one gives the value. A part that is
    /// reached on two ways (a diamond of bases) runs once, at its first place. The parts keep
    /// their own types.
    /// </summary>
    public static BoundBlock Combine(IEnumerable<BoundBlock> blocks)
    {
        var result = new BoundBlock();
        foreach (var block in blocks)
        {
            foreach (var part in block.Parts.Count > 0 ? block.Parts : [block])
            {
                if (result.Parts.Contains(part))
                    continue;
                result.Location ??= part.Location;
                result.Parts.Add(part);
                result.Statements.AddRange(part.Statements);
            }
        }
        return result;
    }

    public IEnumerable<ISourceNode> GetChildren()
    {
        return Statements;
    }

    public Type GetPreType(Context context)
    {
        context = new(context);
        Type type = ValueType.Void;
        var mut = ValueType.None;
        foreach (var stmt in Statements)
        {
            type = stmt.GetPreType(context);
            mut |= type.Flag & ValueType.Mutable;
        }
        context.Check();
        return PreType = type | mut;
    }

    public void SetPostType(Context context, Type type)
    {
        context = new(context);
        for (int i = 0; i < Statements.Count - 1; i++)
            Statements[i].SetPostType(context, ValueType.Void | ValueType.Mutable);
        if (Statements.Count > 0)
            Statements[^1].SetPostType(context, type);
        PostType = type;
    }
}

/// <summary><c>spawn voting Name with name(value) ...;</c></summary>
internal sealed class BoundSpawnVoting : BoundStatement
{
    public Identifier Name { get; init; } = new("");

    public Dictionary<string, IBoundExpression> With { get; } = [];

    /// <summary>One voting for each target (<c>target each</c> or <c>target multi_each</c>).</summary>
    public bool OutputEach { get; private set; }

    /// <summary>The choices are role values (<c>character X</c>), not options or players.</summary>
    public static bool IsRoles(Type type)
        => type.HasFlag(ValueType.CharacterType) && !type.HasFlag(ValueType.Character) && !type.HasFlag(ValueType.Option);

    protected override void CalcPostType(Context context, Type type)
    {
        OutputEach = context.Program.Votings.TryGetValue(Name.Text, out var voting)
            && voting.Merged().Target is VotingTarget.Each or VotingTarget.MultiEach;
        foreach (var (name, exp) in With)
        {
            switch (name)
            {
                case "choices":
                    // options and players, or roles (e.g. spare cards)
                    exp.SetPostType(context, IsRoles(exp.PreType)
                        ? ValueType.CharacterType | ValueType.Collection
                        : ValueType.Option | ValueType.Collection);
                    break;
                case "eligable":
                case "viewer":
                    exp.SetPostType(context, ValueType.Character | ValueType.Collection);
                    break;
                case "targets" when OutputEach:
                    exp.SetPostType(context, ValueType.Character | ValueType.Collection);
                    break;
                default:
                    if (OutputEach)
                        context.Diagnostics.Error(DiagnosticCodes.Call, exp, $"Unknown with clause `{name}`. Only supported: `targets`, `choices`, `eligable` and `viewer`.");
                    else context.Diagnostics.Error(DiagnosticCodes.Call, exp, $"Unknown with clause `{name}`. Only supported: `choices`, `eligable` and `viewer`.");
                    break;
            }
        }
    }

    protected override Type CalcPreType(Context context)
    {
        if (!context.Program.Votings.ContainsKey(Name.Text))
            context.Diagnostics.Error(DiagnosticCodes.UnknownReference, Name, $"Voting {Name.Text} not found");
        foreach (var (_, exp) in With)
            _ = exp.GetPreType(context);
        return ValueType.Void | ValueType.Mutable;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        yield return Name;
        foreach (var (_, exp) in With)
            yield return exp;
    }
}

/// <summary><c>spawn sequence Name(value);</c></summary>
internal sealed class BoundSpawnSequence : BoundStatement
{
    public Identifier Name { get; init; } = new("");

    public IBoundExpression? Value { get; init; }

    protected override void CalcPostType(Context context, Type type)
    {
        Value?.SetPostType(context, ValueType.Character);
    }

    protected override Type CalcPreType(Context context)
    {
        if (!context.Program.Sequences.ContainsKey(Name.Text))
            context.Diagnostics.Error(DiagnosticCodes.UnknownReference, Name, $"Sequence {Name.Text} not found");
        _ = Value?.GetPreType(context);
        return ValueType.Void | ValueType.Mutable;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        yield return Name;
        if (Value is not null)
            yield return Value;
    }
}

/// <summary><c>spawn event *;</c></summary>
internal sealed class BoundSpawnEvent : BoundStatement
{
    protected override void CalcPostType(Context context, Type type)
    {
    }

    protected override Type CalcPreType(Context context)
    {
        return ValueType.Void | ValueType.Mutable;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        return [];
    }
}

/// <summary><c>notify character Name(players);</c></summary>
internal sealed class BoundNotifyCharacters : BoundStatement
{
    public Identifier Name { get; init; } = new("");

    public IBoundExpression? Value { get; init; }

    protected override void CalcPostType(Context context, Type type)
    {
        Value?.SetPostType(context, ValueType.Character | ValueType.Collection);
    }

    protected override Type CalcPreType(Context context)
    {
        _ = Value?.GetPreType(context);
        return ValueType.Void | ValueType.Mutable;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        yield return Name;
        if (Value is not null)
            yield return Value;
    }
}

/// <summary><c>notify [sequence S] Id;</c> with a name, a string or a variable as the id.</summary>
internal sealed class BoundNotify : BoundStatement
{
    public Identifier? Sequence { get; init; }

    /// <summary>The id as written: a name, a string with its quotes or a variable.</summary>
    public Identifier Name { get; init; } = new("");

    /// <summary>The variable if the id is one.</summary>
    public BoundVariable? Variable { get; init; }

    protected override void CalcPostType(Context context, Type type)
    {
        Variable?.SetPostType(context, ValueType.String);
    }

    protected override Type CalcPreType(Context context)
    {
        if (Sequence is not null && !context.Program.Sequences.ContainsKey(Sequence.Text))
            context.Diagnostics.Error(DiagnosticCodes.UnknownReference, Sequence, $"Sequence {Sequence.Text} not found");
        _ = Variable?.GetPreType(context);
        return ValueType.Void | ValueType.Mutable;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        if (Sequence is not null)
            yield return Sequence;
        yield return Variable is not null ? Variable : Name;
    }
}

/// <summary>
/// <c>#if (condition) statements #else statements #end</c> around statements, bound with both
/// branches to check the condition (<see cref="ModeFacts.Check"/>) and the branches no real mode
/// takes (<see cref="ModeBranches"/>). The code that is checked and
/// written never has one: it is bound for one real mode, where the chosen branch replaces the
/// <c>#if</c> (see <see cref="Binder.BindFile"/>).
/// </summary>
internal sealed class BoundConditional : BoundStatement
{
    public IBoundExpression? Expression { get; init; }

    public List<IBoundStatement> Success { get; } = [];

    public List<IBoundStatement> Fail { get; } = [];

    protected override void CalcPostType(Context context, Type type)
    {
        var mut = type.Flag & ValueType.Mutable;
        Expression?.SetPostType(context, ValueType.Bool);
        foreach (var stmt in Success)
            stmt.SetPostType(context, ValueType.Void | mut);
        foreach (var stmt in Fail)
            stmt.SetPostType(context, ValueType.Void | mut);
    }

    protected override Type CalcPreType(Context context)
    {
        ValueType mut = ValueType.None;
        if (Expression is not null)
            mut |= Expression.GetPreType(context).Flag & ValueType.Mutable;
        foreach (var stmt in Success)
            mut |= stmt.GetPreType(context).Flag & ValueType.Mutable;
        foreach (var stmt in Fail)
            mut |= stmt.GetPreType(context).Flag & ValueType.Mutable;
        return ValueType.Void | mut;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        if (Expression is not null)
            yield return Expression;
        foreach (var stmt in Success)
            yield return stmt;
        foreach (var stmt in Fail)
            yield return stmt;
    }
}

/// <summary><c>if let $name = value { } else { }</c></summary>
internal sealed class BoundIfLet : BoundExpression, IVariableDeclaration
{
    public Identifier Name { get; init; } = new("");

    public string? CSharpName { get; set; }

    public IBoundExpression? Value { get; init; }

    public BoundBlock? Success { get; init; }

    public BoundBlock? Fail { get; init; }

    protected override void CalcPostType(Context context, Type type)
    {
        var value = Value?.PreType ?? ValueType.Void;
        Value?.SetPostType(context, value | ValueType.Optional);
        var successContext = new Context(context);
        if (Name.Text != "$_")
            successContext.Add(this);
        Success?.SetPostType(successContext, type);
        Fail?.SetPostType(context, type);
        if (Fail is null)
            BoundIf.CheckWithoutElse(context, this, type);
    }

    protected override Type CalcPreType(Context context)
    {
        var value = Value?.GetPreType(context) ?? ValueType.Void;
        if (!value.HasFlag(ValueType.Optional))
            context.Diagnostics.Error(DiagnosticCodes.Type, this, $"The checked value is not an optional type and cannot therefore assigned to this one. Returned type: {value}");
        var successContext = new Context(context);
        if (Name.Text != "$_")
            successContext.Add(this);
        var success = Success?.GetPreType(successContext) ?? ValueType.Void;
        successContext.Check();
        if (Fail is null)
            return BoundIf.WithoutElse(success);
        return success | Fail.GetPreType(context);
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        yield return Name;
        if (Value is not null)
            yield return Value;
        if (Success is not null)
            yield return Success;
        if (Fail is not null)
            yield return Fail;
    }
}

/// <summary><c>if condition { } else { }</c>; <c>else if</c> is an else block with the inner if.</summary>
internal sealed class BoundIf : BoundExpression
{
    public IBoundExpression? Expression { get; init; }

    public BoundBlock? Success { get; init; }

    public BoundBlock? Fail { get; init; }

    protected override void CalcPostType(Context context, Type type)
    {
        Expression?.SetPostType(context, ValueType.Bool);
        Success?.SetPostType(context, type);
        Fail?.SetPostType(context, type);
        if (Fail is null)
            CheckWithoutElse(context, this, type);
        if (type.HasFlag(ValueType.OptionType))
        {
            PreType = new Type(PreType.Flag & ~ValueType.Character, PreType.CollectionDepth);
        }
    }

    protected override Type CalcPreType(Context context)
    {
        _ = Expression?.GetPreType(context);
        var success = Success?.GetPreType(context) ?? ValueType.Void;
        if (Fail is null)
            return WithoutElse(success);
        return success | Fail.GetPreType(context);
    }

    /// <summary>
    /// The type of an <c>if</c> or <c>if let</c> without <c>else</c>: a branch without a value
    /// keeps it a statement; a branch with a value makes it that value, optional (empty when the
    /// condition fails). An optional value stays one optional.
    /// </summary>
    internal static Type WithoutElse(Type success)
        => success.HasFlag(ValueType.Void) ? success : success.MakeOptional();

    /// <summary>
    /// An <c>if</c> or <c>if let</c> without <c>else</c> gives a value only as an optional.
    /// </summary>
    internal static void CheckWithoutElse(Context context, ISourceNode node, Type expected)
    {
        if (!expected.HasFlag(ValueType.Void) && !expected.HasFlag(ValueType.Optional))
            context.Diagnostics.Error(DiagnosticCodes.Type, node,
                "An else branch is expected that returns a value: without `else` the value is optional");
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        if (Expression is not null)
            yield return Expression;
        if (Success is not null)
            yield return Success;
        if (Fail is not null)
            yield return Fail;
    }
}

/// <summary><c>for let $name = collection { }</c>: the value is the collection of the block values.</summary>
internal sealed class BoundFor : BoundExpression, IVariableDeclaration
{
    public Identifier Name { get; init; } = new("");

    public string? CSharpName { get; set; }

    public IBoundExpression? Value { get; init; }

    public BoundBlock? Loop { get; init; }

    /// <summary>
    /// The loop of a pipe into a template, <c>value | #t(...)</c> (see <see cref="TemplateExpander"/>):
    /// <c>#t</c>, for the messages; <c>null</c> for a <c>for let</c>.
    /// </summary>
    public string? Template { get; init; }

    protected override void CalcPostType(Context context, Type type)
    {
        var value = Value?.PreType ?? ValueType.Void;
        Value?.SetPostType(context, value.EnforceCollection());
        var loopContext = new Context(context);
        if (Name.Text != "$_")
            loopContext.Add(this);
        Loop?.SetPostType(loopContext, type.RemoveCollection());
    }

    protected override Type CalcPreType(Context context)
    {
        var value = Value?.GetPreType(context) ?? ValueType.Void;
        // (Void alone is the type of a value with an error that is already reported)
        if (Template is not null && Value is not null && value.Flag != ValueType.Void && !value.HasFlag(ValueType.Collection))
            context.Diagnostics.Error(DiagnosticCodes.Type, Value,
                $"The value before `| {Template}(...)` must be a collection: the pipe calls `{Template}` for each element. Call `{Template}(value, ...)` for a single value.");
        var loopContext = new Context(context);
        if (Name.Text != "$_")
            loopContext.Add(this);
        var loop = Loop?.GetPreType(loopContext) ?? ValueType.Void;
        loopContext.Check();
        return loop.AddCollection();
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        yield return Name;
        if (Value is not null)
            yield return Value;
        if (Loop is not null)
            yield return Loop;
    }
}

/// <summary>
/// <c>let $name = value;</c>. A second <c>let</c> of the same name and type in an inner scope
/// assigns the variable of the outer one (<see cref="Redefinition"/>, see <see cref="Context.Add(BoundLet)"/>).
/// </summary>
internal sealed class BoundLet : BoundStatement, IVariableDeclaration
{
    public Identifier Name { get; init; } = new("");

    public string? CSharpName { get; set; }

    /// <summary>The <c>let</c> whose variable this one assigns (<see cref="Redefinition"/>).</summary>
    public BoundLet? Target { get; set; }

    public IBoundExpression? Value { get; init; }

    /// <summary>This <c>let</c> assigns a variable of an outer <c>let</c>.</summary>
    public bool Redefinition { get; set; }

    /// <summary>
    /// The variable of an argument of an inlined template (see <see cref="TemplateExpander"/>):
    /// its value is the argument, which is not expected to change anything.
    /// </summary>
    public bool IsTemporary { get; init; }

    protected override void CalcPostType(Context context, Type type)
    {
        context.Add(this);
        // (only Void itself is the type of a value with an error that is already reported)
        if (Value is not null && Value.PreType.HasFlag(ValueType.Void)
            && (Value.PreType.Flag != ValueType.Void || Value is BoundIf or BoundIfLet))
            context.Diagnostics.Error(DiagnosticCodes.Type, Value, "The value of a `let` returns nothing.");
        Value?.SetPostType(context, IsTemporary ? new Type(Value.PreType.Flag & ~ValueType.Mutable, Value.PreType.CollectionDepth) : Value.PreType);
    }

    protected override Type CalcPreType(Context context)
    {
        // the types of a func of a base are computed for each element that inherits it
        Redefinition = false;
        Target = null;
        if (Name.Text.StartsWith("$_"))
        {
            context.Diagnostics.Error(DiagnosticCodes.Variable, Name, $"Cannot use reserved variable `{CompilerNames.Display(Name.Text)}`");
            return ValueType.Void;
        }
        PreType = ValueType.Void | ValueType.Mutable;
        context.Add(this);
        return ValueType.Void | ValueType.Mutable;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        yield return Name;
        if (Value is not null)
            yield return Value;
    }
}

/// <summary><c>left | call() | call() ...</c></summary>
internal sealed class BoundPipe : BoundExpression
{
    public IBoundExpression? Left { get; init; }

    public List<BoundPipeCall> Right { get; } = [];

    protected override void CalcPostType(Context context, Type type)
    {
        for (int i = Right.Count - 1; i >= 0; i--)
        {
            var consumed = i > 0 ? Right[i - 1].PreType : Left?.PreType ?? ValueType.Void;
            var next = Right[i].SetPostType(context, consumed, type);
            // undo introduced option conversion. We only want this at the last step of the pipeline
            type = type.HasFlag(ValueType.OptionType)
                && !Right[i].PreType.HasFlag(ValueType.OptionType)
                && Right[i].PreType.HasFlag(ValueType.Character)
                ? new Type(next.Flag & (~ValueType.OptionType), next.CollectionDepth)
                : next;
        }
        Left?.SetPostType(context, type);
    }

    protected override Type CalcPreType(Context context)
    {
        var consumed = Left?.GetPreType(context) ?? ValueType.Void;
        foreach (var pipe in Right)
            consumed = pipe.GetPreType(context, consumed);
        return consumed;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        if (Left is not null)
            yield return Left;
        foreach (var stmt in Right)
            yield return stmt;
    }
}

/// <summary>A call of a pipe: <c>| name(args)</c>.</summary>
internal sealed class BoundPipeCall : BoundNode, IBoundParent
{
    public Identifier Name { get; init; } = new("");

    public List<IBoundExpression> Args { get; } = [];

    public Type PreType { get; set; }
    public Type PostType { get; set; }

    public Functions.IPipedFunction? Function
        => Functions.Registry.PipedFunctions.TryGetValue(Name.Text, out var func) ? func : null;

    public Type GetPreType(Context context, Type consumedType)
    {
        if (Function is not { } func)
        {
            context.Diagnostics.Error(DiagnosticCodes.UnknownReference, Name, $"Function `{Name.Text}` not defined");
            return ValueType.Void;
        }
        if (func is not Functions.ICustomArgumentHandler)
            foreach (var value in Args)
                _ = value.GetPreType(context);
        return PreType = func.GetPreType(Name, context, consumedType, Args);
    }

    public Type SetPostType(Context context, Type consumedType, Type setType)
    {
        TypeHelper.Check(context.Diagnostics, this, PreType, setType);
        PostType = setType;
        return Function is not { } func
            ? (Type)ValueType.Void
            : func.SetPostType(Name, context, consumedType, Args, setType);
    }

    public IEnumerable<ISourceNode> GetChildren()
    {
        yield return Name;
        if (Function is Functions.ICustomChildrenIterator<IBoundExpression> iter)
        {
            foreach (var arg in iter.GetChildren(Args))
                yield return arg;
        }
        else
        {
            foreach (var arg in Args)
                yield return arg;
        }
    }
}

internal enum CompOp
{
    Equal,
    Unequal,
    GreaterOrEqual,
    LowerOrEqual,
    Greater,
    Lower,
}

/// <summary><c>left op right</c> with a comparison operator.</summary>
internal sealed class BoundComparison : BoundExpression
{
    public IBoundExpression? Left { get; init; }

    public CompOp Op { get; init; }

    public IBoundExpression? Right { get; init; }

    /// <summary>A value is compared with a type: <c>value is Type</c>.</summary>
    public bool TypeValueComparison { get; private set; }

    /// <summary>
    /// The value side of a comparison with a type (see <see cref="TypeValueComparison"/>), and
    /// the type side.
    /// </summary>
    public (IBoundExpression? Value, IBoundExpression? Type) TypeValueSides
        => ((Left?.PostType.Flag ?? ValueType.None) & ValueType.GLOBAL_TYPES) != ValueType.None
            ? (Left, Right) : (Right, Left);

    private string OpText => Op switch
    {
        CompOp.Equal => "==",
        CompOp.Unequal => "!=",
        CompOp.GreaterOrEqual => ">=",
        CompOp.LowerOrEqual => "<=",
        CompOp.Greater => ">",
        _ => "<",
    };

    private const ValueType Kinds = ValueType.GENERAL | ValueType.GLOBAL_TYPES | ValueType.GLOBAL_TYPE_INFO | ValueType.VALUE_TYPES;

    /// <summary>
    /// Values compare with values and with types (<c>$c == character Wolf</c>), types with types.
    /// An optional value must be taken with <c>if let</c> first. Types only compare with
    /// <c>==</c> and <c>!=</c> (and <c>in</c>), and an option is never a character or another
    /// element: it compares with an option type only. A chat id only compares with another chat
    /// id, a faction with another faction, both with <c>==</c> and <c>!=</c>.
    /// </summary>
    protected override void CalcPostType(Context context, Type type)
    {
        var left = Left?.PreType ?? ValueType.Void;
        var right = Right?.PreType ?? ValueType.Void;
        CheckOnlySame(context, left, right, ValueType.ChatId, "Chat ids", "chat id");
        CheckOnlySame(context, left, right, ValueType.Faction, "Factions", "faction");
        if (((left.Flag | right.Flag) & ValueType.GLOBAL_TYPE_INFO) != ValueType.None
            && Op is not (CompOp.Equal or CompOp.Unequal))
            context.Diagnostics.Error(DiagnosticCodes.Type, this,
                $"Types have no order: `{OpText}` doesn't work with a type. Compare types with `==`, `!=` or `in`.");
        // special case: we compare a value with a type, no collection allowed
        if (((left.Flag & ValueType.GLOBAL_TYPES) != ValueType.None) != ((right.Flag & ValueType.GLOBAL_TYPES) != ValueType.None)
            && ((left.Flag & ValueType.GLOBAL_TYPE_INFO) != ValueType.None) != ((right.Flag & ValueType.GLOBAL_TYPE_INFO) != ValueType.None)
            && !left.HasFlag(ValueType.Collection)
            && !right.HasFlag(ValueType.Collection)
        )
        {
            TypeValueComparison = true;
            var (value, typeInfo) = (left.Flag & ValueType.GLOBAL_TYPES) != ValueType.None ? (left, right) : (right, left);
            if (value.HasFlag(ValueType.Option) && (typeInfo.Flag & ValueType.GLOBAL_TYPE_INFO & ~ValueType.OptionType) != ValueType.None)
                context.Diagnostics.Error(DiagnosticCodes.Type, this,
                    "An option is never a character or another element, so this is always false. Compare the option with a character (`$o == $c`) or an option type (`$o == option Name`).");
            Left?.SetPostType(context, left.RemoveOptional() | ValueType.ExplicitTypeInfo);
            Right?.SetPostType(context, right.RemoveOptional() | ValueType.ExplicitTypeInfo);
            return;
        }
        TypeValueComparison = false;
        // C# can't compare an optional (OneOf) with a value: it must be taken with `if let`.
        // Mutable belongs to one side (an inlined template that changes the game), not to the
        // value that both sides share.
        var common = (left | right).RemoveOptional();
        common = new Type(common.Flag & ~ValueType.Mutable, common.CollectionDepth);
        Left?.SetPostType(context, common);
        Right?.SetPostType(context, common);
    }

    /// <summary>
    /// A value of the kind <paramref name="kind"/> (a chat id, a faction) has no order and only
    /// compares with a value of the same kind.
    /// </summary>
    private void CheckOnlySame(Context context, Type left, Type right, ValueType kind, string plural, string noun)
    {
        if (((left.Flag | right.Flag) & kind) == ValueType.None)
            return;
        if (Op is not (CompOp.Equal or CompOp.Unequal))
            context.Diagnostics.Error(DiagnosticCodes.Type, this,
                $"{plural} have no order: `{OpText}` doesn't work with a {noun}. Compare them with `==` or `!=`.");
        else if ((left.Flag & Kinds) != kind || (right.Flag & Kinds) != kind)
            context.Diagnostics.Error(DiagnosticCodes.Type, this,
                $"A {noun} only compares with another {noun}. (left: {left}, right: {right})");
    }

    protected override Type CalcPreType(Context context)
    {
        _ = Left?.GetPreType(context);
        _ = Right?.GetPreType(context);
        return ValueType.Bool;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        if (Left is not null)
            yield return Left;
        if (Right is not null)
            yield return Right;
    }
}

/// <summary>
/// <c>value in collection</c>: true if the collection contains the value (compared like
/// <c>==</c>). Values are looked for among values and types among types.
/// </summary>
internal sealed class BoundIn : BoundExpression
{
    public IBoundExpression? Left { get; init; }

    public IBoundExpression? Right { get; init; }

    private const ValueType Kinds = ValueType.GENERAL | ValueType.GLOBAL_TYPES | ValueType.GLOBAL_TYPE_INFO | ValueType.VALUE_TYPES;

    protected override void CalcPostType(Context context, Type type)
    {
        var left = (Left?.PreType ?? ValueType.Void).RemoveOptional();
        var right = Right?.PreType ?? ValueType.Void;
        Left?.SetPostType(context, left);
        // an empty collection `{}` gets the type of the value
        Right?.SetPostType(context, right.Flag == ValueType.Collection ? left.AddCollection() : right.RemoveOptional());
    }

    protected override Type CalcPreType(Context context)
    {
        var left = Left?.GetPreType(context) ?? ValueType.Void;
        var right = Right?.GetPreType(context) ?? ValueType.Void;
        // collections would be compared by reference
        if (left.CollectionDepth > 0)
        {
            context.Diagnostics.Error(DiagnosticCodes.Type, this, $"The left side of `in` can't be a collection. (returned: {left})");
            return ValueType.Bool;
        }
        if (right.CollectionDepth == 0)
        {
            context.Diagnostics.Error(DiagnosticCodes.Type, this, $"The right side of `in` must be a collection. (returned: {right})");
            return ValueType.Bool;
        }
        if (right.Flag == ValueType.Collection)
            return ValueType.Bool;
        var element = right.RemoveCollection();
        if (left.CollectionDepth != element.CollectionDepth
            || ((left.Flag & Kinds) != ValueType.None && (left.Flag & element.Flag & Kinds) == ValueType.None))
            context.Diagnostics.Error(DiagnosticCodes.Type, this, $"A value of type {left} can't be in a collection of {element}.");
        return ValueType.Bool;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        if (Left is not null)
            yield return Left;
        if (Right is not null)
            yield return Right;
    }
}

internal enum BinaryOp
{
    Or,
    And,
    Add,
    Sub,
    Mul,
    Div,
    Mod,
}

/// <summary>
/// <c>left op right</c> with a logical (<c>||</c>, <c>&amp;&amp;</c>: bool) or an arithmetic
/// operator (<c>+ - * / %</c>: int; <c>%</c> is the remainder of the division with the sign of
/// the left side, as in C#). As in C#: <c>x / 0</c> and <c>x % 0</c> fail at runtime
/// (DivideByZeroException), the other operators wrap around on an overflow of the 64 bits.
/// </summary>
internal sealed class BoundBinary : BoundExpression
{
    public IBoundExpression? Left { get; init; }

    public BinaryOp Op { get; init; }

    public IBoundExpression? Right { get; init; }

    private ValueType OperandType => Op is BinaryOp.Or or BinaryOp.And ? ValueType.Bool : ValueType.Int;

    protected override void CalcPostType(Context context, Type type)
    {
        Left?.SetPostType(context, OperandType);
        Right?.SetPostType(context, OperandType);
    }

    protected override Type CalcPreType(Context context)
    {
        _ = Left?.GetPreType(context);
        _ = Right?.GetPreType(context);
        return OperandType;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        if (Left is not null)
            yield return Left;
        if (Right is not null)
            yield return Right;
    }
}

/// <summary><c>!value</c></summary>
internal sealed class BoundNot : BoundExpression
{
    public IBoundExpression? Value { get; init; }

    protected override void CalcPostType(Context context, Type type)
    {
        Value?.SetPostType(context, ValueType.Bool);
    }

    protected override Type CalcPreType(Context context)
    {
        _ = Value?.GetPreType(context);
        return ValueType.Bool;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        if (Value is not null)
            yield return Value;
    }
}

/// <summary>
/// <c>-value</c> (an integer literal after <c>-</c> is a negative <see cref="BoundInteger"/>).
/// The negation of the smallest integer (-9223372036854775808) is that integer again (overflow).
/// </summary>
internal sealed class BoundNegate : BoundExpression
{
    public IBoundExpression? Value { get; init; }

    protected override void CalcPostType(Context context, Type type)
    {
        Value?.SetPostType(context, ValueType.Int);
    }

    protected override Type CalcPreType(Context context)
    {
        _ = Value?.GetPreType(context);
        return ValueType.Int;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        if (Value is not null)
            yield return Value;
    }
}

/// <summary><c>{ a, b, ... }</c></summary>
internal sealed class BoundCollection : BoundExpression
{
    public List<IBoundExpression> Values { get; } = [];

    protected override void CalcPostType(Context context, Type type)
    {
        // C# needs the type of the items of `[]`
        if (Values.Count == 0 && (type.Flag & (ValueType.GENERAL | ValueType.GLOBAL_TYPES | ValueType.GLOBAL_TYPE_INFO | ValueType.VALUE_TYPES)) == ValueType.None)
            context.Diagnostics.Error(DiagnosticCodes.Type, this, "The type of an empty collection can't be inferred here.");
        var subType = type.RemoveCollection();
        foreach (var expr in Values)
            expr.SetPostType(context, subType);
    }

    protected override Type CalcPreType(Context context)
    {
        if (Values.Count == 0)
            return ValueType.Collection;
        Type type = ValueType.None;
        foreach (var expr in Values)
            type |= expr.GetPreType(context);
        return type.AddCollection();
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        return Values;
    }
}

/// <summary><c>@name</c></summary>
internal sealed class BoundGlobal : BoundExpression
{
    public Identifier Name { get; init; } = new("");

    public Functions.IGlobal? Global
        => Functions.Registry.Globals.TryGetValue(Name.Text, out var func) ? func : null;

    protected override void CalcPostType(Context context, Type type)
    {
    }

    protected override Type CalcPreType(Context context)
    {
        if (Global is not { } func)
        {
            context.Diagnostics.Error(DiagnosticCodes.UnknownReference, Name, $"Global `{Name.Text}` not defined");
            return ValueType.Void;
        }
        return func.GetPreType(Name, context);
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        yield return Name;
    }
}

/// <summary><c>$name</c></summary>
internal sealed class BoundVariable : BoundExpression
{
    public Identifier Name { get; init; } = new("");

    /// <summary>The <c>let</c>, <c>if let</c> or <c>for let</c> of the variable; <c>null</c> for the variables of the context.</summary>
    public IVariableDeclaration? Declaration { get; private set; }

    protected override void CalcPostType(Context context, Type type)
    {
    }

    protected override Type CalcPreType(Context context)
    {
        if (Name.Text.StartsWith("$_"))
        {
            context.Diagnostics.Error(DiagnosticCodes.Variable, Name, $"Cannot use reserved variable `{CompilerNames.Display(Name.Text)}`");
            return ValueType.Void;
        }
        var info = context.Get(Name.Text);
        if (info is null)
        {
            var name = CompilerNames.Display(Name.Text);
            context.Diagnostics.Error(DiagnosticCodes.Variable, Name, CompilerNames.IsGenerated(Name.Text)
                ? $"Variable {name} not defined (the template declares `{name}`, so every `{name}` in it is its own)"
                : !context.IsInvariant && Validator.InvariantVariables.Any(x => x.Name == Name.Text)
                ? $"The built-in variable `{name}` only exists inside an invariant"
                : Validator.BuiltinVariables.ContainsKey(Name.Text)
                ? $"The built-in variable `{name}` doesn't exist here"
                : BuiltinHint(context) is { } hint
                ? $"Variable {name} not defined. Built-in variables start with `@`: {hint}"
                : $"Variable {name} not defined");
            return ValueType.Void;
        }
        info.Use.Add(this);
        Declaration = info.Definition as IVariableDeclaration;
        return info.Type;
    }

    /// <summary>
    /// For <c>$x</c> that names a built-in variable: the built-in names that the func or step has,
    /// or all of them if it has none; <c>null</c> if <c>$x</c> names no built-in.
    /// </summary>
    private string? BuiltinHint(Context context)
    {
        var candidates = Validator.RenamedBuiltinVariables.TryGetValue(Name.Text, out var renamed) ? renamed
            : Validator.BuiltinVariables.ContainsKey("@" + Name.Text[1..]) ? ["@" + Name.Text[1..]]
            : null;
        if (candidates is null)
            return null;
        var here = candidates.Where(x => context.Get(x) is not null).ToArray();
        return string.Join(" or ", (here.Length > 0 ? here : candidates).Select(x => $"`{x}`"));
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        yield return Name;
    }
}

/// <summary>
/// A plain name: the name of an element of any kind. The element is looked up by the name; it
/// must be unique among all kinds (<see cref="CalculatedType"/>).
/// </summary>
internal sealed class BoundName : BoundExpression
{
    public Identifier Name { get; init; } = new("");

    /// <summary>The element of the name; <c>null</c> if it is not unique.</summary>
    public BoundTypedName? CalculatedType { get; private set; }

    protected override void CalcPostType(Context context, Type type)
    {
        CalculatedType?.SetPostType(context, type);
    }

    protected override Type CalcPreType(Context context)
    {
        CalculatedType = null;
        (ValueType, NameType)? Check<T>(ValueType type, NameType name, Dictionary<string, T> dict)
        {
            return dict.ContainsKey(Name.Text) ? (type, name) : null;
        }
        var result = new List<(ValueType, NameType)?>()
        {
            Check(ValueType.ModeType, NameType.Mode, context.Program.Modes),
            Check(ValueType.CharacterType, NameType.Character, context.Program.Characters),
            Check(ValueType.WinType, NameType.Win, context.Program.Wins),
            Check(ValueType.PhaseType, NameType.Phase, context.Program.Phases),
            Check(ValueType.SceneType, NameType.Scene, context.Program.Scenes),
            Check(ValueType.VotingType, NameType.Voting, context.Program.Votings),
            Check(ValueType.SequenceType, NameType.Sequence, context.Program.Sequences),
            Check(ValueType.EventType, NameType.Event, context.Program.Events),
            Check(ValueType.OptionType, NameType.Option, context.Program.Options),
            Check(ValueType.LabelType, NameType.Label, context.Program.Labels),
            Check(ValueType.Faction, NameType.Faction, context.Program.Factions),
        }.Where(x => x.HasValue).Select(x => x!.Value).ToList();
        if (result.Count == 0)
        {
            context.Diagnostics.Error(DiagnosticCodes.UnknownReference, Name, $"Name {Name.Text} not found");
            return ValueType.Void;
        }
        if (result.Count == 1)
        {
            CalculatedType = new BoundTypedName
            {
                Syntax = Syntax,
                Location = Location,
                Name = Name,
                Type = result[0].Item2,
            };
            return CalculatedType.GetPreType(context);
        }
        context.Diagnostics.Error(DiagnosticCodes.UnknownReference, Name, $"The name {Name.Text} is defined multiple times (as {string.Join(", ", result.Select(x => x.Item2.ToString()))}). Annotate the correct type to select which one you want to use.");
        var type = result.Select(x => x.Item1).Aggregate(ValueType.None, (x, y) => x | y);
        return type == ValueType.None ? ValueType.Void : type;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        yield return CalculatedType is null ? Name : CalculatedType;
    }
}

/// <summary><c>name(args)</c>: a call of a function.</summary>
internal sealed class BoundCall : BoundExpression
{
    public Identifier Name { get; init; } = new("");

    public List<BoundArgument> Values { get; } = [];

    public Functions.ICallFunction? Function
        => Functions.Registry.CallFunctions.TryGetValue(Name.Text, out var func) ? func : null;

    protected override void CalcPostType(Context context, Type type)
    {
        Function?.SetPostType(Name, context, Values, type);
    }

    protected override Type CalcPreType(Context context)
    {
        if (Function is not { } func)
        {
            context.Diagnostics.Error(DiagnosticCodes.UnknownReference, Name, $"Function `{Name.Text}` not defined");
            return ValueType.Void;
        }
        if (func is not Functions.ICustomArgumentHandler)
            foreach (var value in Values)
                _ = value.GetPreType(context);
        var result = func.GetPreType(Name, context, Values);
        return result;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        yield return Name;
        if (Function is Functions.ICustomChildrenIterator<BoundArgument> iter)
        {
            foreach (var arg in iter.GetChildren(Values))
                yield return arg;
        }
        foreach (var arg in Values)
            yield return arg;
    }
}

/// <summary>An argument of a call: <c>value</c> or <c>name = value</c>.</summary>
internal sealed class BoundArgument : BoundNode, IBoundStatement
{
    public Identifier? Name { get; init; }

    public IBoundExpression? Value { get; init; }

    public Type PreType { get; set; }
    public Type PostType { get; set; }

    /// <summary>
    /// What a function with its own argument handling resolved the argument to, for writing the
    /// call (the setting of <c>setting(name)</c>).
    /// </summary>
    public object? Resolved { get; set; }

    public IEnumerable<ISourceNode> GetChildren()
    {
        if (Name is not null)
            yield return Name;
        if (Value is not null)
            yield return Value;
    }

    public Type GetPreType(Context context)
    {
        return PreType = Value?.GetPreType(context) ?? ValueType.None;
    }

    public void SetPostType(Context context, Type type)
    {
        Value?.SetPostType(context, type);
        PostType = Value?.PostType ?? ValueType.None;
    }
}

/// <summary><c>true</c> or <c>false</c></summary>
internal sealed class BoundBool : BoundExpression
{
    public bool Value { get; init; }

    protected override void CalcPostType(Context context, Type type)
    {
    }

    protected override Type CalcPreType(Context context)
    {
        return ValueType.Bool;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        return [];
    }
}

/// <summary>A string literal (with its quotes).</summary>
internal sealed class BoundString : BoundExpression
{
    public Identifier Value { get; init; } = new("");

    protected override void CalcPostType(Context context, Type type)
    {
    }

    protected override Type CalcPreType(Context context)
    {
        return ValueType.String;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        yield return Value;
    }
}

/// <summary>An integer literal; negative if it follows a <c>-</c> (<c>-5</c>).</summary>
internal sealed class BoundInteger : BoundExpression
{
    public Identifier Value { get; init; } = new("");

    protected override void CalcPostType(Context context, Type type)
    {
    }

    protected override Type CalcPreType(Context context)
    {
        return ValueType.Int;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        yield return Value;
    }
}

/// <summary><c>kind Name</c>: an element of the kind (or the type of the element).</summary>
internal sealed class BoundTypedName : BoundExpression
{
    public NameType Type { get; init; }

    public Identifier Name { get; init; } = new("");

    protected override void CalcPostType(Context context, Type type)
    {
        if (PreType.HasFlag(ValueType.LabelType))
        {
            var existingMask = PreType.Flag & ValueType.LABEL_TARGET;
            var expectingMask = type.Flag & ValueType.LABEL_TARGET;
            if ((existingMask & expectingMask) != expectingMask)
            {
                context.Diagnostics.Error(DiagnosticCodes.Type, Name, $"Label `{Name.Text}` cannot be used for {{{expectingMask}}} but can only used for {{{existingMask}}}");
            }
            if (type.HasFlag(ValueType.LabelNoWith) &&
                context.Program.Labels.TryGetValue(Name.Text, out var label) &&
                label.Merged().Withs.Count > 0
            )
            {
                context.Diagnostics.Error(DiagnosticCodes.Type, Name, $"Label `{Name.Text}` cannot be used at this place, because it has additional information attached to it.");
            }
        }
    }

    private ValueType GetLabelTypeFlag(Context context, ValueType type)
    {
        return !type.HasFlag(ValueType.LabelType) ? ValueType.None :
            context.Program.Labels[Name.Text].Merged().Target.ToType();
    }

    protected override Type CalcPreType(Context context)
    {
        ValueType Check<T>(ValueType type, Dictionary<string, T> dict)
            where T : Symbol
        {
            if (!dict.TryGetValue(Name.Text, out var value))
            {
                context.Diagnostics.Error(DiagnosticCodes.UnknownReference, Name, $"{Type} {Name.Text} not found");
                return ValueType.Void;
            }
            if (value.IsAbstract)
                context.Diagnostics.Error(DiagnosticCodes.UnknownReference, Name, $"{Type} {Name.Text} is defined as abstract and therefore cannot be referenced.");
            return type;
        }
        ValueType CheckFaction()
        {
            if (context.Program.Factions.Count == 0)
                return NoFactions(context, Name);
            // an unknown faction is still a faction: its use reports nothing more
            _ = Check(ValueType.Faction, context.Program.Factions);
            return ValueType.Faction;
        }
        var type = Type switch
        {
            NameType.Mode => Check(ValueType.ModeType, context.Program.Modes),
            NameType.Character => Check(ValueType.CharacterType, context.Program.Characters),
            NameType.Win => Check(ValueType.WinType, context.Program.Wins),
            NameType.Phase => Check(ValueType.PhaseType, context.Program.Phases),
            NameType.Scene => Check(ValueType.SceneType, context.Program.Scenes),
            NameType.Voting => Check(ValueType.VotingType, context.Program.Votings),
            NameType.Sequence => Check(ValueType.SequenceType, context.Program.Sequences),
            NameType.Event => Check(ValueType.EventType, context.Program.Events),
            NameType.Option => Check(ValueType.OptionType, context.Program.Options),
            NameType.Label => Check(ValueType.LabelType, context.Program.Labels),
            NameType.Faction => CheckFaction(),
            _ => throw new InvalidOperationException($"Invalid type {Type}"),
        };
        return type | GetLabelTypeFlag(context, type);
    }

    /// <summary>
    /// Reports a faction feature in a mode group without <c>faction</c> elements; the value type
    /// a faction has.
    /// </summary>
    public static ValueType NoFactions(Context context, ISourceNode source)
    {
        context.Diagnostics.Error(DiagnosticCodes.Faction, source,
            "The mode group declares no faction (`faction Name;`), so it can't use factions.");
        return ValueType.Faction;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        yield return Name;
    }
}

/// <summary>
/// <c>#name(args)</c> or <c>collection | #name(args)</c>: a call of a template function. The
/// <see cref="TemplateExpander"/> replaces it by the body of the template before the types are
/// computed (a pipe call by a loop that calls it for each element); the types of a call that is
/// left (it has errors) are not computed.
/// </summary>
internal sealed class BoundTemplateCall : BoundExpression
{
    /// <summary>The name without <c>#</c>.</summary>
    public Identifier Name { get; init; } = new("");

    /// <summary>The arguments; of a pipe call the collection before the <c>|</c> first.</summary>
    public List<BoundArgument> Args { get; } = [];

    /// <summary>
    /// A pipe call: the first argument is the collection before the <c>|</c>, and the template
    /// is called with each of its elements as the first argument.
    /// </summary>
    public bool Piped { get; init; }

    /// <summary><c>#name</c> for the messages.</summary>
    public string Display => "#" + Name.Text;

    protected override void CalcPostType(Context context, Type type)
    {
    }

    protected override Type CalcPreType(Context context)
    {
        return ValueType.Void;
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        yield return Name;
        foreach (var arg in Args)
            yield return arg;
    }
}

/// <summary>
/// A block as an expression: the body of an inlined template function with the temporary
/// variables of its arguments (see <see cref="TemplateExpander"/>). The statements run in their
/// own scope and the value is the value of the last one.
/// </summary>
internal sealed class BoundBlockExpression : BoundExpression
{
    public BoundBlock Block { get; init; } = new();

    protected override void CalcPostType(Context context, Type type)
    {
        // a value is expected: the flag Mutable comes from the statements of the block (a
        // temporary variable), not from the value
        Block.SetPostType(context, type.HasFlag(ValueType.Void) ? type : new Type(type.Flag & ~ValueType.Mutable, type.CollectionDepth));
        // the last statement of the block converts its value to the type
        PreType = type;
    }

    protected override Type CalcPreType(Context context)
    {
        var type = Block.GetPreType(context);
        // a variable of the block is no change of the state that the caller sees
        var changes = Block.Statements.Any(x => x is BoundLet let
            ? let.Value?.PreType.HasFlag(ValueType.Mutable) ?? false
            : x.PreType.HasFlag(ValueType.Mutable));
        return changes ? type : new Type(type.Flag & ~ValueType.Mutable, type.CollectionDepth);
    }

    public override IEnumerable<ISourceNode> GetChildren()
    {
        yield return Block;
    }
}
