// Golden tests for the logic compiler.
//
// Each case runs the compiler CLI on one source folder and compares the generated `Logic.cs` and
// the info JSON byte by byte with the snapshots in `Golden/<case>/` (`Logic.cs.txt`, `info.json`;
// `.txt` so the snapshot isn't compiled). A difference means the compiler or the logic changed the
// generated code.
//
// If the change is intended, regenerate the snapshots and commit them together with the change:
//
//     WW_GOLDEN_UPDATE=1 dotnet test server/Test.Logic --filter FullyQualifiedName~GoldenTest
//
// (PowerShell: `$env:WW_GOLDEN_UPDATE=1; dotnet test ...`). The test then writes the snapshots and
// reports itself as inconclusive, so an update run is never green.
using System.Diagnostics;
using System.Reflection;

namespace Test.Logic.Golden;

[TestClass]
public class GoldenTest
{
    private const string UpdateVariable = "WW_GOLDEN_UPDATE";

    private static string Metadata(string key)
        => typeof(GoldenTest).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(x => x.Key == key).Value
            ?? throw new InvalidOperationException($"assembly metadata {key} is missing");

    private static string RepoRoot => Path.GetFullPath(Metadata("RepoRoot"));

    private static string CompilerPath => Path.GetFullPath(Metadata("LogicCompiler"));

    private static string SnapshotRoot => Path.Combine(RepoRoot, "server", "Test.Logic", "Golden");

    /// <summary>
    /// The mode logic and every <c>Basic/*</c> fixture, with the namespace the build uses for it.
    /// </summary>
    public static IEnumerable<object[]> Cases
    {
        get
        {
            yield return ["werewolf", Path.Combine("modes", "werewolf", "logic"), "Theme.werewolf"];
            var basic = Path.Combine(RepoRoot, "server", "Test.Logic", "Basic");
            foreach (var dir in Directory.GetDirectories(basic).Order(StringComparer.Ordinal))
            {
                if (!Directory.EnumerateFiles(dir, "*.w5logic", SearchOption.AllDirectories).Any())
                    continue;
                var name = Path.GetFileName(dir);
                yield return
                [
                    $"Basic.{name}",
                    Path.Combine("server", "Test.Logic", "Basic", name),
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
            var info = Path.Combine(temp.FullName, "info.json");
            var (exitCode, output) = RunCompiler(
                "-s", Path.Combine(RepoRoot, source),
                "-t", temp.FullName,
                "-n", @namespace,
                "--write-info-path", info);
            AreEqual(0, exitCode, $"compiler failed:\n{output}");

            var snapshots = Path.Combine(SnapshotRoot, name);
            var update = Environment.GetEnvironmentVariable(UpdateVariable) == "1";
            Compare(Path.Combine(temp.FullName, "Logic.cs"), Path.Combine(snapshots, "Logic.cs.txt"), update);
            Compare(info, Path.Combine(snapshots, "info.json"), update);
            if (update)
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
            var pattern = new System.Text.RegularExpressions.Regex(@"^(?<file>/[a-z/]+\.w5logic)\((?<line>\d+),(?<column>\d+)\): error: ");
            var entries = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => pattern.Match(x.Replace(source.FullName, "").Replace('\\', '/')))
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

    /// <summary>
    /// Runs the compiler with the same dotnet host that runs the tests and returns its exit code and
    /// stdout + stderr.
    /// </summary>
    private static (int exitCode, string output) RunCompiler(params string[] args)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = RepoRoot,
        };
        start.ArgumentList.Add(CompilerPath);
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            process.Kill(entireProcessTree: true);
            Fail("compiler did not finish within 2 minutes");
        }
        return (process.ExitCode, stdout.Result + stderr.Result);
    }

    private static void Compare(string actualPath, string snapshotPath, bool update)
    {
        var actual = File.ReadAllBytes(actualPath);
        if (update)
        {
            _ = Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath)!);
            File.WriteAllBytes(snapshotPath, actual);
            return;
        }
        IsTrue(File.Exists(snapshotPath),
            $"snapshot {snapshotPath} is missing; create it with {UpdateVariable}=1");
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
            + $"Regenerate with {UpdateVariable}=1 if the change is intended.");
    }
}
