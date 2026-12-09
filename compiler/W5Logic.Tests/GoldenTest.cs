// Golden tests for the logic compiler.
//
// Each case runs the compiler (the CLI, in process) on one source folder and compares the generated
// `Logic.cs` and the info JSON byte by byte with the snapshots in `Golden/<case>/` (`Logic.cs.txt`,
// `info.json`; `.txt` so the snapshot isn't compiled). A difference means the compiler or the
// logic changed the generated code.
//
// If the change is intended, regenerate the snapshots and commit them together with the change:
//
//     WW_GOLDEN_UPDATE=1 dotnet test compiler/W5Logic.Tests --filter FullyQualifiedName~GoldenTest
//
// (PowerShell: `$env:WW_GOLDEN_UPDATE=1; dotnet test ...`). The test then writes the snapshots and
// reports itself as inconclusive, so an update run is never green.
using System.Text.RegularExpressions;

namespace W5Logic.Tests;

[TestClass]
public partial class GoldenTest
{
    private static string RepoRoot => Repo.Root();

    private static string SnapshotRoot => Path.Combine(Repo.TestDirectory(), "Golden");

    /// <summary>
    /// The mode logic and every <c>Basic/*</c> fixture of W5Logic.Fixtures.Tests, with the namespace
    /// the build uses for it.
    /// </summary>
    public static IEnumerable<object[]> Cases
    {
        get
        {
            yield return ["werewolf", Path.Combine("modes", "werewolf", "logic"), "Theme.werewolf"];
            var basic = Path.Combine(RepoRoot, "compiler", "W5Logic.Fixtures.Tests", "Basic");
            foreach (var dir in Directory.GetDirectories(basic).Order(StringComparer.Ordinal))
            {
                if (!Directory.EnumerateFiles(dir, "*.w5logic", SearchOption.AllDirectories).Any())
                    continue;
                var name = Path.GetFileName(dir);
                yield return
                [
                    $"Basic.{name}",
                    Path.Combine("compiler", "W5Logic.Fixtures.Tests", "Basic", name),
                    $"Test.Logic.Basic.{name}",
                ];
            }
        }
    }

    [TestMethod]
    [DynamicData(nameof(Cases))]
    public void CompilerOutputMatchesSnapshot(string name, string source, string @namespace)
    {
        var temp = Directory.CreateTempSubdirectory("ww-golden-");
        try
        {
            var code = Path.Combine(temp.FullName, "Logic.cs");
            var info = Path.Combine(temp.FullName, "info.json");
            var (exitCode, output) = RunCompiler(
                "-s", Path.Combine(RepoRoot, source),
                "-n", @namespace,
                "--emit-file", code,
                "--write-info-path", info);
            AreEqual(0, exitCode, $"compiler failed:\n{output}");
            AreEqual("", output, "the compiler reported diagnostics");

            var snapshots = Path.Combine(SnapshotRoot, name);
            Compare(code, Path.Combine(snapshots, "Logic.cs.txt"));
            Compare(info, Path.Combine(snapshots, "info.json"));
            if (Repo.Update)
                Inconclusive($"snapshots of {name} written");
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void EverySnapshotHasACase()
    {
        var cases = Cases.Select(x => (string)x[0]).Order(StringComparer.Ordinal);
        var snapshots = Directory.GetDirectories(SnapshotRoot)
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal);
        CollectionAssert.AreEqual(cases.ToList(), snapshots.ToList(),
            "every folder in Golden/ must belong to a compiled source folder; remove stale snapshots");
    }

    [GeneratedRegex(@"^(?<file>/[a-z/]+\.w5logic)\((?<line>\d+),(?<column>\d+)\): error W5L\d{4}: ")]
    private static partial Regex DiagnosticLine();

    [TestMethod]
    public void DiagnosticsAreSortedByFileLineAndColumn()
    {
        var temp = Directory.CreateTempSubdirectory("ww-golden-");
        try
        {
            var source = temp.CreateSubdirectory("src");
            _ = source.CreateSubdirectory("sub");
            File.WriteAllText(Path.Combine(source.FullName, "b.w5logic"), "mode X {\n  bad bad\n}\n");
            File.WriteAllText(Path.Combine(source.FullName, "a.w5logic"), "phase Y { garbage\n");
            // only a lexer error: it fails the run as well
            File.WriteAllText(Path.Combine(source.FullName, "sub", "a.w5logic"), "mode Z {\n  §\n}\n");

            var (exitCode, output) = RunCompiler("-s", source.FullName, "-t", Path.Combine(temp.FullName, "out"));

            AreEqual(1, exitCode, output);
            var entries = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => DiagnosticLine().Match(x.Replace(source.FullName, "").Replace('\\', '/')))
                .ToList();
            IsTrue(entries.Count >= 3, output);
            IsTrue(entries.All(x => x.Success), output);
            var keys = entries
                .Select(x => (file: x.Groups["file"].Value, line: int.Parse(x.Groups["line"].Value), column: int.Parse(x.Groups["column"].Value)))
                .ToList();
            CollectionAssert.AreEqual(
                new[] { "/a.w5logic", "/b.w5logic", "/sub/a.w5logic" },
                keys.Select(x => x.file).Distinct().ToList(),
                output);
            CollectionAssert.AreEqual(
                keys.OrderBy(x => x.file, StringComparer.Ordinal).ThenBy(x => x.line).ThenBy(x => x.column).ToList(),
                keys,
                output);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    /// <summary>Runs the CLI in process and returns its exit code and the diagnostics it wrote.</summary>
    private static (int exitCode, string output) RunCompiler(params string[] args)
    {
        using var errors = new StringWriter();
        var exitCode = Cli.Program.Run(args, errors);
        return (exitCode, errors.ToString());
    }

    private static void Compare(string actualPath, string snapshotPath)
    {
        var actual = File.ReadAllBytes(actualPath);
        if (Repo.Update)
        {
            _ = Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath)!);
            File.WriteAllBytes(snapshotPath, actual);
            return;
        }
        IsTrue(File.Exists(snapshotPath),
            $"snapshot {snapshotPath} is missing; create it with WW_GOLDEN_UPDATE=1");
        var expected = File.ReadAllBytes(snapshotPath);
        if (expected.AsSpan().SequenceEqual(actual))
            return;
        var expectedLines = File.ReadAllLines(snapshotPath);
        var actualLines = File.ReadAllLines(actualPath);
        var line = 0;
        while (line < expectedLines.Length && line < actualLines.Length
            && expectedLines[line] == actualLines[line])
            line++;
        if (line == expectedLines.Length && line == actualLines.Length)
            Fail($"{Path.GetFileName(snapshotPath)} differs from the snapshot only in line endings or the final newline.");
        Fail($"{Path.GetFileName(snapshotPath)} differs from the snapshot (first difference in line {line + 1}):\n"
            + $"  expected: {expectedLines.ElementAtOrDefault(line) ?? "<end of file>"}\n"
            + $"  actual:   {actualLines.ElementAtOrDefault(line) ?? "<end of file>"}\n"
            + "Regenerate with WW_GOLDEN_UPDATE=1 if the change is intended.");
    }
}
