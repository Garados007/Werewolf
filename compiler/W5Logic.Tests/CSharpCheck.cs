using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace W5Logic.Tests;

/// <summary>
/// Compiles generated logic with Roslyn against Werewolf.Theme.Base, like a mode group project
/// does, but with every warning as an error: generated code must always compile.
/// </summary>
internal static class CSharpCheck
{
    /// <summary>The global usings of a project with <c>ImplicitUsings</c>.</summary>
    private const string ImplicitUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;
        """;

    private static readonly Lazy<ImmutableArray<MetadataReference>> References = new(() =>
    {
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        // the runtime library and its dependencies (OneOf, ...) next to the test assembly
        var theme = typeof(Werewolf.Theme.GameRoom).Assembly.Location;
        var local = Directory.EnumerateFiles(Path.GetDirectoryName(theme)!, "*.dll");
        return [.. platform.Concat(local)
            .DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Select(x => (MetadataReference)MetadataReference.CreateFromFile(x))];
    });

    /// <summary>The errors and warnings of the code, formatted; empty if it compiles cleanly.</summary>
    public static IReadOnlyList<string> Diagnostics(string code)
    {
        var options = new CSharpParseOptions(LanguageVersion.Latest);
        var compilation = CSharpCompilation.Create(
            "Logic",
            [
                CSharpSyntaxTree.ParseText(ImplicitUsings, options, "usings.cs"),
                CSharpSyntaxTree.ParseText(code, options, "Logic.cs"),
            ],
            References.Value,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable,
                generalDiagnosticOption: ReportDiagnostic.Error,
                warningLevel: 9999));
        return [.. compilation.GetDiagnostics()
            .Where(x => x.Severity >= DiagnosticSeverity.Warning || x.IsWarningAsError)
            .Select(x => x.ToString())];
    }

    /// <summary>Fails with the diagnostics and the code if the code doesn't compile cleanly.</summary>
    public static void Compiles(string code)
    {
        var diagnostics = Diagnostics(code);
        if (diagnostics.Count == 0)
            return;
        var lines = code.Split('\n');
        Fail(string.Join("\n", diagnostics) + "\n\n" + string.Join("\n", lines.Select((x, i) => $"{i + 1,5}: {x}")));
    }
}
