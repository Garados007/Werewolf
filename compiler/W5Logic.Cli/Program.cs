using CommandLine;

namespace W5Logic.Cli;

public sealed record Options
{
    [Option('s', "source", HelpText = "Source directory with all *.w5logic files (also in subdirectories). Default: the current directory.")]
    public string? SourceDir { get; set; }

    [Option('t', "target", HelpText = "Output directory for the generated code (unless --emit or --emit-file is given), the info (--write-info) and the docs (--write-docs). Default: the current directory.")]
    public string? TargetDir { get; set; }

    [Option('n', "namespace", HelpText = "Namespace of the generated code. Omit this option to use no namespace at all.")]
    public string? Namespace { get; set; }

    [Option("emit", HelpText = "Directory for the generated C# code (one file per generated part).")]
    public string? EmitDir { get; set; }

    [Option("emit-file", HelpText = "Write all generated C# code into this single file.")]
    public string? EmitFile { get; set; }

    [Option("line-directives", HelpText = "Add #line directives that point to the w5logic sources (not supported yet).")]
    public bool LineDirectives { get; set; }

    [Option("no-build", HelpText = "Do not write any code; check the sources and write the info only.")]
    public bool NoBuild { get; set; }

    [Option("write-info", HelpText = "Write the info JSON (names of the elements, used options, ...) as info.json into the target directory.")]
    public bool WriteInfo { get; set; }

    [Option("write-info-path", HelpText = "Write the info JSON to this file. Implies --write-info.")]
    public string? WriteInfoPath { get; set; }

    [Option("write-docs", HelpText = "Write the docs of the functions and element methods (Functions.md, Node-Methods.md) into the target directory.")]
    public bool WriteDocs { get; set; }

    [Option("write-editor", HelpText = "Regenerate the TextMate grammar of the VS Code extension below this repository root and exit.")]
    public string? WriteEditor { get; set; }

    [Option("test", HelpText = "Compile every folder below the source directory that contains *.w5logic files in place (Logic.cs, namespace from the folder names; --write-info writes info.json there) and add a test class stub if there is none.")]
    public bool Test { get; set; }
}

public static class Program
{
    public static int Main(string[] args) => Run(args, Console.Error);

    /// <summary>Runs the compiler; diagnostics and usage errors go to <paramref name="errors"/>.</summary>
    /// <returns>the exit code: 0 on success, 1 on errors</returns>
    public static int Run(string[] args, TextWriter errors)
    {
        using var parser = new Parser(with => with.HelpWriter = errors);
        return parser.ParseArguments<Options>(args).MapResult(
            options => Run(options, errors),
            errs => errs.IsHelp() || errs.IsVersion() ? 0 : 1);
    }

    public static int Run(Options options, TextWriter errors)
    {
        if (options.WriteEditor is not null)
        {
            EditorGrammar.Write(options.WriteEditor);
            return 0;
        }
        if (options.LineDirectives)
        {
            errors.WriteLine("error: --line-directives is not supported yet");
            return 1;
        }
        var source = Path.GetFullPath(options.SourceDir ?? Environment.CurrentDirectory);
        if (!Directory.Exists(source))
        {
            errors.WriteLine($"error: Cannot find source directory: {source}");
            return 1;
        }
        if (options.Test && (options.WriteInfoPath ?? options.EmitDir ?? options.EmitFile) is not null)
        {
            errors.WriteLine("error: --test writes into every fixture folder; --write-info-path, --emit and --emit-file can't be used with it");
            return 1;
        }
        if (options.Test)
            return RunTest(options, new DirectoryInfo(source).Name, source, errors) ? 0 : 1;
        return Compile(options, source, errors) ? 0 : 1;
    }

    private static bool Compile(Options options, string source, TextWriter errors)
    {
        var target = Path.GetFullPath(options.TargetDir ?? Environment.CurrentDirectory);
        var files = Directory.EnumerateFiles(source, "*.w5logic", SearchOption.AllDirectories)
            .Select(path => (path, File.ReadAllText(path)))
            .ToList();
        var result = Compilation.Compile(files, new CompileOptions
        {
            Namespace = options.Namespace,
            EmitCode = !options.NoBuild,
            WriteDocs = options.WriteDocs,
        });
        foreach (var diagnostic in result.Diagnostics)
            errors.WriteLine(diagnostic);

        if (result.Docs.Count > 0)
        {
            Directory.CreateDirectory(target);
            foreach (var doc in result.Docs)
                File.WriteAllText(Path.Combine(target, doc.HintName), doc.Text);
        }
        if (result.HasErrors)
            return false;

        if (result.Info is not null && (options.WriteInfo || options.WriteInfoPath is not null))
        {
            var path = Path.GetFullPath(options.WriteInfoPath ?? Path.Combine(target, "info.json"));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, InfoWriter.Serialize(result.Info));
        }

        if (options.NoBuild)
            return true;
        if (options.EmitFile is not null)
        {
            var path = Path.GetFullPath(options.EmitFile);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, string.Concat(result.Code.Select(x => x.Text)));
        }
        else
        {
            var dir = Path.GetFullPath(options.EmitDir ?? target);
            Directory.CreateDirectory(dir);
            foreach (var file in result.Code)
                File.WriteAllText(Path.Combine(dir, file.HintName), file.Text);
        }
        return true;
    }

    /// <summary>
    /// Compiles <paramref name="directory"/> in place if it has *.w5logic files, otherwise each
    /// subdirectory (the namespace gets the name of the subdirectory).
    /// </summary>
    private static bool RunTest(Options options, string @namespace, string directory, TextWriter errors)
    {
        if (!Directory.EnumerateFiles(directory, "*.w5logic").Any())
        {
            var success = true;
            foreach (var dir in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal))
                success &= RunTest(options, $"{@namespace}.{Path.GetFileName(dir)}", dir, errors);
            return success;
        }
        if (!Compile(options with
        {
            Namespace = @namespace,
            TargetDir = directory,
            Test = false,
        }, directory, errors))
            return false;
        var testName = $"{Path.GetFileName(directory)}Test";
        var testFile = Path.Combine(directory, $"{testName}.cs");
        if (!File.Exists(testFile))
        {
            File.WriteAllText(testFile,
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
        return true;
    }
}
