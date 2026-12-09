using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace W5Logic.GrammarGen.Tests;

/// <summary>
/// Runs the source generator the way the compiler does and checks its output.
/// </summary>
[TestClass]
public class GeneratorTest
{
    private sealed class GrammarText(string path, string text) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private sealed class Options(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
            => values.TryGetValue(key, out value!);
    }

    private sealed class OptionsProvider(Dictionary<string, string> global) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(global);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new Options([]);

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => new Options([]);
    }

    private static CSharpCompilation EmptyCompilation()
        => CSharpCompilation.Create("Test",
            // the generated code needs the runtime of the syntax tree
            references: AppDomain.CurrentDomain.GetAssemblies().Append(typeof(W5Logic.Syntax.ParserBase).Assembly).Distinct()
                .Where(x => !x.IsDynamic && x.Location.Length > 0)
                .Select(x => MetadataReference.CreateFromFile(x.Location)),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    private static CSharpGeneratorDriver Driver(string grammar, string path = "/src/test.grammar")
        => CSharpGeneratorDriver.Create(
            generators: [new GrammarGenerator().AsSourceGenerator()],
            additionalTexts: [new GrammarText(path, grammar)],
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
            optionsProvider: new OptionsProvider(new() { ["build_property.RootNamespace"] = "Test.Lang" }),
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

    internal static (Compilation compilation, ImmutableArray<Diagnostic> diagnostics, GeneratorDriverRunResult result) Run(string grammar)
    {
        var driver = Driver(grammar).RunGeneratorsAndUpdateCompilation(EmptyCompilation(), out var compilation, out var diagnostics);
        return (compilation, diagnostics, driver.GetRunResult());
    }

    [TestMethod]
    public void GeneratesCompilableLexer()
    {
        var (compilation, diagnostics, result) = Run(AutomatonTest.Language);
        AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics));
        AreEqual("Docs.g.cs Lexer.g.cs Parser.g.cs SyntaxKind.g.cs Tree.g.cs",
            string.Join(" ", result.GeneratedTrees.Select(x => string.Join(".", Path.GetFileName(x.FilePath).Split('.')[2..])).Order()));
        IsTrue(result.GeneratedTrees.All(x => Path.GetFileName(x.FilePath).StartsWith("test.", StringComparison.Ordinal)));
        var errors = compilation.GetDiagnostics().Where(x => x.Severity >= DiagnosticSeverity.Warning).ToList();
        AreEqual(0, errors.Count, string.Join("\n", errors));
    }

    [TestMethod]
    public void EmittedLexerAgreesWithTheAutomaton()
    {
        foreach (var grammar in new[]
        {
            AutomatonTest.Language,
            "token A = ('ab' | 'a' 'b'+ | 'abc');\ntoken B = 'a' [a-c]*;\nFile = (A | B)*;",
            "token N = [0-9]+ ('.' [0-9]+)?;\ntoken D = '.';\ntoken R = [0-9]+ '..';\nFile = (N | D | R)*;",
            "trivia C = '<!' .*? '!>' | '<' .*? '>';\ntoken X = [a-z<>!]+;\nFile = X*;",
        })
        {
            var (compilation, _, _) = Run(grammar);
            using var stream = new MemoryStream();
            var emit = compilation.Emit(stream);
            IsTrue(emit.Success, string.Join("\n", emit.Diagnostics));
            var assembly = Assembly.Load(stream.ToArray());
            var next = assembly.GetType("Test.Lang.Lexer")!.GetMethod("Next")!;
            var (automaton, _) = AutomatonTest.Build(grammar);
            var random = new Random(7);
            var alphabet = "ab0129.<>!/*\"\\ \nxyzc€if=";
            for (int run = 0; run < 3000; run++)
            {
                var input = new string([.. Enumerable.Range(0, random.Next(1, 14)).Select(_ => alphabet[random.Next(alphabet.Length)])]);
                for (int pos = 0; pos < input.Length; pos++)
                {
                    var (token, length) = automaton.Dfa.Match(input, pos);
                    var emitted = (ITuple)next.Invoke(null, [input, pos])!;
                    var kind = emitted[0]!.ToString();
                    var expected = token < 0 ? "BadToken" : automaton.Tokens[token].Name;
                    AreEqual($"{expected} {length}", $"{kind} {emitted[1]}", $"{grammar}\ninput {input} at {pos}");
                }
            }
        }
    }

    [TestMethod]
    public void ErrorsAreReportedInTheGrammarFileAndNothingIsGenerated()
    {
        var (_, diagnostics, result) = Run("token A = 'a';\nkeyword x;\nFile = A 'x' 'y';\n");
        AreEqual(0, result.GeneratedTrees.Length);
        var error = diagnostics.Single(x => x.Severity == DiagnosticSeverity.Error);
        AreEqual("GG0107", error.Id);
        AreEqual("/src/test.grammar", error.Location.GetLineSpan().Path);
        AreEqual(new LinePosition(2, 13), error.Location.GetLineSpan().StartLinePosition);
        AreEqual(1, diagnostics.Length);
    }

    [TestMethod]
    public void UnchangedGrammarIsCached()
    {
        var driver = Driver(AutomatonTest.Language).RunGenerators(EmptyCompilation());
        // a change of the C# code doesn't run the generator again
        driver = driver.RunGenerators(EmptyCompilation().AddSyntaxTrees(CSharpSyntaxTree.ParseText("class X { }")));
        var steps = driver.GetRunResult().Results[0].TrackedOutputSteps.SelectMany(x => x.Value).SelectMany(x => x.Outputs);
        IsTrue(steps.All(x => x.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged),
            string.Join(", ", steps.Select(x => x.Reason)));
    }

    private static IEnumerable<IncrementalStepRunReason> OutputReasons(GeneratorDriver driver)
        => driver.GetRunResult().Results[0].TrackedOutputSteps.SelectMany(x => x.Value).SelectMany(x => x.Outputs).Select(x => x.Reason);

    [TestMethod]
    public void SameGrammarTextInANewFileObjectIsCached()
    {
        var grammar = new GrammarText("/src/test.grammar", AutomatonTest.Language);
        var driver = CSharpGeneratorDriver.Create(
            generators: [new GrammarGenerator().AsSourceGenerator()],
            additionalTexts: [grammar],
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
            optionsProvider: new OptionsProvider(new() { ["build_property.RootNamespace"] = "Test.Lang" }),
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true))
            .RunGenerators(EmptyCompilation());
        var same = new GrammarText("/src/test.grammar", AutomatonTest.Language);
        driver = driver.ReplaceAdditionalText(grammar, same).RunGenerators(EmptyCompilation());
        IsTrue(OutputReasons(driver).All(x => x is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged),
            string.Join(", ", OutputReasons(driver)));
        driver = driver.ReplaceAdditionalText(same, new GrammarText("/src/test.grammar", AutomatonTest.Language + "\ntoken Extra = '§';"))
            .RunGenerators(EmptyCompilation());
        IsTrue(OutputReasons(driver).Any(x => x == IncrementalStepRunReason.Modified), string.Join(", ", OutputReasons(driver)));
    }

    [TestMethod]
    public void OutputIsDeterministic()
    {
        var first = Run(AutomatonTest.Language).result.GeneratedTrees.Select(x => x.ToString()).ToList();
        for (int i = 0; i < 3; i++)
            CollectionAssert.AreEqual(first, Run(AutomatonTest.Language).result.GeneratedTrees.Select(x => x.ToString()).ToList());
    }

    /// <summary>
    /// The generated lexer of the test language, so changes of the emitter show up in a review.
    /// Regenerate with <c>WW_GOLDEN_UPDATE=1</c>.
    /// </summary>
    [TestMethod]
    public void LexerSnapshot()
    {
        var lexer = Run(AutomatonTest.Language).result.GeneratedTrees.Single(x => x.FilePath.EndsWith("Lexer.g.cs")).ToString();
        var path = Path.Combine(SnapshotDirectory(), "Language.Lexer.g.cs.txt");
        if (Environment.GetEnvironmentVariable("WW_GOLDEN_UPDATE") == "1")
        {
            File.WriteAllText(path, lexer);
            Inconclusive("snapshot written");
        }
        IsTrue(File.Exists(path), $"{path} is missing; create it with WW_GOLDEN_UPDATE=1");
        AreEqual(File.ReadAllText(path).ReplaceLineEndings("\n"), lexer);
    }

    private static string SnapshotDirectory([CallerFilePath] string file = "")
        => Path.Combine(Path.GetDirectoryName(file)!, "Snapshots");

    /// <summary>
    /// Grammars that once produced C# with errors or warnings (found by a review): a literal with
    /// a line break character, a class of all characters, no delimited token at all.
    /// </summary>
    [TestMethod]
    [DataRow("token A = 'a';\nF = A;")]
    [DataRow("token Any = .;\nF = Any;")]
    [DataRow("token Ls = '\\u2028';\ntoken Nl = '\\n';\nF = Ls Nl;")]
    public void GeneratedCodeHasNoWarnings(string grammar)
    {
        var (compilation, diagnostics, result) = Run(grammar);
        AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics));
        AreEqual(5, result.GeneratedTrees.Length);
        var problems = compilation.GetDiagnostics().Where(x => x.Severity >= DiagnosticSeverity.Warning).ToList();
        AreEqual(0, problems.Count, string.Join(" | ", problems));
    }

    [TestMethod]
    public void InvalidNamespaceIsReported()
    {
        var driver = CSharpGeneratorDriver.Create(
            generators: [new GrammarGenerator().AsSourceGenerator()],
            additionalTexts: [new GrammarText("/src/test.grammar", "token A = 'a';\nF = A;")],
            optionsProvider: new OptionsProvider(new() { ["build_property.RootNamespace"] = "Not a namespace" }))
            .RunGeneratorsAndUpdateCompilation(EmptyCompilation(), out _, out var diagnostics);
        AreEqual("GG0010", diagnostics.Single().Id);
        AreEqual(0, driver.GetRunResult().GeneratedTrees.Length);
    }

    /// <summary>
    /// The generated parser and tree of the sample language, so changes of the emitters show
    /// up in a review. Regenerate with <c>WW_GOLDEN_UPDATE=1</c>.
    /// </summary>
    [TestMethod]
    [DataRow("Parser.g.cs")]
    [DataRow("Tree.g.cs")]
    public void SampleSnapshot(string file)
    {
        var grammar = File.ReadAllText(Path.Combine(SnapshotDirectory(), "..", "..", "W5Logic.GrammarGen.Sample", "sample.grammar"));
        var source = Run(grammar).result.GeneratedTrees.Single(x => x.FilePath.EndsWith(file, StringComparison.Ordinal)).ToString();
        var path = Path.Combine(SnapshotDirectory(), $"Sample.{file}.txt");
        if (Environment.GetEnvironmentVariable("WW_GOLDEN_UPDATE") == "1")
        {
            File.WriteAllText(path, source);
            Inconclusive("snapshot written");
        }
        IsTrue(File.Exists(path), $"{path} is missing; create it with WW_GOLDEN_UPDATE=1");
        AreEqual(File.ReadAllText(path).ReplaceLineEndings("\n"), source);
    }
}
