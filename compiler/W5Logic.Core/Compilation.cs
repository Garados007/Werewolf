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

    /// <summary>
    /// Create the docs of the functions, the element methods and the documented elements
    /// (Markdown). With several real modes the docs come from the run of the first real mode (in
    /// the order of the sources); an <c>#if</c> branch that only other modes take is not in them.
    /// </summary>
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

        // the whole group with both branches of every #if: the binder errors, the real modes and
        // the conditions of the #if
        var symbols = new List<Binding.Symbol>();
        var conditionals = new List<(Binding.BoundConditional Conditional, Binding.Symbol? Owner)>();
        var groupTemplates = new List<Binding.BoundTemplate>();
        foreach (var (file, tree) in trees)
            symbols.AddRange(Binding.Binder.BindFile(file, tree, diagnostics, groupTemplates, conditionals: conditionals));
        if (diagnostics.HasErrors)
            return null;
        // a redefinition is reported by the runs of the modes
        var group = new Binding.BoundProgram(symbols, new DiagnosticBag(), groupTemplates);
        foreach (var (conditional, _) in conditionals)
            Binding.ModeFacts.Check(group, conditional.Expression, diagnostics);
        var modes = group.Modes.Values.Where(x => !x.IsAbstract).ToList();
        if (diagnostics.HasErrors)
            return null;
        // the runs of the modes bind only the branches they take
        Binding.ModeBranches.Check(group, conditionals, modes, diagnostics);
        if (diagnostics.HasErrors)
            return null;
        cancellation.ThrowIfCancellationRequested();

        // the code is written without EmitCode as well (and thrown away): an error while writing
        // fails an info-only run too
        if (modes.Count == 0)
        {
            var single = RunMode(trees, Binding.ModeFacts.None, options, diagnostics, docs, cancellation);
            if (single is null)
                return null;
            var output = new Output(options.LineDirectives);
            new Emitter(single.Value.Program).Write(options.Namespace, output);
            if (options.EmitCode)
                code.Add(new GeneratedFile(CodeFileName, output.ToString()));
            return single.Value.Info;
        }

        // one complete run per real mode: the #if are resolved for the mode, then its code is
        // checked and written into its own namespace
        var runs = new List<(Binding.ModeSymbol Mode, Binding.BoundProgram Program, LogicTools.Info Info)>();
        var found = new Dictionary<LogicDiagnostic, List<string>>();
        foreach (var mode in modes)
        {
            var bag = new DiagnosticBag();
            var run = RunMode(trees, Binding.ModeFacts.Of(group, mode), options, bag, runs.Count == 0 ? docs : null, cancellation);
            foreach (var diagnostic in bag.Items)
            {
                if (!found.TryGetValue(diagnostic, out var list))
                    found.Add(diagnostic, list = []);
                list.Add(mode.Name.Text);
            }
            if (run is not null)
                runs.Add((run.Value.Program.Modes[mode.Name.Text], run.Value.Program, run.Value.Info));
        }
        // a diagnostic of only some of the modes names them
        foreach (var (diagnostic, names) in found.Where(x => !diagnostics.Contains(x.Key)))
            diagnostics.Add(names.Count == modes.Count ? diagnostic : diagnostic with
            {
                Message = $"{diagnostic.Message} (in the real mode{(names.Count > 1 ? "s" : "")} {string.Join(", ", names.Select(x => $"`{x}`"))})",
            });
        if (diagnostics.HasErrors)
            return null;

        // the code and the info of a mode have the same elements
        var usages = runs.Select(x => ModeUsage.Of(x.Program, x.Mode)).ToList();
        var text = WriteModes(options, [.. runs.Select((x, i) => (x.Mode, x.Program, usages[i]))], diagnostics);
        if (diagnostics.HasErrors)
            return null;
        if (options.EmitCode)
            code.Add(new GeneratedFile(CodeFileName, text));
        var info = InfoBuilder.Union([.. runs.Select(x => x.Info)]);
        for (var i = 0; i < runs.Count; i++)
            info.RealModes.Add(runs[i].Mode.Name.Text, InfoBuilder.Usage(usages[i], runs[i].Info, runs[i].Mode));
        return info;
    }

    /// <summary>
    /// Binds the sources for one real mode (<paramref name="facts"/>), expands the templates and
    /// checks the code; <c>null</c> on errors. Writes the docs if <paramref name="docs"/> is given.
    /// </summary>
    private static (Binding.BoundProgram Program, LogicTools.Info Info)? RunMode(
        List<(SourceFile file, Syntax.SyntaxTree tree)> trees,
        Binding.ModeFacts facts,
        CompileOptions options,
        DiagnosticBag diagnostics,
        List<GeneratedFile>? docs,
        CancellationToken cancellation)
    {
        var symbols = new List<Binding.Symbol>();
        var templates = new List<Binding.BoundTemplate>();
        var invariants = new List<Binding.BoundInvariant>();
        foreach (var (file, tree) in trees)
            symbols.AddRange(Binding.Binder.BindFile(file, tree, diagnostics, templates, facts, invariants: invariants));
        if (diagnostics.HasErrors)
            return null;
        cancellation.ThrowIfCancellationRequested();

        var program = new Binding.BoundProgram(symbols, diagnostics, templates, invariants)
        {
            SourceRoot = SourceRoot(trees.Select(x => x.file.Path)),
            RealMode = facts.Name,
        };
        // the calls of the template functions are replaced by their bodies before the types are
        // checked; an error in a template or a call stops here like an error of the binder
        var count = diagnostics.Items.Count;
        Binding.TemplateExpander.Expand(program);
        if (diagnostics.Items.Skip(count).Any(x => x.IsError))
            return null;
        cancellation.ThrowIfCancellationRequested();
        DocWriter.Check(program);
        var writeDocs = options.WriteDocs && docs is not null;
        if (writeDocs)
        {
            var functions = new Output();
            Functions.Registry.WriteDoc(functions);
            docs!.Add(new GeneratedFile("Functions.md", functions.ToString()));
        }
        var methods = writeDocs ? new Output() : null;
        _ = new Validator(program, methods).Validate();
        if (methods is not null)
            docs!.Add(new GeneratedFile("Node-Methods.md", methods.ToString()));
        // the engine creates a new role by the mode's list of roles
        if (!diagnostics.HasErrors && facts.Name is { } realMode && program.Modes.TryGetValue(realMode, out var modeSymbol))
        {
            var roles = new HashSet<string>(Binding.SymbolExtensions.Merged(modeSymbol).Characters.Select(x => x.Text), StringComparer.Ordinal);
            foreach (var (_, role, name) in ModeUsage.Of(program, modeSymbol).RoleChanges)
                if (!roles.Contains(name))
                    diagnostics.Error(DiagnosticCodes.Call, role,
                        $"`change_role` gives the role `{name}`, which the mode doesn't list (`character {{ ... }}`): the game can't create it.");
        }
        // after the checks: they resolve the inheritance
        if (writeDocs)
            docs!.Add(new GeneratedFile(DocWriter.FileName, DocWriter.Write(program)));
        if (diagnostics.HasErrors)
            return null;
        cancellation.ThrowIfCancellationRequested();

        return (program, InfoBuilder.Build(program));
    }

    /// <summary>
    /// The folder all paths have in common, with <c>/</c> separators and a final <c>/</c>; empty
    /// if there is none.
    /// </summary>
    internal static string SourceRoot(IEnumerable<string> paths)
    {
        List<string>? common = null;
        foreach (var path in paths)
        {
            // the folders of the path, without the file name
            var parts = path.Replace('\\', '/').Split('/');
            var folders = parts.Take(parts.Length - 1).ToList();
            if (common is null)
            {
                common = folders;
                continue;
            }
            var length = 0;
            while (length < common.Count && length < folders.Count && common[length] == folders[length])
                length++;
            common.RemoveRange(length, common.Count - length);
        }
        return common is null || common.Count == 0 ? "" : string.Join("/", common) + "/";
    }

    /// <summary>
    /// The code of the real modes: the mode classes in the namespace of the group, the classes of
    /// the elements each mode uses (<see cref="ModeUsage"/>) in the namespace
    /// <c>&lt;group namespace&gt;.&lt;Mode&gt;</c>. A mode whose name can't be such a namespace is
    /// reported (<see cref="DiagnosticCodes.ModeName"/>).
    /// </summary>
    private static string WriteModes(
        CompileOptions options,
        List<(Binding.ModeSymbol Mode, Binding.BoundProgram Program, ModeUsage Usage)> runs,
        DiagnosticBag diagnostics)
    {
        var modeClasses = new Output(options.LineDirectives);
        var unqualified = new Output();
        foreach (var (mode, program, usage) in runs)
        {
            // fully qualified: a member, parameter or local of the mode class can have the name
            // of a mode
            var qualifier = options.Namespace is null
                ? $"global::{mode.Name.Text}."
                : $"global::{options.Namespace}.{mode.Name.Text}.";
            new Emitter(program, usage).WriteMode(modeClasses, mode, qualifier);
            new Emitter(program, usage).WriteMode(unqualified, mode, "");
        }
        var elements = runs.Select(x =>
        {
            var output = new Output(options.LineDirectives);
            new Emitter(x.Program, x.Usage).WriteElements(output);
            return output.ToString();
        }).ToList();

        // in the namespace of a mode, a name the code uses that is the name of a mode would be
        // the namespace of that mode
        var names = new HashSet<string>(CSharpNames.Identifiers(unqualified.ToString()), StringComparer.Ordinal);
        foreach (var text in elements)
            names.UnionWith(CSharpNames.Identifiers(text));
        names.UnionWith(runs.Select(x => $"Mode_{x.Mode.Name.Text}"));
        foreach (var (mode, _, _) in runs)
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
