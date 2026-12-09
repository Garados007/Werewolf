using W5Logic.Parsing;
using W5Logic.Syntax;

namespace W5Logic.Tests;

/// <summary>
/// The parser on every logic file of the repository.
/// </summary>
[TestClass]
public class CorpusTest
{
    public static IEnumerable<object[]> Files => Repo.LogicFiles().Select(x => new object[] { x });

    [TestMethod]
    public void FindsTheLogicFiles() => IsTrue(Repo.LogicFiles().Count > 30, Repo.LogicFiles().Count.ToString());

    /// <summary>No syntax errors, and the tree holds exactly the text (round trip).</summary>
    [TestMethod]
    [DynamicData(nameof(Files))]
    public void ParsesWithoutErrors(string file)
    {
        var text = Repo.Read(file);
        var tree = Parser.Parse(text);
        AreEqual("", Repo.Errors(tree), file);
        AreEqual(text, tree.Root.ToFullString(), file);
    }

    /// <summary>
    /// Deletes, duplicates and swaps tokens of the real files at random: the parser never
    /// throws, ends, and the tree holds exactly the input.
    /// </summary>
    [TestMethod]
    [Timeout(300000)]
    [DynamicData(nameof(Files))]
    public void MutationFuzzer(string file)
    {
        var text = Repo.Read(file);
        var tokens = Lexer.Tokenize(text).Where(x => x.Kind != SyntaxKind.EndOfFile)
            .Select(x => text.Substring(x.Start, x.Length)).ToList();
        var random = new Random(StableSeed(file));
        for (int run = 0; run < 100; run++)
        {
            var parts = tokens.ToList();
            for (int m = random.Next(1, 6); m > 0 && parts.Count > 0; m--)
            {
                var i = random.Next(parts.Count);
                switch (random.Next(3))
                {
                    case 0: parts.RemoveAt(i); break;
                    case 1: parts.Insert(i, parts[random.Next(parts.Count)]); break;
                    default:
                        var j = random.Next(parts.Count);
                        (parts[i], parts[j]) = (parts[j], parts[i]);
                        break;
                }
            }
            var mutated = string.Concat(parts);
            var tree = Parser.Parse(mutated);
            AreEqual(mutated, tree.Root.ToFullString(), $"{file}, run {run}");
        }
    }

    private static int StableSeed(string text)
    {
        unchecked
        {
            int hash = 17;
            foreach (var c in text)
                hash = hash * 31 + c;
            return hash;
        }
    }

    /// <summary>
    /// Text nested too deep inside a block: one error (at most three), the parser ends, and the
    /// tree holds the text.
    /// </summary>
    [TestMethod]
    [Timeout(60000)]
    [DataRow("(", "1", "")]
    [DataRow("(", "", "")]
    [DataRow("{", "1", "}")]
    [DataRow("-", "1", "")]
    [DataRow("if a { ", "1", " }")]
    [DataRow("1 + ", "1", "")]
    [DataRow("f() | ", "g()", "")]
    public void DeepNestingEnds(string open, string inner, string close)
    {
        foreach (var count in new[] { 1000, 30000 })
        {
            var text = "phase M { func f { " + string.Concat(Enumerable.Repeat(open, count)) + inner
                + string.Concat(Enumerable.Repeat(close, count)) + "; } }\nphase N { }";
            var tree = Parser.Parse(text);
            AreEqual(text, tree.Root.ToFullString());
            StringAssert.Contains(Repo.Errors(tree), "error W5L0005: the text is nested too deep");
            IsTrue(tree.Diagnostics.Count <= 3, Repo.Errors(tree));
            IsTrue(Repo.Depth(tree.Root.Green) <= 2 * ParserBase.MaxDepth + 50, Repo.Depth(tree.Root.Green).ToString());
        }
    }

    /// <summary>
    /// The precedence of the grammar differs from a flat one, where the earlier alternative binds
    /// tighter (pipe, comparisons, &amp;&amp; and || on one level, + -, * /, and a prefix
    /// <c>!</c> takes everything after it). Every operator nested without parentheses in the
    /// logic files must give the same tree in both, so the logic files mean the same under
    /// either reading. The fixture Expressions tests the precedence itself and is left out.
    /// </summary>
    [TestMethod]
    public void PrecedenceKeepsTheMeaningOfTheLogicFiles()
        => AreEqual("", string.Join("\n", Repo.LogicFiles()
            .Where(file => !file.Contains("/Basic/Expressions/", StringComparison.Ordinal))
            .SelectMany(file => PrecedenceChanges(Repo.Read(file)).Select(x => file + x))));

    /// <summary>The check finds the places where the old grammar reads the text differently.</summary>
    [TestMethod]
    [DataRow("$a + $b * $c", 1)]
    [DataRow("$a * $b + $c", 1)]
    [DataRow("$a + $b == $c", 1)]
    [DataRow("!$a && $b", 1)]
    [DataRow("$a || $b && $c", 1)]
    [DataRow("$a && $b || $c", 0)]
    [DataRow("$a == $b && $c", 0)]
    [DataRow("$a - $b - $c", 0)]
    [DataRow("$a && !$b", 0)]
    [DataRow("$a && !$b || $c", 1)]
    [DataRow("!!$a && $b", 1)]
    [DataRow("($a + $b) * $c", 0)]
    [DataRow("$x | f() == $c", 0)]
    public void PrecedenceCheckFindsChanges(string expression, int changes)
        => AreEqual(changes, PrecedenceChanges($"phase P {{ func f {{ {expression} }} }}").Count);

    /// <summary>
    /// The places of a text (<c>(line,column): text</c>) where the old grammar builds another tree
    /// for an operator nested without parentheses.
    /// </summary>
    private static List<string> PrecedenceChanges(string text)
    {
        var problems = new List<string>();
        var tree = Parser.Parse(text);
        AreEqual("", Repo.Errors(tree));
        foreach (var node in Descendants(tree.Root))
        {
            // the old prefix ! takes the whole rest of the expression: the new tree differs when
            // the ! is anywhere in the left operand of an operator
            if (SyntaxNodes.Wrap(node) is UnarySyntax)
            {
                if (node.Parent is { } direct && SyntaxNodes.Wrap(direct) is UnarySyntax)
                    continue;
                for (var current = node; current.Parent is { } parent && SyntaxNodes.Wrap(parent) is BinarySyntax or PipeSyntax or UnarySyntax; current = parent)
                {
                    // field 0 = the left operand
                    if (SyntaxNodes.Wrap(parent) is BinarySyntax or PipeSyntax && current.Field == 0)
                    {
                        var position = tree.Lines.Position(node.Span.Start);
                        problems.Add($"({position.Line},{position.Column}): {parent}");
                        break;
                    }
                }
                continue;
            }
            if (SyntaxNodes.Wrap(node) is not (BinarySyntax or PipeSyntax) || OldLevel(node) is not { } parentLevel)
                continue;
            var operands = node.ChildNodes().ToList();
            for (int i = 0; i < operands.Count; i++)
            {
                var child = operands[i];
                var isLeft = i == 0;
                var same = SyntaxNodes.Wrap(child) switch
                {
                    BinarySyntax or PipeSyntax => OldLevel(child) is { } childLevel
                        && (childLevel < parentLevel || (childLevel == parentLevel && isLeft)),
                    _ => true,
                };
                if (!same)
                {
                    var position = tree.Lines.Position(node.Span.Start);
                    problems.Add($"({position.Line},{position.Column}): {node}");
                }
            }
        }
        return problems;
    }

    /// <summary>The level of an operator in the old grammar, tightest first.</summary>
    private static int? OldLevel(SyntaxNode node) => SyntaxNodes.Wrap(node) switch
    {
        PipeSyntax => 0,
        BinarySyntax binary => binary.Op?.Text switch
        {
            "==" or "!=" or "<" or "<=" or ">" or ">=" => 1,
            "&&" or "||" => 2,
            "+" or "-" => 3,
            "*" or "/" => 4,
            // new operators: not in the old language
            _ => null,
        },
        _ => null,
    };

    private static IEnumerable<SyntaxNode> Descendants(SyntaxNode node)
    {
        yield return node;
        foreach (var child in node.ChildNodes())
            foreach (var nested in Descendants(child))
                yield return nested;
    }
}
