using System.Reflection;
using System.Text;
using W5Logic.Syntax;

namespace W5Logic.GrammarGen.Tests;

/// <summary>
/// A grammar compiled with the generator into an assembly in memory: its parser and the names of
/// its kinds.
/// </summary>
internal sealed class InMemoryParser
{
    private readonly MethodInfo parse;
    private readonly Type kinds;

    public Assembly Assembly { get; }

    public InMemoryParser(string grammar)
    {
        var (compilation, diagnostics, _) = GeneratorTest.Run(grammar);
        AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics));
        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        IsTrue(emit.Success, string.Join("\n", emit.Diagnostics.Take(10)));
        Assembly = Assembly.Load(stream.ToArray());
        parse = Assembly.GetType("Test.Lang.Parser")!.GetMethod("Parse")!;
        kinds = Assembly.GetType("Test.Lang.SyntaxKind")!;
    }

    public SyntaxTree Parse(string text) => (SyntaxTree)parse.Invoke(null, [text])!;

    public string KindName(int kind) => Enum.GetName(kinds, kind) ?? kind.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Nodes as <c>Kind(children)</c>, tokens as their text.</summary>
    public string Shape(SyntaxElement element)
    {
        if (element is SyntaxToken token)
            return token.Text;
        var node = (SyntaxNode)element;
        var sb = new StringBuilder(KindName(node.Kind)).Append('(');
        _ = sb.AppendJoin(" ", node.Children.Where(x => x.Kind != 1).Select(Shape));
        return sb.Append(')').ToString();
    }

    public static string Errors(SyntaxTree tree)
        => string.Join("\n", tree.Diagnostics.Select(x => x.Format(tree.Lines)));
}
