namespace W5Logic.Binding;

/// <summary>The variables of a scope while the types of a code block are computed.</summary>
internal sealed class Context
{
    public Context? Parent { get; }

    public BoundProgram Program { get; }

    public DiagnosticBag Diagnostics => Program.Diagnostics;

    public Dictionary<string, VariableInfo> Variables { get; } = [];

    /// <summary>
    /// The code of an invariant: only here are <c>assert</c> and the other built-ins of the
    /// invariants allowed (see <see cref="Validator.InvariantVariables"/>).
    /// </summary>
    public bool IsInvariant { get; }

    public Context(BoundProgram program, bool isInvariant = false)
    {
        Program = program;
        IsInvariant = isInvariant;
    }

    public Context(Context parent)
    {
        Parent = parent;
        Program = parent.Program;
        IsInvariant = parent.IsInvariant;
    }

    /// <summary>
    /// Reports a built-in of the invariants that is used outside of one; true if it is allowed
    /// here.
    /// </summary>
    public bool RequireInvariant(ISourceNode source, string what)
    {
        if (IsInvariant)
            return true;
        Diagnostics.Error(DiagnosticCodes.Call, source, $"{what} is only allowed inside an invariant.");
        return false;
    }

    public VariableInfo? Get(string name)
    {
        var result = Variables.TryGetValue(name, out var info) ? info : Parent?.Get(name);
        return result is null || result.Deleted ? null : result;
    }

    public void Delete(string name)
    {
        Variables[name] = new VariableInfo(name, ValueType.None, null)
        {
            Deleted = true,
        };
    }

    public void Add(string name, Type type)
    {
        Variables.Add(name, new VariableInfo(name, type, null));
    }

    /// <summary>
    /// Declares the variable of a <c>let</c>. A variable of the same name and type that a
    /// <c>let</c> declared in an outer scope is assigned instead (<see cref="BoundLet.Redefinition"/>).
    /// </summary>
    public void Add(BoundLet statement)
    {
        var type = statement.Value?.PreType.Flag == ValueType.None ?
            statement.Value?.GetPreType(this) : statement.Value?.PreType;
        if (Get(statement.Name.Text) is VariableInfo info)
        {
            if (info.Type != type)
            {
                Diagnostics.Error(DiagnosticCodes.Variable, statement.Name, $"Cannot redefine variable {CompilerNames.Display(statement.Name.Text)} with new type {type} when former type was {info.Type}.");
                return;
            }
            if (info.Definition is not BoundLet)
            {
                Diagnostics.Error(DiagnosticCodes.Variable, statement.Name, $"Cannot redefine variable {CompilerNames.Display(statement.Name.Text)}");
                return;
            }
            statement.Redefinition = true;
            statement.Target = (BoundLet)info.Definition;
        }
        else
        {
            Variables.Add(statement.Name.Text,
                new VariableInfo(statement.Name.Text, type ?? ValueType.Void, statement));
        }
    }

    public void Add(BoundIfLet statement)
    {
        var type = (statement.Value?.PreType.Flag == ValueType.None ?
            statement.Value?.GetPreType(this) : statement.Value?.PreType) ?? ValueType.Void;
        if (Get(statement.Name.Text) is not null)
            Diagnostics.Error(DiagnosticCodes.Variable, statement.Name, $"Cannot redefine variable {CompilerNames.Display(statement.Name.Text)}");
        Variables.Add(statement.Name.Text, new VariableInfo(
            statement.Name.Text,
            new Type(type.Flag & ~ValueType.Optional, type.CollectionDepth),
            statement));
    }

    public void Add(BoundFor statement)
    {
        var type = (statement.Value?.PreType.Flag == ValueType.None ?
            statement.Value?.GetPreType(this) : statement.Value?.PreType) ?? ValueType.Void;
        type = type.CollectionDepth <= 1 ? type.Flag & ~ValueType.Collection :
            new Type(type.Flag, type.CollectionDepth - 1);
        if (Get(statement.Name.Text) is not null)
            Diagnostics.Error(DiagnosticCodes.Variable, statement.Name, $"Cannot redefine variable {CompilerNames.Display(statement.Name.Text)}");
        Variables.Add(statement.Name.Text, new VariableInfo(
            statement.Name.Text,
            type,
            statement));
    }

    public void Check()
    {
        foreach (var (_, variable) in Variables)
            variable.Check(Diagnostics);
    }
}

internal sealed record VariableInfo(
    string Name,
    Type Type,
    ISourceNode? Definition
)
{
    public List<IBoundStatement> Use { get; set; } = [];

    public bool Deleted { get; set; }

    public void Check(DiagnosticBag diagnostics)
    {
        if (Definition is null || Use.Count > 0)
            return;
        diagnostics.Warning(DiagnosticCodes.Unused, Definition, $"Variable {CompilerNames.Display(Name)} is never used and this statement can be removed.");
    }
};
