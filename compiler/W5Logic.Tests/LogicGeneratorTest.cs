using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using W5Logic.SourceGenerator;
using RoslynCompilation = Microsoft.CodeAnalysis.Compilation;
using RoslynSeverity = Microsoft.CodeAnalysis.DiagnosticSeverity;

namespace W5Logic.Tests;

/// <summary>
/// The source generator <see cref="LogicGenerator"/> in a <see cref="CSharpGeneratorDriver"/>:
/// the same code as the CLI (apart from the <c>#line</c> directives), diagnostics in the w5logic
/// files, no code on errors, cached steps and a deterministic output.
/// </summary>
[TestClass]
public partial class LogicGeneratorTest
{
    private const string Phase = """
        phase P {
            func start { true }
            func next { phase P }
            func background { "b" }
            func theme { "#000000" }
        }

        """;

    private sealed class LogicText(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private sealed class Options(IReadOnlyDictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
            => values.TryGetValue(key, out value!);
    }

    /// <summary>Item metadata per file path (ModeGroup, W5LogicNamespace) and global properties.</summary>
    private sealed class OptionsProvider(
        Dictionary<string, string> global,
        Dictionary<string, (string Group, string? Namespace)> files) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(global);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new Options(new Dictionary<string, string>());

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile)
        {
            var values = new Dictionary<string, string>();
            if (files.TryGetValue(textFile.Path, out var file))
            {
                values["build_metadata.AdditionalFiles.ModeGroup"] = file.Group;
                if (file.Namespace is not null)
                    values["build_metadata.AdditionalFiles.W5LogicNamespace"] = file.Namespace;
            }
            return new Options(values);
        }
    }

    private sealed record Input(string Path, string Text, string Group, string? Namespace = null);

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "w5logic-generator");

    private static string AbsolutePath(params string[] parts) => Path.Combine([Root, .. parts]);

    private static CSharpCompilation EmptyCompilation()
        => CSharpCompilation.Create("Test", options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private static CSharpGeneratorDriver Driver(IEnumerable<Input> inputs, string rootNamespace = "Root")
        => Driver(inputs, [.. inputs.Select(x => (AdditionalText)new LogicText(x.Path, x.Text))], rootNamespace);

    private static CSharpGeneratorDriver Driver(IEnumerable<Input> inputs, ImmutableArray<AdditionalText> texts, string rootNamespace = "Root")
    {
        var list = inputs.ToList();
        return CSharpGeneratorDriver.Create(
            generators: [new LogicGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
            optionsProvider: new OptionsProvider(
                new() { ["build_property.RootNamespace"] = rootNamespace },
                list.ToDictionary(x => x.Path, x => (x.Group, x.Namespace))),
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
    }

    private static GeneratorDriverRunResult Run(IEnumerable<Input> inputs, string rootNamespace = "Root")
        => Driver(inputs, rootNamespace).RunGenerators(EmptyCompilation()).GetRunResult();

    private static string WithoutLineDirectives(string code)
        => string.Concat(code.Split('\n').Select((line, i) => i == 0 ? line : "\n" + line)
            .Where(x => !x.TrimStart('\n').StartsWith("#line ", StringComparison.Ordinal)));

    /// <summary>The mode group and the fixtures of <see cref="GoldenTest.Cases"/>.</summary>
    public static IEnumerable<object[]> Cases => GoldenTest.Cases;

    [TestMethod]
    [DynamicData(nameof(Cases))]
    public void GeneratesTheCodeOfTheCli(string name, string source, string @namespace)
    {
        var directory = Path.Combine(Repo.Root(), source);
        var inputs = Directory.EnumerateFiles(directory, "*.w5logic", SearchOption.AllDirectories)
            .Select(path => new Input(path, File.ReadAllText(path), name, @namespace))
            .ToList();

        var result = Run(inputs);

        AreEqual(0, result.Diagnostics.Length, string.Join("\n", result.Diagnostics));
        var tree = result.GeneratedTrees.Single();
        AreEqual($"{name}.Logic.g.cs", Path.GetFileName(tree.FilePath));
        var code = tree.GetText().ToString();

        var temp = Directory.CreateTempSubdirectory("ww-generator-");
        try
        {
            var file = Path.Combine(temp.FullName, "Logic.cs");
            using var errors = new StringWriter();
            AreEqual(0, Cli.Program.Run(["-s", directory, "-n", @namespace, "--emit-file", file], errors), errors.ToString());
            var cli = File.ReadAllText(file);
            AreEqual(cli, WithoutLineDirectives(code));
        }
        finally
        {
            temp.Delete(recursive: true);
        }

        // every statement is mapped to its absolute source path; the mapping ends after each block
        var directives = code.Split('\n').Where(x => x.StartsWith("#line ", StringComparison.Ordinal)).ToList();
        // (a fixture without code blocks has none)
        AreEqual(code.Contains("// pre:"), directives.Count > 0);
        IsTrue(directives.Where(x => x != "#line default")
            .All(x => inputs.Any(input => x.EndsWith($" \"{input.Path}\"", StringComparison.Ordinal))),
            string.Join("\n", directives.Take(5)));
        CheckLineMapping(tree);
    }

    [GeneratedRegex(@"^#line \((?<startLine>\d+),\d+\)-\((?<endLine>\d+),\d+\) \d+ ""(?<path>[^""]+)""$")]
    private static partial Regex SpanDirective();

    /// <summary>
    /// With the line mapping of Roslyn: every line of code right after a span directive maps into
    /// the lines of that span (also the continuation lines of a multi-line statement and the lines
    /// after an inner block), and every other line of code (members, braces of the generated
    /// classes) is not mapped, so each mapped region is closed by <c>#line default</c>.
    /// </summary>
    private static void CheckLineMapping(SyntaxTree tree)
    {
        var text = tree.GetText();
        var mappedLines = 0;
        for (int i = 0; i < text.Lines.Count; i++)
        {
            var line = text.Lines[i];
            var content = line.ToString();
            var trimmed = content.TrimStart();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                continue;
            var start = line.Start + content.Length - trimmed.Length;
            var mapped = tree.GetMappedLineSpan(new TextSpan(start, line.End - start));
            var directive = i > 0 ? SpanDirective().Match(text.Lines[i - 1].ToString()) : Match.Empty;
            if (!directive.Success)
            {
                IsFalse(mapped.HasMappedPath, $"line {i + 1} is mapped to {mapped}: {content}");
                continue;
            }
            mappedLines++;
            IsTrue(mapped.HasMappedPath, $"line {i + 1}: {content}");
            AreEqual(directive.Groups["path"].Value, mapped.Path, $"line {i + 1}");
            var sourceLine = mapped.StartLinePosition.Line + 1;
            IsTrue(sourceLine >= int.Parse(directive.Groups["startLine"].Value, CultureInfo.InvariantCulture)
                && sourceLine <= int.Parse(directive.Groups["endLine"].Value, CultureInfo.InvariantCulture),
                $"line {i + 1} maps to line {sourceLine}, outside of its statement: {content}");
        }
        AreEqual(text.ToString().Contains("// pre:", StringComparison.Ordinal), mappedLines > 0);
    }

    [TestMethod]
    public void EveryLineOfAStatementMapsIntoTheStatement()
    {
        // a statement over several generated lines (pipe with a lambda) with a nested block,
        // followed by more functions
        const string source = """
            phase P {
                func start {
                    if empty(@character | filter($x,
                        !enabled($x))) {
                        notify Many;
                        true
                    } else {
                        false
                    }
                }
                func next { phase P }
                func background { "b" }
                func theme { "#000000" }
            }

            """;
        var path = AbsolutePath("mapping.w5logic");
        var result = Run([new Input(path, source, "g")]);
        AreEqual(0, result.Diagnostics.Length, string.Join("\n", result.Diagnostics));
        var tree = result.GeneratedTrees.Single();
        var code = tree.GetText().ToString();
        StringAssert.Contains(code, "#line (3,9)-(9,10) ");
        StringAssert.Contains(code, "#line (5,13)-(5,");
        CheckLineMapping(tree);
        // the lambda of the filter maps into the `if` statement (lines 3 to 9)
        var lambdas = tree.GetRoot().DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.LambdaExpressionSyntax>()
            .Select(x => x.GetLocation().GetMappedLineSpan())
            .ToList();
        IsTrue(lambdas.Count > 0, code);
        IsTrue(lambdas.All(x => x.Path == path && x.StartLinePosition.Line + 1 is >= 3 and <= 9),
            string.Join("\n", lambdas));
    }

    [TestMethod]
    public void TheStatementsOfAnInlinedTemplateMapToTheTemplate()
    {
        const string caller = """
            character C {
                func create {
                    if #twice(1) == 4 {
                        #mark($this);
                    }
                }
            }
            label L { target { character } }

            """;
        const string templates = """
            template func twice($x) {
                let $y = $x * 2;
                $y + $y
            }
            template func mark($c) { add($c, label L); }

            """;
        var callerPath = AbsolutePath("caller.w5logic");
        var templatePath = AbsolutePath("templates.w5logic");
        var result = Run([new Input(callerPath, Phase + caller, "g"), new Input(templatePath, templates, "g")]);
        AreEqual(0, result.Diagnostics.Length, string.Join("\n", result.Diagnostics));
        var tree = result.GeneratedTrees.Single();
        var code = tree.GetText().ToString();
        // the `if` at the call, the statements of the body in the template (lines 2 and 3), the
        // call as a statement at the expression of its body (line 5)
        StringAssert.Contains(code, $"#line (9,9)-(11,10) 9 \"{callerPath}\"");
        StringAssert.Contains(code, $"#line (2,5)-(2,21) 13 \"{templatePath}\"");
        StringAssert.Contains(code, $"#line (3,5)-(3,12) 13 \"{templatePath}\"");
        StringAssert.Contains(code, $"#line (5,26)-(5,42) 13 \"{templatePath}\"");
        CheckLineMapping(tree);
    }

    [TestMethod]
    public void TheLineDirectivesCompile()
    {
        var path = AbsolutePath("a.w5logic");
        var result = Driver([new Input(path, Phase, "g")])
            .RunGeneratorsAndUpdateCompilation(EmptyCompilation(), out var compilation, out _)
            .GetRunResult();
        var tree = result.GeneratedTrees.Single();
        // without the references of Werewolf.Theme.Base only binding errors remain, no
        // errors of the directives (CS1576-CS1578, CS8938, CS8939)
        var syntax = tree.GetDiagnostics().ToList();
        AreEqual(0, syntax.Count, string.Join("\n", syntax));
        IsTrue(compilation.SyntaxTrees.Contains(tree));
        // `true` in `func start { true }` maps to line 2 (0-based: 1) of the w5logic file
        var start = tree.GetRoot().DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ReturnStatementSyntax>()
            .Select(x => x.GetLocation().GetMappedLineSpan())
            .First(x => x.Path == path && x.StartLinePosition.Line == 1);
        AreEqual(path, start.Path);
    }

    [TestMethod]
    public void ReportsTheErrorsInTheLogicFilesAndAddsNoCode()
    {
        var syntax = AbsolutePath("syntax", "a.w5logic");
        var semantic = AbsolutePath("semantic", "a.w5logic");
        var valid = AbsolutePath("valid", "a.w5logic");
        var result = Run([
            new Input(syntax, "phase P {\n  bad bad\n}\ncharacter {\n", "syntax"),
            new Input(semantic, Phase.Replace("func start { true }", "func start { phase Q == phase P }"), "semantic"),
            new Input(valid, Phase, "valid"),
        ]);

        // only the valid group has code
        AreEqual("valid.Logic.g.cs",
            string.Join(" ", result.GeneratedTrees.Select(x => Path.GetFileName(x.FilePath))));

        var errors = result.Diagnostics;
        IsTrue(errors.All(x => x.Severity == RoslynSeverity.Error), string.Join("\n", errors));
        IsTrue(errors.All(x => x.Id.StartsWith("W5L", StringComparison.Ordinal) && x.Id.Length == 7), string.Join("\n", errors));

        // all syntax errors of the file are listed, at their place in the file
        var syntaxErrors = errors.Where(x => x.Location.GetLineSpan().Path == syntax).ToList();
        IsTrue(syntaxErrors.Count >= 2, string.Join("\n", errors));
        IsTrue(syntaxErrors.All(x => x.Id.StartsWith("W5L0", StringComparison.Ordinal)));
        IsTrue(syntaxErrors.All(x => x.Location.IsInSource == false && x.Location.Kind == LocationKind.ExternalFile));
        AreEqual(1, syntaxErrors.Min(x => x.Location.GetLineSpan().StartLinePosition.Line), string.Join("\n", errors));

        var semanticError = errors.Single(x => x.Location.GetLineSpan().Path == semantic && x.Id == "W5L1105");
        AreEqual("W5L1105", semanticError.Id);
        var span = semanticError.Location.GetLineSpan();
        // 0-based: line 2, column 24 of the w5logic file
        AreEqual(new LinePosition(1, 23), span.StartLinePosition);
        StringAssert.Contains(semanticError.GetMessage(System.Globalization.CultureInfo.InvariantCulture), "Phase Q not found");
        var text = Phase.Replace("func start { true }", "func start { phase Q == phase P }");
        AreEqual("Q", text.Substring(semanticError.Location.SourceSpan.Start, semanticError.Location.SourceSpan.Length));
    }

    [TestMethod]
    public void ReportsWarningsAndStillAddsTheCode()
    {
        var path = AbsolutePath("a.w5logic");
        var result = Run([new Input(path, Phase.Replace("func start { true }", "func start { let $x = 1; true }"), "g")]);
        IsTrue(result.Diagnostics.Length > 0);
        IsTrue(result.Diagnostics.All(x => x.Severity == RoslynSeverity.Warning), string.Join("\n", result.Diagnostics));
        AreEqual(1, result.GeneratedTrees.Length);
    }

    [TestMethod]
    public void DifferentNamespacesInAGroupAreAnError()
    {
        var result = Run([
            new Input(AbsolutePath("a.w5logic"), Phase, "g", "A"),
            new Input(AbsolutePath("b.w5logic"), "character C { }\n", "g", "B"),
        ]);
        AreEqual("W5L2001", result.Diagnostics.Single().Id);
        AreEqual(0, result.GeneratedTrees.Length);
    }

    [TestMethod]
    public void TheNamespaceDefaultsToTheRootNamespace()
    {
        var result = Run([new Input(AbsolutePath("a.w5logic"), Phase, "")], rootNamespace: "My.Root");
        var tree = result.GeneratedTrees.Single();
        AreEqual("Logic.g.cs", Path.GetFileName(tree.FilePath));
        StringAssert.Contains(tree.GetText().ToString(), "namespace My.Root;");
    }

    [TestMethod]
    [DataRow("werewolf", "werewolf.Logic.g.cs")]
    [DataRow("a b", "a_b.")]
    [DataRow("a_b", "a_b.Logic.g.cs")]
    public void HintNamesAreSafeAndUnique(string group, string prefix)
        => StringAssert.StartsWith(LogicGenerator.HintName(group), prefix);

    [TestMethod]
    public void GroupsThatDifferOnlyInCaseGetDifferentHintNames()
    {
        var result = Run([
            new Input(AbsolutePath("A", "a.w5logic"), Phase, "A"),
            new Input(AbsolutePath("a", "a.w5logic"), Phase, "a"),
            new Input(AbsolutePath("b", "a.w5logic"), Phase, "b"),
        ]);
        AreEqual(0, result.Diagnostics.Length, string.Join("\n", result.Diagnostics));
        var names = result.GeneratedTrees.Select(x => Path.GetFileName(x.FilePath)).ToList();
        AreEqual(3, names.Count);
        AreEqual(3, names.Distinct(StringComparer.OrdinalIgnoreCase).Count(), string.Join(", ", names));
        CollectionAssert.Contains(names, "b.Logic.g.cs");
    }

    [TestMethod]
    public void AnErrorOfTheParserIsADiagnostic()
    {
        var path = AbsolutePath("a.w5logic");
        var parsed = LogicGenerator.Parse(new LogicFile(path, Phase, "g", "N"), default,
            (_, _) => throw new InvalidOperationException("broken parser"));
        IsNull(parsed.Source);
        var output = LogicGenerator.Compile(new GroupInput("g", "g.Logic.g.cs", new([parsed])), default);
        IsNull(output.Code);
        var diagnostic = output.Diagnostics.Single();
        AreEqual("W5L2999", diagnostic.Id);
        AreEqual(path, diagnostic.Path);
        StringAssert.Contains(diagnostic.Message, "broken parser");
    }

    [TestMethod]
    public void AnErrorWhileGroupingIsADiagnostic()
    {
        // files without a path break the sorting
        var groups = LogicGenerator.Group([new ParsedFile("g", "N", null, null!), new ParsedFile("g", "N", null, null!)], default);
        var output = LogicGenerator.Compile(groups.Single(), default);
        IsNull(output.Code);
        AreEqual("W5L2999", output.Diagnostics.Single().Id);
    }

    private static IEnumerable<IncrementalStepRunReason> Reasons(GeneratorDriverRunResult result, string step)
        => result.Results.Single().TrackedSteps[step].SelectMany(x => x.Outputs).Select(x => x.Reason);

    [TestMethod]
    public void UnchangedInputsUseTheCache()
    {
        Input[] inputs =
        [
            new(AbsolutePath("a", "a.w5logic"), Phase, "a"),
            new(AbsolutePath("a", "b.w5logic"), "character C { }\n", "a"),
            new(AbsolutePath("b", "a.w5logic"), Phase, "b"),
        ];
        ImmutableArray<AdditionalText> texts = [.. inputs.Select(x => (AdditionalText)new LogicText(x.Path, x.Text))];
        var driver = Driver(inputs, texts).RunGenerators(EmptyCompilation());
        var compilation = EmptyCompilation().AddSyntaxTrees(CSharpSyntaxTree.ParseText("class X { }"));

        // the C# code changes, the logic doesn't: every step is cached
        var second = driver.RunGenerators(compilation);
        var result = second.GetRunResult();
        foreach (var step in new[] { LogicGenerator.ParseStep, LogicGenerator.GroupsStep, LogicGenerator.CompileStep })
            IsTrue(Reasons(result, step).All(x => x is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged),
                $"{step}: {string.Join(", ", Reasons(result, step))}");
        AreEqual(2, result.GeneratedTrees.Length);

        // one file changes: only it is parsed again and only its group is compiled again
        var changed = second.ReplaceAdditionalText(texts[1], new LogicText(inputs[1].Path, "character D { }\n"));
        var third = changed.RunGenerators(compilation).GetRunResult();
        var parse = Reasons(third, LogicGenerator.ParseStep).ToList();
        AreEqual(1, parse.Count(x => x == IncrementalStepRunReason.Modified), string.Join(", ", parse));
        AreEqual(2, parse.Count(x => x is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged), string.Join(", ", parse));
        var compile = Reasons(third, LogicGenerator.CompileStep).ToList();
        AreEqual(1, compile.Count(x => x == IncrementalStepRunReason.Modified), string.Join(", ", compile));
        AreEqual(1, compile.Count(x => x is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged), string.Join(", ", compile));
        StringAssert.Contains(third.GeneratedTrees.Single(x => Path.GetFileName(x.FilePath) == "a.Logic.g.cs").GetText().ToString(),
            "class Character_D");
    }

    [TestMethod]
    public void TheOutputIsDeterministic()
    {
        Input[] inputs =
        [
            new(AbsolutePath("x", "b.w5logic"), "character B { }\ncharacter A { }\n", "x"),
            new(AbsolutePath("x", "a.w5logic"), Phase, "x"),
            new(AbsolutePath("y", "a.w5logic"), Phase, "y"),
        ];
        static string Output(GeneratorDriverRunResult result)
            => string.Join("\n----\n", result.GeneratedTrees
                .OrderBy(x => x.FilePath, StringComparer.Ordinal)
                .Select(x => x.FilePath + "\n" + x.GetText()));

        var first = Run(inputs);
        var second = Run(inputs.Reverse());
        AreEqual(Output(first), Output(second));
        AreEqual(2, first.GeneratedTrees.Length);
    }
}
