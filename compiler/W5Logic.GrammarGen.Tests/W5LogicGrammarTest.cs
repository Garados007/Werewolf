using System.Runtime.CompilerServices;
using W5Logic.GrammarGen;

namespace W5Logic.GrammarGen.Tests;

/// <summary>
/// The w5logic grammar (compiler/W5Logic.Core/w5logic.grammar) passes every check
/// of the generator: no errors, no warnings, and its lexer reads the logic files of the repo.
/// </summary>
[TestClass]
public class W5LogicGrammarTest
{
    private static string Root([CallerFilePath] string file = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    private static string Grammar => File.ReadAllText(Path.Combine(Root(), "compiler", "W5Logic.Core", "w5logic.grammar"));

    [TestMethod]
    public void GrammarHasNoProblems()
    {
        var result = GrammarCompiler.Compile(Grammar, "W5Logic.Syntax", "W5Logic");
        var lines = new LineMap(Grammar);
        AreEqual("", string.Join("\n", result.Diagnostics.Select(x => x.Format(lines))));
        AreEqual(5, result.Sources.Count);
    }

    [TestMethod]
    public void LexerReadsTheLogicFiles()
    {
        var (automaton, _) = AutomatonTest.Build(Grammar);
        var files = Directory.EnumerateFiles(Path.Combine(Root(), "modes"), "*.w5logic", SearchOption.AllDirectories).ToList();
        IsTrue(files.Count > 20);
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            for (int pos = 0; pos < text.Length;)
            {
                var (token, length) = automaton.Dfa.Match(text, pos);
                IsTrue(token >= 0, $"{file}: bad token '{text.Substring(pos, length)}' at {pos}");
                pos += length;
            }
        }
    }

    /// <summary>
    /// Compiles the grammar into a parser (with the generator, in memory) and parses every logic
    /// file: no syntax errors, and every tree holds exactly its text.
    /// </summary>
    [TestMethod]
    public void ParsesTheLogicFiles()
    {
        var parser = new InMemoryParser(Grammar);
        var messages = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "modes"), "*.w5logic", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var text = File.ReadAllText(file);
            var tree = parser.Parse(text);
            AreEqual(text, tree.Root.ToFullString(), file);
            messages.AddRange(tree.Diagnostics.Select(x => $"{Path.GetFileName(file)}{x.Format(tree.Lines)}"));
        }
        AreEqual("", string.Join("\n", messages));
    }

    /// <summary>
    /// Text nested too deep inside the statement loop of a block, and deeply nested collections:
    /// one error, the parser ends, and the tree holds the text.
    /// </summary>
    [TestMethod]
    [Timeout(60000)]
    [DataRow("phase M { func f { ", "(", "1", "", " } }")]
    [DataRow("phase M { func f { ", "(", "", "", " } }")]
    [DataRow("phase M { func f { ", "{", "1", "}", "; } }")]
    [DataRow("phase M { func f { ", "-", "1", "", "; } }")]
    public void DeepNestingEnds(string prefix, string open, string inner, string close, string suffix)
    {
        var parser = new InMemoryParser(Grammar);
        foreach (var count in new[] { 1000, 30000 })
        {
            var text = prefix + string.Concat(Enumerable.Repeat(open, count)) + inner + string.Concat(Enumerable.Repeat(close, count)) + suffix;
            var tree = parser.Parse(text);
            AreEqual(text, tree.Root.ToFullString());
            StringAssert.Contains(InMemoryParser.Errors(tree), "error SYN0005: the text is nested too deep");
            IsTrue(tree.Diagnostics.Count <= 3, InMemoryParser.Errors(tree));
        }
    }
}
