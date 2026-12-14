using W5Logic.Parsing;

namespace W5Logic;

/// <summary>The options of <see cref="Compilation.Compile(IEnumerable{ParsedSource}, CompileOptions?, CancellationToken)"/>.</summary>
public sealed record CompileOptions
{
    /// <summary>
    /// The namespace of the mode classes; <c>null</c> for none. The other classes of a real mode
    /// <c>M</c> are in the namespace <c>&lt;Namespace&gt;.M</c> (<c>M</c> without a namespace). A
    /// group without real modes has all its classes in this namespace.
    /// </summary>
    public string? Namespace { get; init; }

    /// <summary>Generate the C# code (otherwise only check the sources and create the info).</summary>
    public bool EmitCode { get; init; } = true;

    /// <summary>Create the docs of the functions and the element methods (Markdown).</summary>
    public bool WriteDocs { get; init; }

    /// <summary>
    /// Map the statements of the generated code to the w5logic sources with <c>#line</c>
    /// directives (<c>#line (line,column)-(line,column) offset "path"</c>, the path as given to
    /// the compiler). For the debugger and the coverage tools the paths should be absolute.
    /// </summary>
    public bool LineDirectives { get; init; }
}

/// <summary>A generated text: C# code or a doc.</summary>
/// <param name="HintName">the file name, e.g. <c>Logic.cs</c></param>
public sealed record GeneratedFile(string HintName, string Text);

/// <summary>The result of <see cref="Compilation.Compile(IEnumerable{ParsedSource}, CompileOptions?, CancellationToken)"/>.</summary>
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
/// A parsed source file. Two instances are equal if their paths and texts are equal (the syntax
/// tree follows from the text), so a source generator can cache the parse of a file.
/// </summary>
public sealed class ParsedSource : IEquatable<ParsedSource>
{
    internal ParsedSource(SourceFile file, Syntax.SyntaxTree tree)
    {
        File = file;
        Tree = tree;
    }

    public string Path => File.Path;

    public string Text => File.Text;

    internal SourceFile File { get; }

    internal Syntax.SyntaxTree Tree { get; }

    public bool Equals(ParsedSource? other)
        => other is not null
            && string.Equals(Path, other.Path, StringComparison.Ordinal)
            && string.Equals(Text, other.Text, StringComparison.Ordinal);

    public override bool Equals(object? obj) => Equals(obj as ParsedSource);

    public override int GetHashCode()
        => unchecked(StringComparer.Ordinal.GetHashCode(Path) * 31 + StringComparer.Ordinal.GetHashCode(Text));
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
    /// Parses one source file. Its syntax errors are reported by
    /// <see cref="Compile(IEnumerable{ParsedSource}, CompileOptions?, CancellationToken)"/>.
    /// </summary>
    public static ParsedSource Parse(string path, string text)
        => new(new SourceFile(path, text), Parser.Parse(text));

    /// <summary>
    /// Compiles all sources together. The order of the sources doesn't matter: they are sorted by
    /// path (ordinal, with <c>/</c> separators), which sets the order of the generated code.
    /// </summary>
    public static CompileResult Compile(IEnumerable<(string Path, string Text)> sources, CompileOptions? options = null)
        => Compile(sources.Select(x => Parse(x.Path, x.Text)), options);

    /// <summary>
    /// Compiles all parsed sources together (see <see cref="Compile(IEnumerable{ValueTuple{string, string}}, CompileOptions?)"/>).
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellation"/> was canceled</exception>
    public static CompileResult Compile(IEnumerable<ParsedSource> sources, CompileOptions? options = null, CancellationToken cancellation = default)
    {
        options ??= new CompileOptions();
        var diagnostics = new DiagnosticBag();
        var code = new List<GeneratedFile>();
        var docs = new List<GeneratedFile>();
        LogicTools.Info? info = null;
        try
        {
            info = Run(sources, options, diagnostics, code, docs, cancellation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw;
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
        IEnumerable<ParsedSource> sources,
        CompileOptions options,
        DiagnosticBag diagnostics,
        List<GeneratedFile> code,
        List<GeneratedFile> docs,
        CancellationToken cancellation)
    {
        var trees = sources
            .OrderBy(x => x.Path.Replace('\\', '/'), StringComparer.Ordinal)
            .Select(x => (file: x.File, tree: x.Tree))
            .ToList();
        cancellation.ThrowIfCancellationRequested();

        // syntax errors
        foreach (var (file, tree) in trees)
            foreach (var diagnostic in tree.Diagnostics)
                diagnostics.Add(LogicDiagnostic.Create(
                    diagnostic.Code, diagnostic.Severity, new Location(file, diagnostic.Span), diagnostic.Message));
        if (diagnostics.HasErrors)
            return null;

        // bind the declarations and code blocks
        var symbols = new List<Binding.Symbol>();
        var templates = new List<Binding.BoundTemplate>();
        foreach (var (file, tree) in trees)
            symbols.AddRange(Binding.Binder.BindFile(file, tree, diagnostics, templates));
        if (diagnostics.HasErrors)
            return null;
        cancellation.ThrowIfCancellationRequested();

        var program = new Binding.BoundProgram(symbols, diagnostics, templates);
        // the calls of the template functions are replaced by their bodies before the types are
        // checked; an error in a template or a call stops here like an error of the binder
        var count = diagnostics.Items.Count;
        Binding.TemplateExpander.Expand(program);
        if (diagnostics.Items.Skip(count).Any(x => x.IsError))
            return null;
        cancellation.ThrowIfCancellationRequested();
        DocWriter.Check(program);
        if (options.WriteDocs)
        {
            var functions = new Output();
            Functions.Registry.WriteDoc(functions);
            docs.Add(new GeneratedFile("Functions.md", functions.ToString()));
        }
        var methods = options.WriteDocs ? new Output() : null;
        _ = new Validator(program, methods).Validate();
        if (methods is not null)
            docs.Add(new GeneratedFile("Node-Methods.md", methods.ToString()));
        // after the checks: they resolve the inheritance
        if (options.WriteDocs)
            docs.Add(new GeneratedFile(DocWriter.FileName, DocWriter.Write(program)));
        if (diagnostics.HasErrors)
            return null;
        cancellation.ThrowIfCancellationRequested();

        var info = InfoBuilder.Build(program);
        // the code is written without EmitCode as well (and thrown away): an error while writing
        // fails an info-only run too
        var modes = program.Modes.Values.Where(x => !x.IsAbstract).ToList();
        if (modes.Count == 0)
        {
            var output = new Output(options.LineDirectives);
            new Emitter(program).Write(options.Namespace, output);
            if (options.EmitCode)
                code.Add(new GeneratedFile(CodeFileName, output.ToString()));
            return info;
        }

        // every real mode gets its own class set in its own namespace
        var text = WriteModes(options, [.. modes.Select(x => (x, program))], diagnostics);
        if (diagnostics.HasErrors)
            return null;
        if (options.EmitCode)
            code.Add(new GeneratedFile(CodeFileName, text));
        foreach (var mode in modes)
            info.RealModes.Add(mode.Name.Text, InfoBuilder.Usage(program, mode, info));
        return info;
    }

    /// <summary>
    /// The code of the real modes: the mode classes in the namespace of the group, the classes of
    /// the other elements of each mode in the namespace <c>&lt;group namespace&gt;.&lt;Mode&gt;</c>.
    /// A mode whose name can't be such a namespace is reported (<see cref="DiagnosticCodes.ModeName"/>).
    /// </summary>
    private static string WriteModes(
        CompileOptions options,
        List<(Binding.ModeSymbol Mode, Binding.BoundProgram Program)> runs,
        DiagnosticBag diagnostics)
    {
        var modeClasses = new Output(options.LineDirectives);
        var unqualified = new Output();
        foreach (var (mode, program) in runs)
        {
            // fully qualified: a member, parameter or local of the mode class can have the name
            // of a mode
            var qualifier = options.Namespace is null
                ? $"global::{mode.Name.Text}."
                : $"global::{options.Namespace}.{mode.Name.Text}.";
            new Emitter(program).WriteMode(modeClasses, mode, qualifier);
            new Emitter(program).WriteMode(unqualified, mode, "");
        }
        var elements = runs.Select(x =>
        {
            var output = new Output(options.LineDirectives);
            new Emitter(x.Program).WriteElements(output);
            return output.ToString();
        }).ToList();

        // in the namespace of a mode, a name the code uses that is the name of a mode would be
        // the namespace of that mode
        var names = new HashSet<string>(CSharpNames.Identifiers(unqualified.ToString()), StringComparer.Ordinal);
        foreach (var text in elements)
            names.UnionWith(CSharpNames.Identifiers(text));
        names.UnionWith(runs.Select(x => $"Mode_{x.Mode.Name.Text}"));
        foreach (var (mode, _) in runs)
        {
            var name = mode.Name;
            if (CSharpNames.IsKeyword(name.Text))
                diagnostics.Error(DiagnosticCodes.ModeName, name,
                    $"The real mode `{name.Text}` can't have the name of a C# keyword: the classes of a mode are written into a namespace of its name.");
            else if (names.Contains(name.Text))
                diagnostics.Error(DiagnosticCodes.ModeName, name,
                    $"The real mode `{name.Text}` can't have this name: the generated code uses the name `{name.Text}`, and the classes of a mode are written into a namespace of its name.");
        }

        var result = new System.Text.StringBuilder();
        var banner = new Output();
        Emitter.WriteBanner(banner);
        result.Append(banner.ToString());
        if (options.Namespace is not null)
            result.Append("namespace ").Append(options.Namespace).Append("\n{\n");
        result.Append(modeClasses.ToString());
        if (options.Namespace is not null)
            result.Append("}\n\n");
        for (var i = 0; i < runs.Count; i++)
        {
            var @namespace = options.Namespace is null ? runs[i].Mode.Name.Text : $"{options.Namespace}.{runs[i].Mode.Name.Text}";
            result.Append("namespace ").Append(@namespace).Append("\n{\n");
            result.Append(elements[i]);
            result.Append("}\n");
            if (i < runs.Count - 1)
                result.Append('\n');
        }
        return result.ToString();
    }
}
