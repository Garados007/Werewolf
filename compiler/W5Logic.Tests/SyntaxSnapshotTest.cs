using W5Logic.Parsing;

namespace W5Logic.Tests;

/// <summary>
/// Small inputs, one per construct (<c>Syntax/*.w5logic</c>) and broken ones for the error
/// recovery (<c>Syntax/Errors/*.w5logic</c>): the syntax errors and the tree are compared with
/// the snapshot next to the input (<c>.txt</c>; regenerate with <c>WW_GOLDEN_UPDATE=1</c>).
/// </summary>
[TestClass]
public class SyntaxSnapshotTest
{
    private static string Directory => Path.Combine(Repo.TestDirectory(), "Syntax");

    public static IEnumerable<object[]> Inputs
        => System.IO.Directory.EnumerateFiles(Directory, "*.w5logic", SearchOption.AllDirectories)
            .Select(x => Path.GetRelativePath(Directory, x).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .Select(x => new object[] { x });

    [TestMethod]
    [DynamicData(nameof(Inputs))]
    public void TreeAndErrors(string input)
    {
        var path = Path.Combine(Directory, input);
        var text = File.ReadAllText(path).ReplaceLineEndings("\n");
        var tree = Parser.Parse(text);
        AreEqual(text, tree.Root.ToFullString());
        var errors = Repo.Errors(tree);
        // the inputs outside Errors/ are valid
        if (!input.StartsWith("Errors/", StringComparison.Ordinal))
            AreEqual("", errors, input);
        else
            AreNotEqual("", errors, input);
        var dump = (errors.Length > 0 ? errors + "\n\n" : "") + Repo.Dump(tree.Root);
        Repo.Snapshot(Path.ChangeExtension(path, ".txt"), dump);
    }
}
