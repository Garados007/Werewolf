using System.Reflection;
using System.Text.Json;
using Test.Tools.Scenarios;

namespace Test.Logic.Scenarios;

/// <summary>
/// Runs every scenario file <c>modes/&lt;group&gt;/tests/**/*.test.yml</c>, once per real mode
/// the file names. Each file and mode is its own test case; run one with e.g.
/// <c>dotnet test server/Test.Logic --filter "Name~witch-heals"</c>.
/// </summary>
[TestClass]
public class ScenarioTest
{
    private static string RepoRoot
        => Path.GetFullPath(typeof(ScenarioTest).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(x => x.Key == "RepoRoot").Value!);

    private static string ModesRoot => Path.Combine(RepoRoot, "modes");

    /// <summary>
    /// The path relative to <c>modes/</c> (with <c>/</c>) and the real mode.
    /// </summary>
    public static IEnumerable<object[]> Cases
    {
        get
        {
            var files = Directory.EnumerateDirectories(ModesRoot)
                .Select(group => Path.Combine(group, "tests"))
                .Where(Directory.Exists)
                .SelectMany(tests => Directory.EnumerateFiles(tests, "*.test.yml", SearchOption.AllDirectories))
                .Select(file => Path.GetRelativePath(ModesRoot, file).Replace('\\', '/'))
                .Order(StringComparer.Ordinal);
            foreach (var file in files)
            {
                IReadOnlyList<string> modes;
                try
                {
                    modes = ScenarioParser.Load(Path.Combine(ModesRoot, file)).Modes;
                }
                catch (Exception)
                {
                    // reported by the test case itself
                    modes = ["?"];
                }
                foreach (var mode in modes)
                    yield return [file, mode];
            }
        }
    }

    public static string DisplayName(MethodInfo method, object[] data)
        => $"{data[0]} [{data[1]}]";

    [TestMethod]
    [DynamicData(nameof(Cases), DynamicDataDisplayName = nameof(DisplayName))]
    public async Task Scenario(string file, string mode)
    {
        var scenario = ScenarioParser.Load(Path.Combine(ModesRoot, file), $"modes/{file}");
        var group = file[..file.IndexOf('/')];

        var infoPath = Path.Combine(ModesRoot, group, "obj", "w5logic", $"{group}.json");
        IsTrue(File.Exists(infoPath), $"{infoPath} is missing; it is written by the build of modes/{group}");
        using var info = JsonDocument.Parse(File.ReadAllText(infoPath));
        var problems = ScenarioNames.Validate(scenario, info.RootElement);
        if (problems.Count > 0)
            Fail($"{scenario.Path}: unknown names:\n  - {string.Join("\n  - ", problems)}");

        var modeType = Assembly.Load($"Theme.{group}").GetType($"Theme.{group}.Mode_{mode}");
        IsNotNull(modeType, $"mode Theme.{group}.Mode_{mode} not found");
        try
        {
            await new ScenarioRunner(scenario, modeType).RunAsync();
        }
        catch (ScenarioFailedException e)
        {
            Fail(e.Message);
        }
    }
}
