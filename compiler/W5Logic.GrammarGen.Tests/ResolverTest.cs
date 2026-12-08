using W5Logic.GrammarGen;
using W5Logic.GrammarGen.Reader;
using W5Logic.GrammarGen.Resolve;

namespace W5Logic.GrammarGen.Tests;

[TestClass]
public class ResolverTest
{
    internal static (ResolvedGrammar grammar, string diagnostics) Resolve(string text)
    {
        var diagnostics = new DiagnosticBag();
        var file = GrammarParser.Parse(text, diagnostics);
        var grammar = Resolver.Resolve(file, diagnostics);
        return (grammar, ReaderTest.Diagnostics(diagnostics, text));
    }

    [TestMethod]
    public void BindsTokensKeywordsAndPunctuation()
    {
        var (grammar, diagnostics) = Resolve("""
            token Ident = [a-z]+;
            trivia Space = ' '+;
            keyword let;
            contextual step;
            token HashIf = '#if';
            File = (Let | Step | Cond)*;
            Let = 'let' name:Ident '==' ';';
            Step = 'step' name:Ident;
            Cond = '#if' Ident;
            """);
        AreEqual("", diagnostics);
        CollectionAssert.AreEqual(
            new[] { "LetKeyword", "Ident", "Space", "HashIf", "EqualsEqualsToken", "SemicolonToken" },
            grammar.Tokens.Select(x => x.Name).ToArray());
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4, 5 }, grammar.Tokens.Select(x => x.Priority).ToArray());
        IsTrue(grammar.Contextual.Contains("step"));
        var cond = grammar.Rule("Cond")!.Declaration.Alternatives[0].Body.AsSequence()[0];
        AreEqual("HashIf", ((TokenSymbol)grammar.Symbols[cond]).Token.Name);
        var step = grammar.Rule("Step")!.Declaration.Alternatives[0].Body.AsSequence()[0];
        AreEqual(new ContextualSymbol("step"), grammar.Symbols[step]);
    }

    [TestMethod]
    [DataRow("==", "EqualsEqualsToken")]
    [DataRow("!=", "ExclamationEqualsToken")]
    [DataRow("&&", "AmpersandAmpersandToken")]
    [DataRow("{", "OpenBraceToken")]
    [DataRow("#if", "HashIfToken")]
    [DataRow("#end", "HashEndToken")]
    public void PunctuationNames(string literal, string name)
        => AreEqual(name, Resolver.PunctuationName(literal));

    [TestMethod]
    public void ReportsNameProblems()
    {
        var (_, diagnostics) = Resolve("""
            fragment F = 'f';
            fragment Unused = 'u';
            token A = F G;
            token A = 'a';
            trivia Space = ' ';
            token Unused2 = 'x';
            File = A Missing 'while' Space F;
            Lonely = A;
            """);
        AreEqual("""
            (2,10): warning GG0103: fragment 'Unused' is never used
            (3,13): error GG0100: fragment 'G' is not declared
            (4,7): error GG0101: token 'A' is declared twice
            (6,7): warning GG0103: token 'Unused2' is never used in a rule
            (7,10): error GG0100: 'Missing' is not declared
            (7,18): error GG0107: 'while' is not declared; add it to a keyword or contextual declaration
            (7,26): error GG0111: 'Space' is trivia; the parser never sees it
            (7,32): error GG0110: 'F' is a fragment; syntax rules can only use tokens and rules
            (8,1): warning GG0102: rule 'Lonely' is never used
            """, diagnostics);
    }

    [TestMethod]
    public void FragmentCycle()
    {
        var (_, diagnostics) = Resolve("""
            fragment A = 'a' B;
            fragment B = 'b' A;
            token T = A;
            File = T;
            """);
        AreEqual("(1,10): error GG0108: fragments refer to each other in a cycle: A -> B -> A", diagnostics);
    }

    [TestMethod]
    public void NodesAndFields()
    {
        var (grammar, diagnostics) = Resolve("""
            token Ident = [a-z]+;
            File = items:Item* ';';
            Item^ = Let | Expr;
            Let = '%' name:Ident value:Expr? (',' extra:Ident)*;
            Expr = left:Expr op:('+' | '-') right:Expr @Binary
                 | value:Ident @Name
                 | Let;
            """);
        AreEqual("", diagnostics);
        CollectionAssert.AreEqual(new[] { "File", "Let", "Binary", "Name" }, grammar.Nodes.Select(x => x.Name).ToArray());
        var let = grammar.Nodes.Single(x => x.Name == "Let").Fields;
        AreEqual(new FieldType("name", false, true, null), let[0]);
        AreEqual(new FieldType("value", false, false, "Expr"), let[1]);
        AreEqual(new FieldType("extra", true, true, null), let[2]);
        AreEqual(new FieldType("items", true, false, "Item"), grammar.Nodes[0].Fields[0]);
        AreEqual(new FieldType("op", false, true, null), grammar.Nodes.Single(x => x.Name == "Binary").Fields[1]);
    }

    [TestMethod]
    public void ReportsNodeProblems()
    {
        var (_, diagnostics) = Resolve("""
            token Ident = [a-z]+;
            File = a:Item b:(Ident Ident) c:Ident;
            Item^ = name:Ident @Named;
            Expr = Ident Ident @Pair | Ident ',' | File;
            Other = c:Ident ';' | c:File;
            Plain = Ident @A right;
            """);
        AreEqual("""
            (2,15): error GG0106: label 'b' must stand for a token, a rule, or a choice of tokens; label the items of a group one by one
            (3,9): error GG0105: rule 'Item^' creates no node, so it can't have labels
            (3,21): error GG0105: rule 'Item^' creates no node, so its alternatives can't name one
            (4,1): warning GG0102: rule 'Expr' is never used
            (4,28): error GG0112: this alternative of 'Expr' needs a node name (@Name), or must be a single rule
            (5,1): warning GG0102: rule 'Other' is never used
            (5,23): error GG0106: label 'c' of 'Other' has two different types (token and File)
            (6,1): warning GG0102: rule 'Plain' is never used
            """, diagnostics);
    }

    [TestMethod]
    public void SameNodeOnSeveralAlternatives()
    {
        var (grammar, diagnostics) = Resolve("""
            token Id = [a-z]+;
            S = Expr;
            Expr = left:Expr op:'*' right:Expr @Binary
                 | left:Expr op:('+' | '-') right:Expr @Binary
                 | value:Id @Name;
            Other = x:Id @Name;
            """);
        AreEqual("""
            (6,1): warning GG0102: rule 'Other' is never used
            (6,15): error GG0101: node 'Name' is declared twice
            """, diagnostics);
        var binary = grammar.Nodes.Single(x => x.Name == "Binary");
        CollectionAssert.AreEqual(new[] { "left", "op", "right" }, binary.Fields.Select(x => x.Label).ToArray());
        IsTrue(binary.Fields[1].IsToken);
    }

    [TestMethod]
    public void NamesTheGeneratedCodeCantUse()
    {
        var (_, diagnostics) = Resolve("""
            token None = 'a';
            token class = 'b';
            File = class;
            """);
        AreEqual("""
            (1,7): error GG0113: 'None' can't be the name of a token: the generated code uses it (a fixed token kind)
            (2,7): error GG0113: 'class' can't be the name of a token: the generated code uses it (a C# keyword)
            (3,8): error GG0100: 'class' is not declared
            """, diagnostics);
    }
}
