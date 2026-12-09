using System.Runtime.CompilerServices;
using System.Text;
using W5Logic.Parsing;
using W5Logic.Syntax;

namespace W5Logic.Tests;

/// <summary>Paths in the repository, the logic files, snapshots and tree dumps.</summary>
internal static class Repo
{
    public static string Root([CallerFilePath] string file = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    public static string TestDirectory([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;

    /// <summary>
    /// Every logic file of the repository (modes, compiler fixtures and the highlighting sample
    /// of the editor extension, which is only parsed, never compiled), relative to the root with
    /// <c>/</c>, sorted.
    /// </summary>
    public static IReadOnlyList<string> LogicFiles()
    {
        var root = Root();
        return [.. new[]
            {
                "modes",
                Path.Combine("compiler", "W5Logic.Fixtures.Tests"),
                Path.Combine(".vscode", "extensions", "werewolf-logic", "test"),
            }
            .SelectMany(dir => Directory.EnumerateFiles(Path.Combine(root, dir), "*.w5logic", SearchOption.AllDirectories))
            .Select(x => Path.GetRelativePath(root, x).Replace('\\', '/'))
            .Where(x => !x.Split('/').Any(part => part is "bin" or "obj"))
            .Order(StringComparer.Ordinal)];
    }

    public static string Read(string relative) => File.ReadAllText(Path.Combine(Root(), relative));

    /// <summary>With <c>WW_GOLDEN_UPDATE=1</c> the snapshots are written instead of compared.</summary>
    public static bool Update => Environment.GetEnvironmentVariable("WW_GOLDEN_UPDATE") == "1";

    /// <summary>Compares <paramref name="actual"/> with the snapshot file (LF line endings).</summary>
    public static void Snapshot(string path, string actual)
    {
        if (Update)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual);
            return;
        }
        IsTrue(File.Exists(path), $"missing snapshot {path}; run the tests with WW_GOLDEN_UPDATE=1");
        AreEqual(File.ReadAllText(path).ReplaceLineEndings("\n"), actual, path);
    }

    /// <summary>The depth of a green tree (without recursion, so a deep tree can be measured).</summary>
    public static int Depth(GreenElement root)
    {
        var max = 0;
        var stack = new Stack<(GreenElement Element, int Depth)>();
        stack.Push((root, 1));
        while (stack.Count > 0)
        {
            var (element, depth) = stack.Pop();
            max = Math.Max(max, depth);
            if (element is GreenNode node)
                foreach (var child in node.Children)
                    stack.Push((child.Element, depth + 1));
        }
        return max;
    }

    public static string Errors(SyntaxTree tree)
        => string.Join("\n", tree.Diagnostics.Select(x => x.Format(tree.Lines)));

    /// <summary>
    /// The tree as indented lines: <c>Kind [field]</c> for nodes, <c>Kind [field] 'text'</c> for
    /// tokens (<c>(missing)</c> for inserted ones). Trivia is left out.
    /// </summary>
    public static string Dump(SyntaxNode root)
    {
        var sb = new StringBuilder();
        void Walk(SyntaxElement element, int depth)
        {
            _ = sb.Append(' ', depth * 2).Append(((SyntaxKind)element.Kind).ToString());
            if (element.Field >= 0)
                _ = sb.Append(" [").Append(element.Field).Append(']');
            if (element is SyntaxToken token)
                _ = sb.Append(token.IsMissing ? " (missing)" : $" '{token.Text}'");
            _ = sb.Append('\n');
            if (element is SyntaxNode node)
                foreach (var child in node.Children)
                    Walk(child, depth + 1);
        }
        Walk(root, 0);
        return sb.ToString();
    }
}
