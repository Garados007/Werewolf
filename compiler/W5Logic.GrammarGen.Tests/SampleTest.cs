using W5Logic.GrammarGen.Sample.Calc;

namespace W5Logic.GrammarGen.Tests;

/// <summary>
/// The sample project is compiled with the generator as analyzer (a real build, not the test
/// driver); its generated lexer works.
/// </summary>
[TestClass]
public class SampleTest
{
    [TestMethod]
    public void GeneratedLexerOfTheSampleProject()
    {
        var text = "let x = 1 + 2; /* note */ print -x;";
        var tokens = Lexer.Tokenize(text).Where(x => !Lexer.IsTrivia(x.Kind)).Select(x => x.Kind).ToList();
        CollectionAssert.AreEqual(new[]
        {
            SyntaxKind.LetKeyword, SyntaxKind.Name, SyntaxKind.EqualsToken, SyntaxKind.Number, SyntaxKind.PlusToken,
            SyntaxKind.Number, SyntaxKind.SemicolonToken, SyntaxKind.Name, SyntaxKind.MinusToken, SyntaxKind.Name,
            SyntaxKind.SemicolonToken, SyntaxKind.EndOfFile,
        }, tokens);
        AreEqual(SyntaxKind.Name, Lexer.Contextual["print"]);
        AreEqual("let", Lexer.FixedText(SyntaxKind.LetKeyword));
    }
}
