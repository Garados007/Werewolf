using W5Logic.Parsing;

namespace W5Logic;

/// <summary>The options of <see cref="Compilation.Compile"/>.</summary>
public sealed record CompileOptions
{
    /// <summary>The namespace of the generated code; <c>null</c> for none.</summary>
    public string? Namespace { get; init; }

    /// <summary>Generate the C# code (otherwise only check the sources and create the info).</summary>
    public bool EmitCode { get; init; } = true;

    /// <summary>Create the docs of the functions and the element methods (Markdown).</summary>
    public bool WriteDocs { get; init; }
}

/// <summary>A generated text: C# code or a doc.</summary>
/// <param name="HintName">the file name, e.g. <c>Logic.cs</c></param>
public sealed record GeneratedFile(string HintName, string Text);

/// <summary>The result of <see cref="Compilation.Compile"/>.</summary>
public sealed class CompileResult(
    IReadOnlyList<LogicDiagnostic> diagnostics,
    IReadOnlyList<GeneratedFile> code,
    IReadOnlyList<GeneratedFile> docs,
    LogicTools.Info? info)
{
    /// <summary>Syntax and semantic diagnostics, sorted by file, line, column and message.</summary>
    public IReadOnlyList<LogicDiagnostic> Diagnostics { get; } = diagnostics;

    public bool HasErrors => Diagnostics.Any(x => x.IsError);

    /// <summary>The generated C# code; empty if there are errors or no code was requested.</summary>
    public IReadOnlyList<GeneratedFile> Code { get; } = code;

    /// <summary>The docs (see <see cref="CompileOptions.WriteDocs"/>).</summary>
    public IReadOnlyList<GeneratedFile> Docs { get; } = docs;

    /// <summary>The info of the sources (names of the elements, used options, ...); <c>null</c> if there are errors.</summary>
    public LogicTools.Info? Info { get; } = info;
}

/// <summary>
/// Compiles w5logic sources to C#. Pure: no file IO, no console and no shared state, so the CLI
/// and a source generator use the same code path.
/// </summary>
public static class Compilation
{
    /// <summary>The name of the generated code file.</summary>
    public const string CodeFileName = "Logic.cs";

    /// <summary>
    /// Compiles all sources together. The order of the sources doesn't matter: they are sorted by
    /// path (ordinal, with <c>/</c> separators), which sets the order of the generated code.
    /// </summary>
    public static CompileResult Compile(IEnumerable<(string Path, string Text)> sources, CompileOptions? options = null)
    {
        options ??= new CompileOptions();
        var diagnostics = new DiagnosticBag();
        var code = new List<GeneratedFile>();
        var docs = new List<GeneratedFile>();
        LogicTools.Info? info = null;
        try
        {
            info = Run(sources, options, diagnostics, code, docs);
        }
        catch (InsufficientExecutionStackException)
        {
            diagnostics.Error(DiagnosticCodes.Internal, (Location?)null, "The logic is nested too deep for the stack of the compiler.");
        }
        catch (Exception e)
        {
            diagnostics.Error(DiagnosticCodes.Internal, (Location?)null, $"Internal compiler error: {e.Message}");
        }
        if (diagnostics.HasErrors)
        {
            code.Clear();
            info = null;
        }
        return new CompileResult([.. LogicDiagnostic.Sort(diagnostics.Items)], code, docs, info);
    }

    private static LogicTools.Info? Run(
        IEnumerable<(string Path, string Text)> sources,
        CompileOptions options,
        DiagnosticBag diagnostics,
        List<GeneratedFile> code,
        List<GeneratedFile> docs)
    {
        var files = sources
            .Select(x => new SourceFile(x.Path, x.Text))
            .OrderBy(x => x.Path.Replace('\\', '/'), StringComparer.Ordinal)
            .ToList();

        // parse
        var trees = files.Select(file => (file, tree: Parser.Parse(file.Text))).ToList();
        foreach (var (file, tree) in trees)
            foreach (var diagnostic in tree.Diagnostics)
                diagnostics.Add(LogicDiagnostic.Create(
                    diagnostic.Code, diagnostic.Severity, new Location(file, diagnostic.Span), diagnostic.Message));
        if (diagnostics.HasErrors)
            return null;

        // map to the AST
        var asts = trees.Select(x => Ast.SyntaxMapper.Map(x.file, x.tree, diagnostics)).ToList();
        if (diagnostics.HasErrors)
            return null;

        var generator = new Generator(asts, diagnostics);
        if (options.WriteDocs)
        {
            var functions = new Output();
            Functions.Registry.WriteDoc(functions);
            docs.Add(new GeneratedFile("Functions.md", functions.ToString()));
        }
        var methods = options.WriteDocs ? new Output() : null;
        _ = generator.Validate(methods);
        if (methods is not null)
            docs.Add(new GeneratedFile("Node-Methods.md", methods.ToString()));
        if (diagnostics.HasErrors)
            return null;

        var info = generator.GetInfo();
        // writing resolves the inheritance, which finds more errors (e.g. a `with` of a label
        // redefined with another type): it runs without EmitCode as well
        var output = new Output();
        generator.Write(options.Namespace, output);
        if (options.EmitCode)
            code.Add(new GeneratedFile(CodeFileName, output.ToString()));
        return info;
    }
}
