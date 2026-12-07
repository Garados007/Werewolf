using CommandLine;

namespace LogicCompiler;

internal sealed record Configuration
{
    [Option('s', "source", HelpText = "Source directory with all *.w5logic files")]
    public DirectoryInfo SourceDir { get; set; } = new(Environment.CurrentDirectory);

    [Option('t', "target", HelpText = "Target directory for generated code files. You still need to create a project using dotnet.")]
    public DirectoryInfo TargetDir { get; set; } = new(Environment.CurrentDirectory);

    [Option('n', "namespace", HelpText = "Target namespace to put all files in. Omit this option to use no namespace at all.")]
    public string? NameSpace { get; set; }

    [Option("write-docs", HelpText = "Write docs to the output")]
    public bool WriteDocs { get; set; }

    [Option("write-ast", HelpText = "Write ast to the output")]
    public bool WriteAst { get; set; }

    [Option("write-info", HelpText = "Write information stats to the output directory. Usefull to analyse some properties of the code.")]
    public bool WriteInfo { get; set; }

    [Option("write-info-path", HelpText = "Write information stats to the specified file. Implies --write-info.")]
    public FileInfo? WriteInfoPath { get; set; }

    [Option("test", HelpText = "Special mode for generating test projects")]
    public bool Test { get; set; }

    [Option("no-build", HelpText = "Do not create any logic files and do validation and info creation only.")]
    public bool NoBuild { get; set; }
}

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            _ = await Parser.Default.ParseArguments<Configuration>(args)
                .WithParsedAsync(Run);
        }
        catch (AbortException)
        {
            return 1;
        }
        finally
        {
            Error.Flush();
        }
        return 0;
    }

    private static async Task RunTest(Configuration config, string @namespace, DirectoryInfo directory)
    {
        if (directory.EnumerateFiles("*.w5logic").Any())
        {
            await Run(config with
            {
                NameSpace = @namespace,
                SourceDir = directory,
                TargetDir = directory,
                Test = false,
            });
            var testName = $"{directory.Name}Test";
            var testFile = $"{testName}.cs";
            if (!directory.EnumerateFiles(testFile).Any())
            {
                await File.WriteAllTextAsync(
                    Path.Combine(directory.FullName, testFile),
                    $$"""
                    using Test.Tools;

                    namespace {{@namespace}};

                    [TestClass]
                    public class {{testName}}
                    {
                        [TestMethod]
                        public async Task TestMethod()
                        {
                            // setup
                            var runner = new Runner<...>();
                            var game = runner.GameRoom;

                            // execute
                            await game.StartGameAsync();
                            IsNotNull(game.Phase);
                        }
                    }
                    """);
            }
        }
        else
        {
            foreach (var dir in directory.EnumerateDirectories())
                await RunTest(config, $"{@namespace}.{dir.Name}", dir);
        }
    }

    private static async Task Run(Configuration config)
    {
        if (config.Test)
        {
            await RunTest(config, config.SourceDir.Name, config.SourceDir);
            return;
        }

        if (!config.SourceDir.Exists)
        {
            throw Error.WriteFatal(null, null, $"Cannot find source directory: {config.SourceDir}");
        }
        if (!config.TargetDir.Exists)
        {
            config.TargetDir.Create();
        }

        // parse files
        var files = await ParseAllSourceFiles(config.SourceDir);
        if (files is null)
            throw new AbortException();
        // setup generator
        var generator = new Generator(files);
        if (config.WriteAst)
            await generator.DumpAsync(new FileInfo(Path.Combine(config.TargetDir.FullName, "parsed-data.json")));
        if (config.WriteDocs)
        {
            using var docFuncOutput = new Output(new FileStream(Path.Combine(config.TargetDir.FullName, "Functions.md"), FileMode.Create));
            Functions.Registry.WriteDoc(docFuncOutput);
        }
        using var docOutput = config.WriteDocs ? new Output(new FileStream(Path.Combine(config.TargetDir.FullName, "Node-Methods.md"), FileMode.Create)) : null;
        var validationResult = generator.Validate(docOutput);
        if (config.WriteAst)
            await generator.DumpAsync(new FileInfo(Path.Combine(config.TargetDir.FullName, "validated-data.json")));
        if (!validationResult)
            throw new AbortException();
        if (config.WriteInfo || config.WriteInfoPath is not null)
        {
            if (config.WriteInfoPath is not null)
            {
                if (!(config.WriteInfoPath.Directory?.Exists ?? true))
                    config.WriteInfoPath.Directory?.Create();
            }
            await generator.DumpInfo(config.WriteInfoPath ?? new(Path.Combine(config.TargetDir.FullName, "info.json")));
        }
        // output generated file
        if (config.NoBuild)
            return;
        using var output = new Output(new FileStream(Path.Combine(config.TargetDir.FullName, "Logic.cs"), FileMode.Create));
        generator.Write(config, output);
    }

    /// <summary>
    /// Parses all *.w5logic files below <paramref name="source"/>. The files are parsed in parallel,
    /// but the result is ordered by the path relative to <paramref name="source"/> (with `/`
    /// separators, ordinal), so the generated output doesn't depend on the OS or on timing.
    /// </summary>
    private static async Task<List<(FileInfo, Grammar.W5LogicParser.ProgramContext)>?> ParseAllSourceFiles(DirectoryInfo source)
    {
        var files = source.EnumerateFiles("*.w5logic", SearchOption.AllDirectories)
            .Select(file => (key: Path.GetRelativePath(source.FullName, file.FullName).Replace(Path.DirectorySeparatorChar, '/'), file))
            .OrderBy(x => x.key, StringComparer.Ordinal)
            .Select(x => x.file)
            .ToList();
        var programs = await Task.WhenAll(files.Select(file => Task.Run(() => ParseSourceFile(file))));
        if (programs.Any(x => x is null))
            return null;
        return [.. files.Zip(programs, (file, prog) => (file, prog!))];
    }

    private sealed class ErrorListenerL(FileInfo file) : Antlr4.Runtime.IAntlrErrorListener<int>
    {
        public void SyntaxError(TextWriter output, Antlr4.Runtime.IRecognizer recognizer, int offendingSymbol, int line, int charPositionInLine, string msg, Antlr4.Runtime.RecognitionException e)
        {
            Error.WriteError(file, line, charPositionInLine + 1, msg);
        }
    }

    private sealed class ErrorListenerP(FileInfo file) : Antlr4.Runtime.IAntlrErrorListener<Antlr4.Runtime.IToken>
    {
        public void SyntaxError(TextWriter output, Antlr4.Runtime.IRecognizer recognizer, Antlr4.Runtime.IToken offendingSymbol, int line, int charPositionInLine, string msg, Antlr4.Runtime.RecognitionException e)
        {
            Error.WriteError(file, line, charPositionInLine + 1, msg);
        }
    }

    private static async Task<Grammar.W5LogicParser.ProgramContext?> ParseSourceFile(FileInfo file)
    {
        try
        {
            var content = await File.ReadAllTextAsync(file.FullName);
            var inputStream = Antlr4.Runtime.CharStreams.fromString(content);
            var lexer = new Grammar.W5LogicLexer(inputStream);
            lexer.RemoveErrorListeners();
            lexer.AddErrorListener(new ErrorListenerL(file));
            var tokenStream = new Antlr4.Runtime.BufferedTokenStream(lexer);
            var parser = new Grammar.W5LogicParser(tokenStream);
            parser.RemoveErrorListeners();
            parser.AddErrorListener(new ErrorListenerP(file));
            var program = parser.program();
            return parser.NumberOfSyntaxErrors > 0 ? null : program;
        }
        catch (Antlr4.Runtime.RecognitionException e)
        {
            Error.WriteError(file, null, e.Message);
            return null;
        }
    }
}
