using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using W5Logic.GrammarGen;

namespace W5Logic.Tests;

/// <summary>
/// The C# the grammar generator writes for w5logic.grammar, as snapshots
/// (<c>Snapshots/Generated/*.g.cs.txt</c>; regenerate with <c>WW_GOLDEN_UPDATE=1</c>), so a
/// change of the grammar or the generator shows up as a reviewable diff of the parser.
/// </summary>
[TestClass]
public class GeneratedCodeTest
{
    private sealed class GrammarText(string path, string text) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private sealed class Options(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
    }

    /// <summary>The options of the AdditionalFiles item in W5Logic.Core.csproj.</summary>
    private sealed class OptionsProvider : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options([]);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new Options([]);

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => new Options(new()
        {
            ["build_metadata.AdditionalFiles.GrammarNamespace"] = "W5Logic.Parsing",
            ["build_metadata.AdditionalFiles.GrammarDiagnosticPrefix"] = "W5L",
        });
    }

    [TestMethod]
    public void GeneratedCode()
    {
        var grammar = Repo.Read("compiler/W5Logic.Core/w5logic.grammar").ReplaceLineEndings("\n");
        var driver = CSharpGeneratorDriver.Create(
            generators: [new GrammarGenerator().AsSourceGenerator()],
            additionalTexts: [new GrammarText("/w5logic.grammar", grammar)],
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
            optionsProvider: new OptionsProvider());
        var result = driver.RunGenerators(CSharpCompilation.Create("Snapshot")).GetRunResult();
        AreEqual(0, result.Diagnostics.Length, string.Join("\n", result.Diagnostics));
        var files = result.Results.Single().GeneratedSources;
        AreEqual(5, files.Length);
        foreach (var file in files)
        {
            // w5logic.<path hash>.Parser.g.cs -> Parser.g.cs
            var name = string.Join(".", file.HintName.Split('.')[2..]);
            Repo.Snapshot(Path.Combine(Repo.TestDirectory(), "Snapshots", "Generated", name + ".txt"), file.SourceText.ToString());
        }
    }
}
