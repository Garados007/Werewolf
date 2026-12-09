namespace W5Logic.Tests;

/// <summary>The options of W5Logic.Cli (in process).</summary>
[TestClass]
public class CliTest
{
    private const string Source = """
        phase P {
            func start { true }
            func next { phase P }
            func background { "b" }
            func theme { "#000000" }
        }
        """;

    private static (int exitCode, string output) Run(params string[] args)
    {
        using var errors = new StringWriter();
        var exitCode = Cli.Program.Run(args, errors);
        return (exitCode, errors.ToString());
    }

    private static DirectoryInfo CreateSource()
    {
        var temp = Directory.CreateTempSubdirectory("ww-cli-");
        File.WriteAllText(Path.Combine(temp.CreateSubdirectory("src").FullName, "a.w5logic"), Source);
        return temp;
    }

    [TestMethod]
    public void WritesCodeInfoAndDocsIntoTheTarget()
    {
        var temp = CreateSource();
        try
        {
            var target = Path.Combine(temp.FullName, "out");
            var (exitCode, output) = Run("-s", Path.Combine(temp.FullName, "src"), "-t", target, "--write-info", "--write-docs");
            AreEqual(0, exitCode, output);
            CollectionAssert.AreEquivalent(
                new[] { "Functions.md", "Logic.cs", "Node-Methods.md", "info.json" },
                Directory.GetFiles(target).Select(Path.GetFileName).ToList());
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void NoBuildWritesOnlyTheInfo()
    {
        var temp = CreateSource();
        try
        {
            var target = Path.Combine(temp.FullName, "out");
            var info = Path.Combine(temp.FullName, "info", "a.json");
            var (exitCode, output) = Run("-s", Path.Combine(temp.FullName, "src"), "-t", target, "--no-build", "--write-info-path", info);
            AreEqual(0, exitCode, output);
            IsTrue(File.Exists(info));
            IsFalse(Directory.Exists(target));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void EmitWritesIntoTheGivenDirectory()
    {
        var temp = CreateSource();
        try
        {
            var emit = Path.Combine(temp.FullName, "gen");
            var (exitCode, output) = Run("-s", Path.Combine(temp.FullName, "src"), "-t", Path.Combine(temp.FullName, "out"), "--emit", emit);
            AreEqual(0, exitCode, output);
            IsTrue(File.Exists(Path.Combine(emit, Compilation.CodeFileName)));
            IsFalse(Directory.Exists(Path.Combine(temp.FullName, "out")));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [TestMethod]
    [DataRow("--help")]
    [DataRow("--version")]
    public void HelpAndVersionSucceed(string option)
    {
        var (exitCode, output) = Run(option);
        AreEqual(0, exitCode, output);
        AreNotEqual("", output);
    }

    [TestMethod]
    public void NoBuildReportsErrorsOfTheInheritance()
    {
        var temp = CreateSource();
        try
        {
            File.WriteAllText(Path.Combine(temp.FullName, "src", "b.w5logic"), """
                abstract label L1 { target { character } with character x; }
                label L2 : L1 { target { character } with int x; }
                """);
            var (exitCode, output) = Run("-s", Path.Combine(temp.FullName, "src"), "-t", Path.Combine(temp.FullName, "out"), "--no-build", "--write-info");
            AreEqual(1, exitCode, output);
            StringAssert.Contains(output, "error W5L1101");
            IsFalse(File.Exists(Path.Combine(temp.FullName, "out", "info.json")));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void TestCompilesEveryFixtureInPlace()
    {
        var temp = Directory.CreateTempSubdirectory("ww-cli-");
        try
        {
            var root = temp.CreateSubdirectory("Root");
            var nested = root.CreateSubdirectory("A").CreateSubdirectory("B");
            File.WriteAllText(Path.Combine(nested.FullName, "a.w5logic"), Source);
            // a fixture includes its subfolders
            File.WriteAllText(Path.Combine(nested.CreateSubdirectory("more").FullName, "b.w5logic"), "character X { }");
            var broken = root.CreateSubdirectory("C");
            File.WriteAllText(Path.Combine(broken.FullName, "a.w5logic"), "phase P {");

            var (exitCode, output) = Run("--test", "-s", root.FullName);

            AreEqual(1, exitCode, output);
            StringAssert.Contains(output, "error W5L0");
            var code = File.ReadAllText(Path.Combine(nested.FullName, "Logic.cs"));
            StringAssert.Contains(code, "namespace Root.A.B;");
            StringAssert.Contains(code, "class Character_X");
            StringAssert.Contains(File.ReadAllText(Path.Combine(nested.FullName, "BTest.cs")), "namespace Root.A.B;");
            IsFalse(File.Exists(Path.Combine(broken.FullName, "Logic.cs")));
            IsFalse(File.Exists(Path.Combine(nested.FullName, "more", "Logic.cs")));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [TestMethod]
    [DataRow("--write-info-path")]
    [DataRow("--emit")]
    [DataRow("--emit-file")]
    public void TestRejectsASingleOutputPath(string option)
    {
        var (exitCode, output) = Run("--test", option, "x");
        AreEqual(1, exitCode);
        StringAssert.Contains(output, "can't be used with it");
    }

    [TestMethod]
    public void LineDirectivesPointToTheAbsoluteSourcePath()
    {
        var temp = CreateSource();
        try
        {
            var source = Path.Combine(temp.FullName, "src");
            var code = Path.Combine(temp.FullName, "Logic.cs");
            var (exitCode, output) = Run("-s", source, "--emit-file", code, "--line-directives");
            AreEqual(0, exitCode, output);
            var lines = File.ReadAllLines(code);
            var path = Path.Combine(source, "a.w5logic");
            // `func start { true }`: the statement `true` in line 2, columns 18 to 22
            CollectionAssert.Contains(lines, $"#line (2,18)-(2,22) 9 \"{path}\"");
            CollectionAssert.Contains(lines, "#line default");
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }
}
