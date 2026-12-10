using W5Logic.Binding;

namespace W5Logic.Functions;

internal interface IFunction
{
    string Name { get; }
}

internal interface ICustomArgumentHandler : IFunction
{
}

/// <summary>
/// A function with an effect: it changes the game (<c>add</c>, <c>remove</c>, ...) or takes
/// numbers of the random generator (<c>rand</c>, <c>shuffle</c>). A template computes such an
/// argument exactly once, in the order of the call (see <see cref="TemplateExpander"/>).
/// </summary>
internal interface IEffectFunction : IFunction
{
    /// <summary>The call with this number of arguments has an effect.</summary>
    bool HasEffect(int argumentCount);
}

internal interface ICallFunction : IFunction
{
    Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args);

    void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected);

    void Write(Output output, List<BoundArgument> Args, Binding.Type expected);

    void WriteCallDoc(Output output);
}

internal interface IPipedFunction : IFunction
{
    /// <summary>
    /// The names of the arguments in their order, for named arguments (<c>| get(index = 0)</c>);
    /// empty if the function takes no named arguments.
    /// </summary>
    IReadOnlyList<string> Parameters { get; }

    Binding.Type GetPreType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args);

    Binding.Type SetPostType(Identifier name, Context context, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected);

    void Write(Output output, Binding.Type consumedType, List<IBoundExpression> Args, Binding.Type expected);

    void WritePipedDoc(Output output);
}

internal interface IGlobal : IFunction
{
    Binding.Type GetPreType(Identifier name, Context context);

    void Write(Output output);

    void WriteGlobalDoc(Output output);
}

internal interface ICustomChildrenIterator<T>
    where T : IBoundStatement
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

    public static void WriteGlobalDoc(Output output, string signature, Binding.Type type, string doc)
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

    public static void WriteCallDoc(Output output, string signature, List<(string name, Binding.Type type)> args, Binding.Type returnType, string doc)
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

    public static void WritePipeDoc(Output output, string signature, Binding.Type expectedType, List<(string name, Binding.Type type)> args, Binding.Type returnType, string doc)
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
