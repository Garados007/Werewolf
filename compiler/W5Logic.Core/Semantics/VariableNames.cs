using W5Logic.Binding;
using ValueType = W5Logic.Binding.ValueType;

namespace W5Logic;

/// <summary>
/// The C# names of the variables of one func or step body. A variable keeps its name
/// (<c>$x</c> → <c>@x</c>) unless C# forbids it: in C# the scope of a local is its whole block
/// (the <c>out var</c> of an <c>if let</c> belongs to the block around the <c>if</c>), and a local
/// may not have the name of a local of a block around it (CS0128, CS0136), which w5logic allows
/// (two <c>if let $x</c> one after the other, a <c>let $x</c> inside a loop and after it). Such a
/// variable gets a number (<c>@x1</c>), unique in the body. Inside a lambda (the value of an
/// <c>if</c> or <c>for</c>, a <c>filter</c>) names may repeat the ones outside it.
/// </summary>
internal sealed class VariableNames
{
    /// <summary>A C# block; <see cref="IsFunction"/> for the body of a method or lambda.</summary>
    private sealed class Scope(Scope? parent, bool isFunction)
    {
        public Scope? Parent { get; } = parent;

        public bool IsFunction { get; } = isFunction;

        /// <summary>The method or lambda the block belongs to.</summary>
        public Scope Function => IsFunction || Parent is null ? this : Parent.Function;

        public bool Contains(Scope other)
        {
            for (var scope = other; scope is not null; scope = scope.Parent)
                if (scope == this)
                    return true;
            return false;
        }
    }

    private readonly List<(IVariableDeclaration Node, string Name, Scope Scope)> declarations = [];

    private readonly HashSet<string> names = [];

    private VariableNames()
    {
    }

    /// <summary>Sets <see cref="IVariableDeclaration.CSharpName"/> of every variable of the body.</summary>
    public static void Assign(BoundBlock body)
    {
        var names = new VariableNames();
        var root = new Scope(null, isFunction: true);
        foreach (var part in body.Parts.Count > 0 ? body.Parts : [body])
            names.Block(part, body.Parts.Count > 0 ? new Scope(root, isFunction: false) : root);
        names.AssignNames();
    }

    private void AssignNames()
    {
        var assigned = new List<(string Name, Scope Scope)>();
        bool Conflicts(string name, Scope scope)
            => assigned.Any(x => x.Name == name && x.Scope.Function == scope.Function
                && (x.Scope.Contains(scope) || scope.Contains(x.Scope)));
        foreach (var (node, name, scope) in declarations)
        {
            var result = name;
            for (var i = 1; Conflicts(result, scope); i++)
            {
                result = name + i;
                while (names.Contains(result))
                    result = name + ++i;
            }
            _ = names.Add(result);
            assigned.Add((result, scope));
            node.CSharpName = result;
        }
    }

    private void Declare(IVariableDeclaration node, string name, Scope scope)
    {
        // `$x` → `x`, the discard of a loop `$_` → `_`, a variable of an inlined template `_t_x`
        var csharp = CompilerNames.IsGenerated(name) ? CompilerNames.CSharp(name) : name.Substring(1);
        _ = names.Add(csharp);
        declarations.Add((node, csharp, scope));
    }

    private void Block(BoundBlock? block, Scope scope)
    {
        if (block is null)
            return;
        foreach (var part in block.Parts)
            Block(part, new Scope(scope, isFunction: false));
        if (block.Parts.Count > 0)
            return;
        foreach (var statement in block.Statements)
            Node(statement, scope);
    }

    private void Node(IBoundStatement? node, Scope scope)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (node)
        {
            case null:
                return;
            case BoundBlock block:
                Block(block, new Scope(scope, isFunction: false));
                return;
            case BoundLet let:
                Node(let.Value, scope);
                if (!let.Redefinition)
                    Declare(let, let.Name.Text, scope);
                return;
            case BoundIfLet ifLet:
            {
                // with a value it is a lambda
                var inner = ifLet.PostType.HasFlag(ValueType.Void) ? scope : new Scope(scope, isFunction: true);
                Node(ifLet.Value, inner);
                if (ifLet.Name.Text != "$_")
                    Declare(ifLet, ifLet.Name.Text, inner);
                Block(ifLet.Success, new Scope(inner, isFunction: false));
                Block(ifLet.Fail, new Scope(inner, isFunction: false));
                return;
            }
            case BoundIf @if:
            {
                var inner = @if.PostType.HasFlag(ValueType.Void) ? scope : new Scope(scope, isFunction: true);
                Node(@if.Expression, inner);
                Block(@if.Success, new Scope(inner, isFunction: false));
                Block(@if.Fail, new Scope(inner, isFunction: false));
                return;
            }
            case BoundFor @for:
            {
                // with a value it is a lambda (`.Select(x => ...)`), otherwise a foreach whose
                // variable belongs to the loop
                Node(@for.Value, scope);
                var inner = new Scope(scope, isFunction: !@for.PostType.HasFlag(ValueType.Void));
                Declare(@for, @for.Name.Text, inner);
                Block(@for.Loop, new Scope(inner, isFunction: false));
                return;
            }
            case BoundConditional conditional:
            {
                Node(conditional.Expression, scope);
                var success = new Scope(scope, isFunction: false);
                foreach (var statement in conditional.Success)
                    Node(statement, success);
                var fail = new Scope(scope, isFunction: false);
                foreach (var statement in conditional.Fail)
                    Node(statement, fail);
                return;
            }
            case BoundBlockExpression expression:
                // with a value it is a lambda
                Block(expression.Block, new Scope(scope, isFunction: !expression.PostType.HasFlag(ValueType.Void)));
                return;
            case BoundPipe pipe:
                Node(pipe.Left, scope);
                // the arguments of a pipe call may be a lambda (filter): names may repeat there
                foreach (var call in pipe.Right)
                {
                    var lambda = new Scope(scope, isFunction: true);
                    foreach (var arg in call.Args)
                        Node(arg, lambda);
                }
                return;
            default:
                foreach (var child in node.GetChildren())
                    if (child is IBoundStatement statement)
                        Node(statement, scope);
                return;
        }
    }
}

/// <summary>A node that declares a variable: <c>let</c>, <c>if let</c>, <c>for let</c>.</summary>
internal interface IVariableDeclaration : ISourceNode
{
    /// <summary>The name in C# without <c>@</c> (<see cref="VariableNames"/>); <c>null</c> before it is set.</summary>
    string? CSharpName { get; set; }
}
