using W5Logic.Ast;

namespace W5Logic.Functions;

internal interface IFunction
{
    string Name { get; }
}

internal interface ICustomArgumentHandler : IFunction
{
}

internal interface ICallFunction : IFunction
{
    Ast.Type GetPreType(Id name, Context context, List<Ast.Argument> Args);

    void SetPostType(Id name, Context context, List<Ast.Argument> Args, Ast.Type expected);

    void Write(Output output, List<Ast.Argument> Args, Ast.Type expected);

    void WriteCallDoc(Output output);
}

internal interface IPipedFunction : IFunction
{
    Ast.Type GetPreType(Id name, Context context, Ast.Type consumedType, List<Ast.IExpression> Args);

    Ast.Type SetPostType(Id name, Context context, Ast.Type consumedType, List<Ast.IExpression> Args, Ast.Type expected);

    void Write(Output output, Ast.Type consumedType, List<Ast.IExpression> Args, Ast.Type expected);

    void WritePipedDoc(Output output);
}

internal interface IGlobal : IFunction
{
    Ast.Type GetPreType(Id name, Context context);

    void Write(Output output);

    void WriteGlobalDoc(Output output);
}

internal interface ICustomChildrenIterator<T>
    where T : IStatement
{
    public IEnumerable<ISourceNode> GetChildren(List<T> args);
}

/// <summary>
/// All functions and globals of the language. The tables are filled once and never change; the
/// function objects have no state.
/// </summary>
internal static class Registry
{
    public static IReadOnlyDictionary<string, ICallFunction> CallFunctions { get; } = Create<ICallFunction>();

    public static IReadOnlyDictionary<string, IPipedFunction> PipedFunctions { get; } = Create<IPipedFunction>();

    public static IReadOnlyDictionary<string, IGlobal> Globals { get; } = Create<IGlobal>();

    private static Dictionary<string, T> Create<T>()
        where T : IFunction
    {
        // sorted by name: the docs list the functions in this order
        var dict = new Dictionary<string, T>();
        foreach (var instance in typeof(T).Assembly.GetTypes()
            .Where(x => typeof(T).IsAssignableFrom(x) && !x.IsAbstract && x.IsClass)
            .Select(Activator.CreateInstance)
            .OfType<T>()
            .OrderBy(x => x.Name, StringComparer.Ordinal))
            dict.Add(instance.Name, instance);
        return dict;
    }

    public static void WriteDoc(Output output)
    {
        output.WriteLine("# Functions");
        output.WriteLine();
        output.WriteLine("## Global collections");
        output.WriteLine();
        foreach (var (_, func) in Globals)
            func.WriteGlobalDoc(output);
        output.WriteLine("## Callable functions");
        output.WriteLine();
        foreach (var (_, func) in CallFunctions)
            func.WriteCallDoc(output);
        output.WriteLine("## Pipeable functions");
        output.WriteLine();
        foreach (var (_, func) in PipedFunctions)
            func.WritePipedDoc(output);
    }

    public static void WriteGlobalDoc(Output output, string signature, Ast.Type type, string doc)
    {
        output.WriteLine($"### `{signature}`");
        output.WriteLine();
        output.WriteLine(doc);
        output.WriteLine();
        output.WriteLine("| Info | Value |");
        output.WriteLine("|-|-|");
        output.Write($"| Return Type | ");
        type.WriteDoc(output);
        output.WriteLine(" |");
        output.WriteLine();
    }

    public static void WriteCallDoc(Output output, string signature, List<(string name, Ast.Type type)> args, Ast.Type returnType, string doc)
    {
        output.WriteLine($"### `{signature}`");
        output.WriteLine();
        output.WriteLine(doc);
        output.WriteLine();
        output.WriteLine("| Info | Value |");
        output.WriteLine("|-|-|");
        foreach (var (name, type) in args)
        {
            output.Write($"| Arg `{name}` | ");
            type.WriteDoc(output);
            output.WriteLine(" |");
        }
        output.Write($"| Return Type | ");
        returnType.WriteDoc(output);
        output.WriteLine(" |");
        output.WriteLine();
    }

    public static void WritePipeDoc(Output output, string signature, Ast.Type expectedType, List<(string name, Ast.Type type)> args, Ast.Type returnType, string doc)
    {
        output.WriteLine($"### `<col> | {signature}`");
        output.WriteLine();
        output.WriteLine(doc);
        output.WriteLine();
        output.WriteLine("| Info | Value |");
        output.WriteLine("|-|-|");
        output.Write($"| Pipe Input Type | ");
        expectedType.WriteDoc(output);
        output.WriteLine(" |");
        foreach (var (name, type) in args)
        {
            output.Write($"| Arg `{name}` | ");
            type.WriteDoc(output);
            output.WriteLine(" |");
        }
        output.Write($"| Return Type | ");
        returnType.WriteDoc(output);
        output.WriteLine(" |");
        output.WriteLine();
    }
}
