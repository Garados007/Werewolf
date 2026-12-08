using W5Logic.GrammarGen;
using W5Logic.GrammarGen.Analysis;
using W5Logic.GrammarGen.Reader;
using W5Logic.GrammarGen.Resolve;

namespace W5Logic.GrammarGen.Tests;

[TestClass]
public class AnalysisTest
{
    internal static (GrammarAnalysis analysis, string diagnostics) Analyze(string text)
    {
        var diagnostics = new DiagnosticBag();
        var file = GrammarParser.Parse(text, diagnostics);
        var grammar = Resolver.Resolve(file, diagnostics);
        var analysis = GrammarAnalysis.Analyze(grammar, diagnostics, new LineMap(text));
        return (analysis, ReaderTest.Diagnostics(diagnostics, text));
    }

    private static string Set(IEnumerable<string> set) => string.Join(" ", set);

    /// <summary>
    /// The LL(1) expression grammar of the dragon book (4.4.2, example 4.30), with the empty
    /// alternatives written as optional groups.
    /// </summary>
    [TestMethod]
    public void DragonBookFirstAndFollow()
    {
        var (analysis, diagnostics) = Analyze("""
            token id = [a-z]+;
            E = T E2;
            E2 = ('+' T E2)?;
            T = F T2;
            T2 = ('*' F T2)?;
            F = '(' E ')' | id;
            """);
        AreEqual("", diagnostics);
        AreEqual("OpenParenToken id", Set(analysis.First("E")));
        AreEqual("OpenParenToken id", Set(analysis.First("T")));
        AreEqual("OpenParenToken id", Set(analysis.First("F")));
        AreEqual("PlusToken", Set(analysis.First("E2")));
        AreEqual("AsteriskToken", Set(analysis.First("T2")));
        IsTrue(analysis.IsNullable("E2"));
        IsTrue(analysis.IsNullable("T2"));
        IsFalse(analysis.IsNullable("E"));
        AreEqual("CloseParenToken EndOfFile", Set(analysis.Follow("E")));
        AreEqual("CloseParenToken EndOfFile", Set(analysis.Follow("E2")));
        AreEqual("CloseParenToken EndOfFile PlusToken", Set(analysis.Follow("T")));
        AreEqual("CloseParenToken EndOfFile PlusToken", Set(analysis.Follow("T2")));
        AreEqual("AsteriskToken CloseParenToken EndOfFile PlusToken", Set(analysis.Follow("F")));
    }

    [TestMethod]
    public void FirstFirstConflict()
    {
        var (_, diagnostics) = Analyze("""
            keyword a x y z;
            S = A 'x' | B 'y' | 'z';
            A = 'a';
            B = 'a' | 'z';
            """);
        AreEqual("""
            (2,13): error GG0200: LL(1) conflict in rule 'S': this alternative and the one in line 2 both start with 'a'
            (2,21): error GG0200: LL(1) conflict in rule 'S': this alternative and the one in line 2 both start with 'z'
            """, diagnostics);
    }

    [TestMethod]
    public void FirstFollowConflicts()
    {
        var (_, diagnostics) = Analyze("""
            keyword a b c d x y;
            S = 'a'? 'a' X ('b' | 'c'? | 'd'?) 'c';
            X = ('x' 'y')* 'x';
            """);
        AreEqual("""
            (2,5): error GG0201: LL(1) conflict: 'a' can start this optional item or follow it
            (2,23): error GG0201: LL(1) conflict: 'c' can start this optional item or follow it
            (2,30): error GG0201: LL(1) conflict in this group: this alternative and the one in line 2 can both be empty
            (3,5): error GG0201: LL(1) conflict: 'x' can start this repeated item or follow it
            """, diagnostics);
    }

    [TestMethod]
    public void OptionFollowsTheEmptyAlternative()
    {
        var (_, diagnostics) = Analyze("keyword b d;\nS = ('b' | 'd'?) 'b';");
        AreEqual("(2,6): error GG0201: LL(1) conflict in this group: 'b' can start this alternative or follow the empty alternative in line 2", diagnostics);
    }

    [TestMethod]
    public void NullableRepetition()
    {
        var (_, diagnostics) = Analyze("keyword a b;\nS = ('a'?)* 'b';");
        StringAssert.Contains(diagnostics, "(2,5): error GG0203: the repeated or optional item can be empty");
    }

    [TestMethod]
    public void IndirectLeftRecursion()
    {
        var (_, diagnostics) = Analyze("""
            keyword c x y z;
            A = B 'x';
            B = C? A 'y' | 'z';
            C = 'c';
            """);
        StringAssert.Contains(diagnostics, "error GG0202: left recursion: A -> B -> A");
    }

    [TestMethod]
    public void PrattRule()
    {
        var (analysis, diagnostics) = Analyze("""
            token Id = [a-z]+;
            S = Expr ';';
            Expr = left:Expr op:('*' | '/') right:Expr @Mul
                 | left:Expr op:'+' right:Expr @Add
                 | left:Expr '^' right:Expr @Pow right
                 | op:'-' value:Expr @Neg
                 | value:Expr '!' @Factorial
                 | left:Expr '==' right:Expr @Eq nonassoc
                 | value:Id @Name
                 | '(' value:Expr ')' @Group;
            """);
        AreEqual("", diagnostics);
        var pratt = analysis.Pratt["Expr"];
        AreEqual("Infix 1, Infix 2, Infix 3, Prefix 4, Postfix 5, Infix 6, Primary 0, Primary 0",
            string.Join(", ", pratt.Select(x => $"{x.Shape} {x.Precedence}")));
        AreEqual("Id MinusToken OpenParenToken", Set(analysis.First("Expr")));
        // the operators are not in FOLLOW: the Pratt loop takes them
        AreEqual("CloseParenToken SemicolonToken", Set(analysis.Follow("Expr")));
    }

    [TestMethod]
    public void PrattConflicts()
    {
        var (_, diagnostics) = Analyze("""
            token Id = [a-z]+;
            S = Expr '+' Expr ';';
            Expr = left:Expr op:'*' right:Expr @Mul
                 | left:Expr op:('*' | '+') right:Expr @Add
                 | left:Expr '?'? right:Expr @Weird
                 | Expr2;
            Expr2 = value:Id;
            """);
        AreEqual("""
            (4,8): error GG0200: LL(1) conflict in the Pratt rule 'Expr': this operator and the one in line 3 both start with '*'
            (4,8): error GG0201: LL(1) conflict in the Pratt rule 'Expr': '+' can continue the expression (this operator) or follow it ('+' follows Expr in rule S, line 2)
            (5,8): error GG0204: the operator of this alternative of 'Expr' can be empty
            (5,29): error GG0202: left recursion: Expr -> Expr; only an alternative of a Pratt rule may start with the rule itself (R op R)
            """, diagnostics);
    }

    [TestMethod]
    public void ContextualKeywordAndIdentifierDontConflict()
    {
        var (_, diagnostics) = Analyze("""
            token Id = [a-z]+;
            contextual step;
            S = ('step' Id | Id '=' Id)*;
            """);
        AreEqual("", diagnostics);
    }

    /// <summary>
    /// An operand that ends in an optional item: the operators of the Pratt rule can follow it
    /// (found by an adversarial review).
    /// </summary>
    [TestMethod]
    public void OperatorAfterAnOptionalEndOfAnOperand()
    {
        var (_, diagnostics) = Analyze("""
            keyword x y a;
            E = E 'a' E @Op | T;
            T = 'x' Q;
            Q = ('a' 'y')?;
            """);
        AreEqual("(4,5): error GG0201: LL(1) conflict: 'a' can start this optional item or follow it", diagnostics);
    }

    [TestMethod]
    public void PostfixOperatorThatEndsWithAnOptionalItem()
    {
        var (_, diagnostics) = Analyze("""
            keyword a b x;
            E = E 'a' 'b'? @P | E 'b' E @I | 'x' @X;
            """);
        AreEqual("(2,11): error GG0201: LL(1) conflict: 'b' can start this optional item or follow it", diagnostics);
    }

    [TestMethod]
    public void SeparatedLists()
    {
        var (analysis, diagnostics) = Analyze("""
            token Id = [a-z]+;
            S = '(' args:Id ** ',' ')' '{' items:Id ++ ';' '}';
            """);
        AreEqual("", diagnostics);
        // a separated list, an item after a separator, a separator after the last item
        var (bad, badDiagnostics) = Analyze("""
            token Id = [a-z]+;
            S = Id ** ',' ',' | '(' Id ** ';' Id ')';
            """);
        AreEqual("""
            (2,11): error GG0201: LL(1) conflict: ',' can be the separator of this list or follow the list
            (2,25): error GG0201: LL(1) conflict: Id can start the next item of this list or follow the list
            """, badDiagnostics);
    }

    [TestMethod]
    public void PreferResolvesAKnownConflict()
    {
        var text = """
            token Id = [a-z]+;
            keyword if;
            S = (Statement)*;
            Statement^ = IfStatement @prefer | ExprStatement;
            IfStatement = 'if' Id '{' '}';
            ExprStatement = value:Expr ';';
            Expr = left:Expr '+' right:Expr @Add | 'if' Id '{' '}' @If | value:Id @Name;
            """;
        AreEqual("", Analyze(text).diagnostics);
        // without @prefer the conflict is reported
        StringAssert.Contains(Analyze(text.Replace(" @prefer", "")).diagnostics, "both start with 'if'");
    }

    [TestMethod]
    public void ExplainsWhereAFollowingTokenComesFrom()
    {
        var (_, diagnostics) = Analyze("""
            keyword a b;
            S = T 'a';
            T = U;
            U = 'b' 'a'?;
            """);
        AreEqual("(4,9): error GG0201: LL(1) conflict: 'a' can start this optional item or follow it (U ends rule T, line 3; 'a' follows T in rule S, line 2)", diagnostics);
    }

    [TestMethod]
    public void PreferWithoutEffectIsAWarning()
    {
        var (_, diagnostics) = Analyze("""
            token N = [0-9]+;
            S = E F;
            E = l:E '+' r:E @Add prefer | v:N @V;
            F = N @prefer;
            """);
        AreEqual("""
            (3,5): warning GG0205: prefer has no effect: this alternative has no conflict to resolve
            (4,5): warning GG0205: prefer has no effect: this alternative has no conflict to resolve
            """, diagnostics);
    }

    /// <summary>
    /// <c>@prefer</c> on a Pratt operator: it continues the expression even when its token could
    /// follow the expression. On an operand: its optional item is entered (greedy).
    /// </summary>
    [TestMethod]
    public void PreferMakesOperatorsAndOptionalItemsGreedy()
    {
        var text = """
            token Id = [a-z]+;
            S = (Statement)*;
            Statement = value:Expr ';'?;
            Expr = left:Expr '-' right:Expr @Sub prefer
                 | '-' value:Expr @Neg
                 | name:Id arguments:Args? @Call prefer
                 | '(' value:Expr ')' @Group;
            Args = '(' Expr ')';
            """;
        AreEqual("", Analyze(text).diagnostics);
        var (_, diagnostics) = Analyze(text.Replace(" prefer", ""));
        StringAssert.Contains(diagnostics, "error GG0201: LL(1) conflict in the Pratt rule 'Expr': '-' can continue the expression (this operator) or follow it");
        StringAssert.Contains(diagnostics, "error GG0201: LL(1) conflict: '(' can start this optional item or follow it");
    }

    [TestMethod]
    public void LookaheadTakesPartInFirstAndFollow()
    {
        var (analysis, diagnostics) = Analyze("""
            token Id = [a-z]+;
            S = '{' (Statement)* '}';
            Statement = value:V (';' | &'}');
            V = Id;
            """);
        AreEqual("", diagnostics);
        AreEqual("CloseBraceToken SemicolonToken", Set(analysis.Follow("V")));
    }

    [TestMethod]
    public void LookaheadMisuseIsAnError()
    {
        var (_, diagnostics) = Analyze("""
            token Id = [a-z]+;
            S = '{' A B C D E '}';
            A = &'}' Id;
            E = Id (';' | &'}') Id;
            B = Id (&';')*;
            C = Id &(Id ';');
            D = Id &S;
            """);
        AreEqual("""
            (3,5): error GG0206: this lookahead (&) can never match: its tokens can't start what follows it
            (4,8): error GG0206: a lookahead (&) inside a group must be at the end of the sequence
            (5,8): error GG0206: a lookahead (&) can't be repeated or optional
            (6,8): error GG0206: a lookahead (&) stands for tokens: a token or a choice of tokens
            (7,8): error GG0206: a lookahead (&) stands for tokens: a token or a choice of tokens
            """, diagnostics);
    }
}
