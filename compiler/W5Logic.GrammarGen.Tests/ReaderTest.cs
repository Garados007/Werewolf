using W5Logic.GrammarGen;
using W5Logic.GrammarGen.Reader;
using W5Logic.GrammarGen.Resolve;

namespace W5Logic.GrammarGen.Tests;

[TestClass]
public class ReaderTest
{
    internal static (GrammarFile file, DiagnosticBag diagnostics) Read(string text)
    {
        var diagnostics = new DiagnosticBag();
        return (GrammarParser.Parse(text, diagnostics), diagnostics);
    }

    internal static string Diagnostics(DiagnosticBag diagnostics, string text)
    {
        var lines = new LineMap(text);
        return string.Join("\n", diagnostics.Sorted().Select(x => x.Format(lines)));
    }

    [TestMethod]
    public void ReadsAllDeclarationKinds()
    {
        var (file, diagnostics) = Read("""
            // tokens
            fragment Letter = [a-zA-Z_];
            token Ident = Letter (Letter | [0-9])*;
            trivia Space = [ \t\r\n]+;
            trivia Comment = '/*' .*? '*/' | '//' ~[\n]*;
            doc Doc = '///' ~'\n'*;
            keyword let if;
            contextual step;
            File = items:Item*;
            Item^ = Let | Step;
            Let = 'let' name:Ident '=' value:Expr ';';
            Step = 'step' name:Ident;
            Expr = left:Expr op:('*' | '/') right:Expr @Mul
                 | left:Expr '^' right:Expr @Pow right
                 | value:Ident @Name;
            """);
        AreEqual("", Diagnostics(diagnostics, ""));
        AreEqual(12, file.Declarations.Count);
        var fragment = (FragmentDeclaration)file.Declarations[0];
        AreEqual("Letter", fragment.Name.Text);
        AreEqual("[A-Z_a-z]", ((RegexClass)fragment.Pattern).Set.ToString());
        var comment = (TokenDeclaration)file.Declarations[3];
        AreEqual(TokenRole.Trivia, comment.Role);
        var block = (RegexSequence)((RegexChoice)comment.Pattern).Options[0];
        IsFalse(((RegexRepeat)block.Items[1]).Greedy);
        var doc = (TokenDeclaration)file.Declarations[4];
        AreEqual(TokenRole.Doc, doc.Role);
        var keywords = (KeywordDeclaration)file.Declarations[5];
        CollectionAssert.AreEqual(new[] { "let", "if" }, keywords.Words.Select(x => x.Text).ToArray());
        IsTrue(((KeywordDeclaration)file.Declarations[6]).Contextual);
        IsTrue(((RuleDeclaration)file.Declarations[8]).NoNode);
        var expr = (RuleDeclaration)file.Declarations[11];
        AreEqual(3, expr.Alternatives.Count);
        AreEqual("Mul", expr.Alternatives[0].Node!.Text);
        AreEqual(Associativity.Right, expr.Alternatives[1].Associativity);
        var mul = (SyntaxSequence)expr.Alternatives[0].Body;
        var op = (SyntaxLabel)mul.Items[1];
        AreEqual("op", op.Label.Text);
        AreEqual(2, ((SyntaxChoice)op.Item).Options.Count);
    }

    [TestMethod]
    public void EscapesAndClasses()
    {
        var (file, diagnostics) = Read("""
            token A = '\'\\\nA';
            token B = [\]\-a-c];
            token C = ~[a];
            token D = .;
            """);
        AreEqual("", Diagnostics(diagnostics, ""));
        AreEqual("'\\\nA", ((RegexLiteral)((TokenDeclaration)file.Declarations[0]).Pattern).Text);
        var b = ((RegexClass)((TokenDeclaration)file.Declarations[1]).Pattern).Set;
        IsTrue(b.Contains(']') && b.Contains('-') && b.Contains('b') && !b.Contains('d'));
        var c = ((RegexClass)((TokenDeclaration)file.Declarations[2]).Pattern).Set;
        IsTrue(!c.Contains('a') && c.Contains('b') && c.Contains('￿'));
        AreEqual(CharSet.All, ((RegexClass)((TokenDeclaration)file.Declarations[3]).Pattern).Set);
    }

    [TestMethod]
    public void ReportsEveryBrokenDeclarationAndGoesOn()
    {
        var text = """
            token A = 'a'
            token B = 'b';
            Rule = 'x' |;
            token C = [z-a];
            Other = (A B;
            token D = 'unterminated;
            Good = A B;
            """;
        var (file, diagnostics) = Read(text);
        AreEqual("""
            (2,1): error GG0004: expected ';' or a pattern, found 'token'
            (3,13): error GG0004: expected an item (a 'literal', a name or '('), found ';'
            (4,12): error GG0005: invalid range z-a (start after end)
            (5,13): error GG0004: expected ')' or '|', found ';'
            (6,11): error GG0002: unterminated string, expected '
            """, Diagnostics(diagnostics, text));
        // the declarations after the broken ones are read
        IsTrue(file.Declarations.OfType<RuleDeclaration>().Any(x => x.Name.Text == "Good"));
        IsTrue(file.Declarations.OfType<TokenDeclaration>().Any(x => x.Name.Text == "C"));
    }

    [TestMethod]
    public void MissingSemicolonBeforeTheNextRule()
    {
        var text = "A = 'x'\nB = 'y';\n";
        var (_, diagnostics) = Read(text);
        AreEqual("(2,1): error GG0004: expected ';', '|' or an item, found 'B'", Diagnostics(diagnostics, text));
    }

    [TestMethod]
    public void UnexpectedCharacter()
    {
        var text = "token A = 'a' $;";
        var (_, diagnostics) = Read(text);
        AreEqual("(1,15): error GG0001: unexpected character '$'", Diagnostics(diagnostics, text));
    }

    [TestMethod]
    public void DeepNestingIsAnErrorNotACrash()
    {
        var deep = new string('(', 5000) + "'a'" + new string(')', 5000);
        var text = $"token A = {deep};\nF = {deep};\ntoken B = 'b';";
        var (file, diagnostics) = Read(text);
        AreEqual(2, diagnostics.Items.Count(x => x.Id == "GG0006"));
        // the reader goes on after the deep declarations
        IsTrue(file.Declarations.OfType<TokenDeclaration>().Any(x => x.Name.Text == "B"));
    }

    [TestMethod]
    public void SeparatorIsOneAtom()
    {
        var (file, diagnostics) = Read("F = x:A ** ','? ;");
        AreEqual("", Diagnostics(diagnostics, ""));
        // the ? belongs to the list, not to the separator
        var rule = (RuleDeclaration)file.Declarations[0];
        var optional = (SyntaxRepeat)((SyntaxLabel)rule.Alternatives[0].Body).Item;
        AreEqual(RepeatKind.Optional, optional.Kind);
    }
}
