using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace W5Logic.SourceGenerator;

/// <summary>One <c>*.w5logic</c> file with its settings (value equality).</summary>
/// <param name="Text"><c>null</c> if the file can't be read</param>
/// <param name="Error">an unexpected error while reading the file</param>
internal sealed record LogicFile(string Path, string? Text, string Group, string Namespace, string? Error = null);

/// <summary>A parsed file of a mode group (value equality: path and text).</summary>
/// <param name="Source"><c>null</c> if the file can't be read or parsed</param>
/// <param name="Error">an unexpected error while reading or parsing the file</param>
internal sealed record ParsedFile(string Group, string Namespace, ParsedSource? Source, string Path, string? Error = null);

/// <summary>All files of one mode group, sorted by path.</summary>
/// <param name="HintName">the name of the generated file, unique among all groups</param>
/// <param name="Error">an unexpected error while grouping the files (then there are no files)</param>
internal sealed record GroupInput(string Group, string HintName, EquatableArray<ParsedFile> Files, string? Error = null);

/// <summary>A diagnostic with its place (1-based lines and columns; no path: no place).</summary>
internal sealed record DiagnosticInfo(
    string Id, bool IsError, string Message, string? Path,
    int Start, int Length, int StartLine, int StartColumn, int EndLine, int EndColumn);

/// <summary>The result for one mode group: the code (<c>null</c> on errors) and the diagnostics.</summary>
internal sealed record GroupOutput(string HintName, string? Code, EquatableArray<DiagnosticInfo> Diagnostics);

/// <summary>
/// Compiles the <c>*.w5logic</c> files in <c>AdditionalFiles</c>. The files of one mode group
/// (item metadata <c>ModeGroup</c>) are compiled together into <c>&lt;group&gt;.Logic.g.cs</c>:
/// the mode classes in the namespace of the item metadata <c>W5LogicNamespace</c> (default: the
/// property <c>W5LogicNamespace</c>, else <c>RootNamespace</c>), the other classes of each real
/// mode in <c>&lt;namespace&gt;.&lt;Mode&gt;</c>. The diagnostics are reported at their place
/// in the w5logic files; with any error the group adds no code. The code maps its statements to
/// the w5logic files with <c>#line</c> directives.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class LogicGenerator : IIncrementalGenerator
{
    /// <summary>The tracking names of the pipeline steps (for the tests of the caching).</summary>
    public const string FilesStep = "W5Logic.Files";
    public const string ParseStep = "W5Logic.Parse";
    public const string GroupsStep = "W5Logic.Groups";
    public const string CompileStep = "W5Logic.Compile";

    /// <summary>The diagnostic codes of the generator itself (the compiler uses W5L0xxx and W5L1xxx).</summary>
    internal const string SettingsError = "W5L2001";
    internal const string ReadError = "W5L2002";
    internal const string InternalError = "W5L2999";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var files = context.AdditionalTextsProvider
            .Where(file => file.Path.EndsWith(".w5logic", StringComparison.OrdinalIgnoreCase))
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Select((pair, cancellation) => ReadFile(pair.Left, pair.Right, cancellation))
            .WithTrackingName(FilesStep);

        // parsed once per file text; a change in one file doesn't parse the others again
        var parsed = files
            .Select((file, cancellation) => Parse(file, cancellation))
            .WithTrackingName(ParseStep);

        var groups = parsed
            .Collect()
            .SelectMany((all, cancellation) => Group(all, cancellation))
            .WithTrackingName(GroupsStep);

        var outputs = groups
            .Select((group, cancellation) => Compile(group, cancellation))
            .WithTrackingName(CompileStep);

        context.RegisterSourceOutput(outputs, (spc, output) =>
        {
            foreach (var diagnostic in output.Diagnostics)
                spc.ReportDiagnostic(ToRoslyn(diagnostic));
            if (output.Code is not null)
                spc.AddSource(output.HintName, SourceText.From(output.Code, Encoding.UTF8));
        });
    }

    private static LogicFile ReadFile(AdditionalText file, AnalyzerConfigOptionsProvider options, CancellationToken cancellation)
    {
        var group = "";
        var @namespace = "";
        try
        {
            var fileOptions = options.GetOptions(file);
            group = Value(fileOptions, "build_metadata.AdditionalFiles.ModeGroup") ?? "";
            @namespace = Value(fileOptions, "build_metadata.AdditionalFiles.W5LogicNamespace")
                ?? Value(options.GlobalOptions, "build_property.W5LogicNamespace")
                ?? Value(options.GlobalOptions, "build_property.RootNamespace")
                ?? "";
            var text = file.GetText(cancellation)?.ToString();
            return new LogicFile(file.Path, text, group, @namespace);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            return new LogicFile(file.Path, null, group, @namespace, Describe(e));
        }
    }

    private static string? Value(AnalyzerConfigOptions options, string key)
        => options.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    /// <summary>Parses one file; an unexpected error is kept in the result.</summary>
    /// <param name="parser">the parser (<see cref="Compilation.Parse"/>; another one in the tests)</param>
    internal static ParsedFile Parse(LogicFile file, CancellationToken cancellation, Func<string, string, ParsedSource>? parser = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (file.Text is null)
            return new ParsedFile(file.Group, file.Namespace, null, file.Path, file.Error);
        try
        {
            return new ParsedFile(file.Group, file.Namespace, (parser ?? Compilation.Parse)(file.Path, file.Text), file.Path);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            return new ParsedFile(file.Group, file.Namespace, null, file.Path, Describe(e));
        }
    }

    /// <summary>
    /// The files by mode group (ordinal), each sorted by path; an unexpected error gives one
    /// group with the error.
    /// </summary>
    internal static ImmutableArray<GroupInput> Group(ImmutableArray<ParsedFile> files, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        try
        {
            var groups = files
                .GroupBy(x => x.Group, StringComparer.Ordinal)
                .OrderBy(x => x.Key, StringComparer.Ordinal)
                .ToList();
            // Roslyn compares hint names without case: names that differ only in case get a hash
            var clashes = new HashSet<string>(groups
                .Select(x => HintName(x.Key))
                .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
                .Where(x => x.Count() > 1)
                .Select(x => x.Key), StringComparer.OrdinalIgnoreCase);
            return [.. groups.Select(group =>
            {
                var hintName = HintName(group.Key);
                return new GroupInput(group.Key, clashes.Contains(hintName) ? HintName(group.Key, withHash: true) : hintName,
                    new([.. group
                        .OrderBy(x => x.Path.Replace('\\', '/'), StringComparer.Ordinal)
                        .ThenBy(x => x.Path, StringComparer.Ordinal)]));
            })];
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            return [new GroupInput("", HintName(""), new([]), Describe(e))];
        }
    }

    private static string Describe(Exception e)
        => $"Internal error of the w5logic generator: {e.GetType().Name}: {e.Message}";

    internal static GroupOutput Compile(GroupInput group, CancellationToken cancellation)
    {
        var hintName = group.HintName;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (group.Error is not null)
                return new GroupOutput(hintName, null, new([Error(InternalError, group.Error)]));
            var diagnostics = new List<DiagnosticInfo>();
            foreach (var file in group.Files.Where(x => x.Source is null))
                diagnostics.Add(file.Error is null
                    ? new DiagnosticInfo(ReadError, true, "The w5logic file can't be read.", file.Path, 0, 0, 1, 1, 1, 1)
                    : new DiagnosticInfo(InternalError, true, file.Error, file.Path, 0, 0, 1, 1, 1, 1));

            var namespaces = group.Files.Select(x => x.Namespace).Distinct(StringComparer.Ordinal).ToList();
            if (namespaces.Count > 1)
                diagnostics.Add(Error(SettingsError,
                    $"The w5logic files of the mode group '{group.Group}' have different namespaces: {string.Join(", ", namespaces)}."));
            var @namespace = namespaces.FirstOrDefault() ?? "";
            if (@namespace.Length > 0 && !@namespace.Split('.').All(IsIdentifier))
                diagnostics.Add(Error(SettingsError, $"W5LogicNamespace '{@namespace}' is not a valid namespace."));
            if (diagnostics.Count > 0)
                return new GroupOutput(hintName, null, new([.. diagnostics]));

            var sources = group.Files.Select(x => x.Source!).ToList();
            var result = Compilation.Compile(sources, new CompileOptions
            {
                Namespace = @namespace.Length > 0 ? @namespace : null,
                LineDirectives = true,
            }, cancellation);

            var lines = new Dictionary<string, Syntax.LineMap>(StringComparer.Ordinal);
            foreach (var diagnostic in result.Diagnostics)
            {
                if (diagnostic.Path is null)
                {
                    diagnostics.Add(new DiagnosticInfo(diagnostic.Code, diagnostic.IsError, diagnostic.Message, null, 0, 0, 0, 0, 0, 0));
                    continue;
                }
                if (!lines.TryGetValue(diagnostic.Path, out var map))
                {
                    var text = sources.FirstOrDefault(x => x.Path == diagnostic.Path)?.Text ?? "";
                    lines[diagnostic.Path] = map = new Syntax.LineMap(text);
                }
                var (startLine, startColumn) = map.Position(diagnostic.Span.Start);
                var (endLine, endColumn) = map.Position(diagnostic.Span.End);
                diagnostics.Add(new DiagnosticInfo(diagnostic.Code, diagnostic.IsError, diagnostic.Message, diagnostic.Path,
                    diagnostic.Span.Start, diagnostic.Span.Length, startLine, startColumn, endLine, endColumn));
            }
            var code = result.HasErrors ? null : string.Concat(result.Code.Select(x => x.Text));
            return new GroupOutput(hintName, code, new([.. diagnostics]));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            return new GroupOutput(hintName, null, new([Error(InternalError, Describe(e))]));
        }
    }

    private static DiagnosticInfo Error(string id, string message)
        => new(id, true, message, null, 0, 0, 0, 0, 0, 0);

    private static bool IsIdentifier(string text)
        => text.Length > 0 && (char.IsLetter(text[0]) || text[0] == '_') && text.All(c => char.IsLetterOrDigit(c) || c == '_');

    /// <summary>
    /// <c>&lt;group&gt;.Logic.g.cs</c>; a group name with other characters than letters, digits,
    /// <c>_</c>, <c>-</c> and <c>.</c> is made safe and gets a hash of the name, so two groups
    /// never clash. <paramref name="withHash"/> adds the hash in any case (for names that differ
    /// only in case).
    /// </summary>
    internal static string HintName(string group, bool withHash = false)
    {
        if (group.Length == 0 && !withHash)
            return "Logic.g.cs";
        var safe = new string([.. group.Select(c => char.IsLetterOrDigit(c) && c < 128 || c is '_' or '-' or '.' ? c : '_')]);
        if (safe != group || withHash)
            safe += "." + StableHash(group).ToString("x8", System.Globalization.CultureInfo.InvariantCulture);
        return $"{safe}.Logic.g.cs";
    }

    /// <summary>FNV-1a (string.GetHashCode differs between processes).</summary>
    private static uint StableHash(string text)
    {
        uint hash = 2166136261;
        foreach (var c in text)
            hash = unchecked((hash ^ c) * 16777619);
        return hash;
    }

    private static Diagnostic ToRoslyn(DiagnosticInfo info)
    {
        var descriptor = new DiagnosticDescriptor(info.Id, "w5logic", "{0}", "W5Logic",
            info.IsError ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning, isEnabledByDefault: true);
        if (info.Path is null)
            return Diagnostic.Create(descriptor, Microsoft.CodeAnalysis.Location.None, info.Message);
        // Roslyn positions are 0-based
        var location = Microsoft.CodeAnalysis.Location.Create(info.Path, new TextSpan(info.Start, info.Length),
            new LinePositionSpan(
                new LinePosition(info.StartLine - 1, info.StartColumn - 1),
                new LinePosition(info.EndLine - 1, info.EndColumn - 1)));
        return Diagnostic.Create(descriptor, location, info.Message);
    }
}
