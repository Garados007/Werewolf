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
    public void LineDirectivesAreNotSupportedYet()
    {
        var (exitCode, output) = Run("--line-directives");
        AreEqual(1, exitCode);
        StringAssert.Contains(output, "not supported yet");
    }
}
