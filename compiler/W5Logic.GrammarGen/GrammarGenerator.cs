using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace W5Logic.GrammarGen;

/// <summary>
/// An immutable array with value equality, so the incremental pipeline can cache its steps.
/// </summary>
internal readonly struct EquatableArray<T>(ImmutableArray<T> items) : IEquatable<EquatableArray<T>>, IEnumerable<T>
    where T : IEquatable<T>
{
    public ImmutableArray<T> Items => items.IsDefault ? [] : items;

    public bool Equals(EquatableArray<T> other) => Items.SequenceEqual(other.Items);

    public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

    public override int GetHashCode()
    {
        int hash = 17;
        foreach (var item in Items)
            hash = hash * 31 + item.GetHashCode();
        return hash;
    }

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)Items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>One grammar file with its settings (value equality).</summary>
internal sealed record GrammarInput(string Path, string Text, string Namespace, string Name, string DiagnosticPrefix = "SYN");

internal sealed record DiagnosticInfo(string Id, bool IsError, string Message, int Start, int Length, int StartLine, int StartColumn, int EndLine, int EndColumn);

internal sealed record GeneratedFile(string HintName, string Source);

/// <summary>The output for one grammar file (value equality).</summary>
internal sealed record GeneratorOutput(string Path, EquatableArray<DiagnosticInfo> Diagnostics, EquatableArray<GeneratedFile> Files);

/// <summary>
/// The Roslyn source generator: every <c>*.grammar</c> in <c>AdditionalFiles</c> becomes a lexer
/// (and later a parser and a syntax tree). Settings per file (item metadata, made visible with
/// <c>CompilerVisibleItemMetadata</c>): <c>GrammarNamespace</c> (default: the project's root
/// namespace), <c>GrammarName</c> (default: the file name) and <c>GrammarDiagnosticPrefix</c>
/// (the prefix of the parser's error codes, default <c>SYN</c>). The generated code needs a
/// reference to <c>W5Logic.Syntax</c>. Problems of the grammar are
/// reported at their place in the grammar file; with any error nothing is generated.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class GrammarGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var inputs = context.AdditionalTextsProvider
            .Where(file => file.Path.EndsWith(".grammar", StringComparison.OrdinalIgnoreCase))
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Select((pair, cancellation) =>
            {
                var (file, options) = pair;
                var text = file.GetText(cancellation)?.ToString() ?? "";
                var fileOptions = options.GetOptions(file);
                var fileName = Path.GetFileNameWithoutExtension(file.Path);
                var @namespace = fileOptions.TryGetValue("build_metadata.AdditionalFiles.GrammarNamespace", out var ns) && ns.Length > 0
                    ? ns
                    : options.GlobalOptions.TryGetValue("build_property.RootNamespace", out var root) && root.Length > 0 ? root : "Grammar";
                var name = fileOptions.TryGetValue("build_metadata.AdditionalFiles.GrammarName", out var n) && n.Length > 0 ? n : fileName;
                var prefix = fileOptions.TryGetValue("build_metadata.AdditionalFiles.GrammarDiagnosticPrefix", out var p) && p.Length > 0 ? p : "SYN";
                return new GrammarInput(file.Path, text, @namespace, name, prefix);
            });

        var outputs = inputs.Select((input, cancellation) => Run(input, cancellation));

        context.RegisterSourceOutput(outputs, (spc, output) =>
        {
            foreach (var diagnostic in output.Diagnostics)
                spc.ReportDiagnostic(ToRoslyn(output.Path, diagnostic));
            foreach (var file in output.Files)
                spc.AddSource(file.HintName, SourceText.From(file.Source, Encoding.UTF8));
        });
    }

    private static bool IsIdentifier(string text)
        => text.Length > 0 && (char.IsLetter(text[0]) || text[0] == '_') && text.All(c => char.IsLetterOrDigit(c) || c == '_');

    internal static GeneratorOutput Run(GrammarInput input, System.Threading.CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!input.Namespace.Split('.').All(IsIdentifier))
            return Failure(input, "GG0010", $"GrammarNamespace '{input.Namespace}' is not a valid namespace");
        GrammarResult result;
        try
        {
            result = GrammarCompiler.Compile(input.Text, input.Namespace, input.Name, cancellation, input.DiagnosticPrefix);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            return Failure(input, "GG9999", $"internal error of the grammar generator: {e.GetType().Name}: {e.Message}");
        }
        var lines = new LineMap(input.Text);
        var diagnostics = result.Diagnostics.Select(d =>
        {
            var (startLine, startColumn) = lines.Position(d.Span.Start);
            var (endLine, endColumn) = lines.Position(d.Span.End);
            return new DiagnosticInfo(d.Id, d.Severity == Severity.Error, d.Message, d.Span.Start, d.Span.Length,
                startLine, startColumn, endLine, endColumn);
        });
        // hint names: the grammar name made safe, plus a hash of the path, so two grammars with the
        // same name don't clash
        var prefix = new string([.. input.Name.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_')]);
        var hash = StableHash(input.Path).ToString("x8", System.Globalization.CultureInfo.InvariantCulture);
        return new GeneratorOutput(input.Path,
            new([.. diagnostics]),
            new([.. result.Sources.Select(x => new GeneratedFile($"{prefix}.{hash}.{x.HintName.Substring(input.Name.Length + 1)}", x.Source))]));
    }

    /// <summary>FNV-1a over the path (string.GetHashCode differs between processes).</summary>
    private static uint StableHash(string text)
    {
        uint hash = 2166136261;
        foreach (var c in text.Replace('\\', '/'))
            hash = (hash ^ c) * 16777619;
        return hash;
    }

    private static GeneratorOutput Failure(GrammarInput input, string id, string message)
        => new(input.Path, new([new DiagnosticInfo(id, true, message, 0, 0, 1, 1, 1, 1)]), new([]));

    private static readonly Dictionary<(string, bool), DiagnosticDescriptor> descriptors = [];

    private static DiagnosticDescriptor Descriptor(string id, bool isError)
    {
        lock (descriptors)
        {
            if (!descriptors.TryGetValue((id, isError), out var descriptor))
            {
                descriptor = new DiagnosticDescriptor(id, "Grammar problem", "{0}", "Grammar",
                    isError ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning, isEnabledByDefault: true);
                descriptors[(id, isError)] = descriptor;
            }
            return descriptor;
        }
    }

    private static Diagnostic ToRoslyn(string path, DiagnosticInfo info)
    {
        // Roslyn positions are 0-based
        var location = Location.Create(path, new Microsoft.CodeAnalysis.Text.TextSpan(info.Start, info.Length),
            new LinePositionSpan(new LinePosition(info.StartLine - 1, info.StartColumn - 1), new LinePosition(info.EndLine - 1, info.EndColumn - 1)));
        return Diagnostic.Create(Descriptor(info.Id, info.IsError), location, info.Message);
    }
}
