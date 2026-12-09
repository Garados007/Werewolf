using System.Reflection;

namespace W5Logic.Tests;

/// <summary>
/// Small inputs with semantic errors (<c>Semantics/Errors/*.w5logic</c>): each one is compiled
/// alone and its diagnostics are compared with the snapshot next to it (<c>.txt</c>, one
/// diagnostic per line; regenerate with <c>WW_GOLDEN_UPDATE=1</c>). Together the inputs produce
/// every semantic diagnostic code.
/// </summary>
[TestClass]
public class DiagnosticSnapshotTest
{
    private static string Directory => Path.Combine(Repo.TestDirectory(), "Semantics", "Errors");

    public static IEnumerable<object[]> Inputs
        => System.IO.Directory.EnumerateFiles(Directory, "*.w5logic")
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .Select(x => new object[] { x! });

    private static CompileResult Compile(string input)
    {
        var text = File.ReadAllText(Path.Combine(Directory, input)).ReplaceLineEndings("\n");
        return Compilation.Compile([(input, text)], new CompileOptions { Namespace = "Test" });
    }

    private static string Format(CompileResult result)
        => string.Concat(result.Diagnostics.Select(x => x + "\n"));

    [TestMethod]
    [DynamicData(nameof(Inputs))]
    public void Diagnostics(string input)
    {
        var result = Compile(input);
        IsTrue(result.Diagnostics.Count > 0, input);
        if (result.HasErrors)
        {
            AreEqual(0, result.Code.Count, input);
            IsNull(result.Info, input);
        }
        Repo.Snapshot(Path.Combine(Directory, Path.ChangeExtension(input, ".txt")), Format(result));
    }

    [TestMethod]
    public void EverySemanticCodeIsCovered()
    {
        var codes = typeof(DiagnosticCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(x => x.IsLiteral)
            .Select(x => (string)x.GetRawConstantValue()!)
            .Order(StringComparer.Ordinal)
            .ToList();
        var covered = Inputs
            .SelectMany(x => Compile((string)x[0]).Diagnostics)
            .Select(x => x.Code)
            .ToHashSet();
        CollectionAssert.AreEqual(codes, codes.Where(covered.Contains).ToList(),
            $"codes without an input: {string.Join(", ", codes.Where(x => !covered.Contains(x)))}");
    }

    [TestMethod]
    public void EverySnapshotHasAnInput()
    {
        var inputs = Inputs.Select(x => Path.ChangeExtension((string)x[0], ".txt")).ToList();
        var snapshots = System.IO.Directory.EnumerateFiles(Directory, "*.txt")
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .ToList();
        CollectionAssert.AreEqual(inputs, snapshots, "remove the snapshots of deleted inputs");
    }
}
