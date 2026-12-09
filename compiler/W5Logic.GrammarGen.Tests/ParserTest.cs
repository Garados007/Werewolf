using System.Text;
using W5Logic.GrammarGen.Sample.Calc;
using W5Logic.Syntax;

namespace W5Logic.GrammarGen.Tests;

/// <summary>
/// The generated parser of the sample language (compiler/W5Logic.GrammarGen.Sample).
/// </summary>
[TestClass]
public class ParserTest
{
    /// <summary>The tree as indented lines: <c>Kind</c> for nodes, <c>Kind 'text'</c> for tokens,
    /// with the field index in brackets.</summary>
    internal static string Dump(SyntaxNode root)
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

    private static string Errors(SyntaxTree tree)
        => string.Join("\n", tree.Diagnostics.Select(x => x.Format(tree.Lines)));

    [TestMethod]
    public void ParsesTheTree()
    {
        var tree = Parser.Parse("let x = 1 + 2 * (3 - y); /* c */ print -x;");
        AreEqual("", Errors(tree));
        AreEqual("""
            Program
              Let [0]
                LetKeyword 'let'
                Name [0] 'x'
                EqualsToken '='
                Sum [1]
                  Literal [0]
                    Number [0] '1'
                  PlusToken [1] '+'
                  Binary [2]
                    Literal [0]
                      Number [0] '2'
                    AsteriskToken [1] '*'
                    Group [2]
                      OpenParenToken '('
                      Sum [0]
                        Literal [0]
                          Number [0] '3'
                        MinusToken [1] '-'
                        Variable [2]
                          Name [0] 'y'
                      CloseParenToken ')'
                SemicolonToken ';'
              Print [0]
                Name 'print'
                Negate [0]
                  MinusToken [0] '-'
                  Variable [1]
                    Name [0] 'x'
                SemicolonToken ';'
              EndOfFile ''

            """, Dump(tree.Root));
    }

    [TestMethod]
    public void TypedViewWalkerAndDocs()
    {
        var tree = Parser.Parse("let x = 1 + 2; let y = x;");
        var program = (ProgramSyntax)SyntaxNodes.Wrap(tree.Root)!;
        var lets = program.Statements.OfType<LetSyntax>().ToList();
        AreEqual(2, lets.Count);
        AreEqual("x", lets[0].Name!.Text);
        var sum = (SumSyntax)lets[0].Value!;
        AreEqual("+", sum.Op!.Text);
        AreEqual("1", ((LiteralSyntax)sum.Left!).Value!.Text);
        IsInstanceOfType<VariableSyntax>(lets[1].Value);

        var walker = new CountingWalker();
        walker.Visit(tree.Root);
        AreEqual(3, walker.Literals + walker.Variables);

        StringAssert.Contains(GrammarDocs.Tree, "Let = name:Token value:Expr");
        CollectionAssert.Contains(GrammarDocs.Keywords, "let");
        CollectionAssert.Contains(GrammarDocs.ContextualKeywords, "print");
        StringAssert.Contains(GrammarDocs.Markdown, "## Rules");
    }

    private sealed class CountingWalker : SyntaxWalker
    {
        public int Literals, Variables;

        public override void VisitLiteral(LiteralSyntax node) => Literals++;

        public override void VisitVariable(VariableSyntax node) => Variables++;
    }

    [TestMethod]
    [DataRow("print 1 - 2 - 3;", "Print(Sum(Sum(1 - 2) - 3))")]
    [DataRow("print 1 - 2 * 3;", "Print(Sum(1 - Binary(2 * 3)))")]
    [DataRow("print -1 + 2;", "Print(Sum(Negate(- 1) + 2))")]
    [DataRow("print -1 * -2;", "Print(Binary(Negate(- 1) * Negate(- 2)))")]
    [DataRow("print - -1;", "Print(Negate(- Negate(- 1)))")]
    [DataRow("print (1 + 2) * 3;", "Print(Binary(Group(( Sum(1 + 2) )) * 3))")]
    public void Precedence(string text, string shape)
    {
        var tree = Parser.Parse(text);
        AreEqual("", Errors(tree));
        AreEqual(shape, Shape(tree.Root.ChildNodes().First()));
    }

    /// <summary>Nodes as <c>Kind(children)</c>, without the leaves that are just a token.</summary>
    private static string Shape(SyntaxNode node)
    {
        if (node.Kind is (int)SyntaxKind.Literal or (int)SyntaxKind.Variable)
            return node.ToString();
        var parts = node.Children.Where(x => x.Kind != (int)SyntaxKind.SemicolonToken && x.Kind != (int)SyntaxKind.Name)
            .Select(x => x is SyntaxNode n ? Shape(n) : ((SyntaxToken)x).Text);
        return $"{(SyntaxKind)node.Kind}({string.Join(" ", parts)})";
    }

    [TestMethod]
    [DataRow("let x = 1", "(1,10): error CALC0002: expected ';', found the end of the file")]
    [DataRow("let = 1;", "(1,5): error CALC0002: expected Name, found '='")]
    [DataRow("let x x = 1;", "(1,7): error CALC0003: unexpected 'x'")]
    [DataRow("let x = 1 § ;", "(1,11): error CALC0001: unexpected text '§'")]
    [DataRow("let x = ) ; print 2;", "(1,9): error CALC0002: expected Expr, found ')'")]
    [DataRow("let x = 1; ) ) print 2;", "(1,12): error CALC0003: unexpected ')'")]
    [DataRow("print 1 /* open", "(1,9): error CALC0001: unexpected text '/* open'")]
    [DataRow("let x = (1 + ;", "(1,14): error CALC0002: expected Expr, found ';'")]
    public void OneErrorPerMistake(string text, string error)
    {
        var tree = Parser.Parse(text);
        AreEqual(error, Errors(tree));
        AreEqual(text, tree.Root.ToFullString());
    }

    [TestMethod]
    [DataRow("forget a, b;", 2, "")]
    [DataRow("forget a;", 1, "")]
    [DataRow("forget a, b, ;", 2, "")]
    [DataRow("forget ;", 0, "(1,8): error CALC0002: expected Name, found ';'")]
    [DataRow("forget a b;", 1, "(1,10): error CALC0003: unexpected 'b'")]
    public void SeparatedList(string text, int count, string error)
    {
        var tree = Parser.Parse(text);
        AreEqual(error, Errors(tree));
        AreEqual(text, tree.Root.ToFullString());
        var forget = (ForgetSyntax)SyntaxNodes.Wrap(tree.Root.ChildNodes().First())!;
        // the separators are no part of the field
        AreEqual(count, forget.Names.Count(x => !x.IsMissing));
        IsTrue(forget.Names.All(x => x.Kind == (int)SyntaxKind.Name));
    }

    /// <summary>A missing <c>;</c> before a contextual keyword: the skip stops at the keyword, so
    /// the next statement stays.</summary>
    [TestMethod]
    public void MissingSemicolonBeforeAContextualKeyword()
    {
        var tree = Parser.Parse("let x = 1 print x;");
        AreEqual("(1,11): error CALC0002: expected ';', found 'print'", Errors(tree));
        var statements = ((ProgramSyntax)SyntaxNodes.Wrap(tree.Root)!).Statements.ToList();
        AreEqual(2, statements.Count);
        IsInstanceOfType<PrintSyntax>(statements[1]);
    }

    /// <summary>A closing token that an enclosing rule waits for is not deleted as "unexpected".</summary>
    [TestMethod]
    public void ClosingTokenOfTheEnclosingRuleStays()
    {
        var tree = Parser.Parse("print (1 + );");
        AreEqual("(1,12): error CALC0002: expected Expr, found ')'", Errors(tree));
        AreEqual("Print(Group(( Sum(1 +) )))", Shape(tree.Root.ChildNodes().First()));
    }

    /// <summary>Right-associative and postfix operators, compiled from a small grammar.</summary>
    [TestMethod]
    [DataRow("2 ^ 3 ^ 4", "Root(Power(Num(2) ^ Power(Num(3) ^ Num(4))))")]
    [DataRow("1 - 2 - 3", "Root(Sub(Sub(Num(1) - Num(2)) - Num(3)))")]
    [DataRow("3 ! ^ 2", "Root(Power(Fact(Num(3) !) ^ Num(2)))")]
    [DataRow("2 ^ 3 !", "Root(Power(Num(2) ^ Fact(Num(3) !)))")]
    [DataRow("1 - 2 !", "Root(Sub(Num(1) - Fact(Num(2) !)))")]
    [DataRow("3 ! !", "Root(Fact(Fact(Num(3) !) !))")]
    [DataRow("(1 - 2) !", "Root(Fact(Group(( Sub(Num(1) - Num(2)) )) !))")]
    public void RightAssociativeAndPostfix(string text, string shape)
    {
        var tree = Operators.Parse(text);
        AreEqual("", InMemoryParser.Errors(tree));
        AreEqual(shape, Operators.Shape(tree.Root));
    }

    private static InMemoryParser Operators => operators ??= new InMemoryParser("""
        token Number = [0-9]+;
        trivia Space = [ ]+;
        Root = value:Expr;
        Expr = value:Expr '!' @Fact
             | left:Expr '^' right:Expr @Power right
             | left:Expr '-' right:Expr @Sub
             | value:Number @Num
             | '(' value:Expr ')' @Group;
        """);

    private static InMemoryParser? operators;

    /// <summary>A lookahead <c>&amp;'}'</c>: the last statement of a block needs no <c>;</c>.</summary>
    [TestMethod]
    [DataRow("{ a; b }", 2, "")]
    [DataRow("{ a; b; }", 2, "")]
    [DataRow("{ }", 0, "")]
    [DataRow("{ a b }", 2, "(1,5): error SYN0002: expected ';', found 'b'")]
    [DataRow("{ a; b", 2, "(1,7): error SYN0002: expected ';', found the end of the file")]
    public void LookaheadForTheLastStatement(string text, int count, string error)
    {
        var tree = Blocks.Parse(text);
        AreEqual(error, InMemoryParser.Errors(tree));
        AreEqual(text, tree.Root.ToFullString());
        AreEqual(count, tree.Root.ChildNodes().Count());
    }

    private static InMemoryParser Blocks => blocks ??= new InMemoryParser("""
        token Id = [a-z]+;
        trivia Space = [ ]+;
        Block = '{' statements:Statement* '}';
        Statement = value:Id (';' | &'}');
        """);

    private static InMemoryParser? blocks;

    /// <summary>
    /// A statement that starts with <c>if</c> needs no <c>;</c> and is still an expression
    /// (leading lookahead + greedy <c>@prefer</c>); other expression statements need a <c>;</c>
    /// unless they are the last one.
    /// </summary>
    [TestMethod]
    [DataRow("{ if a { } b; c }", "Block({ IfStatement(If(if a { })) ExprStatement(Ref(b) ;) ExprStatement(Ref(c)) })", "")]
    [DataRow("{ if a { } - b }", "Block({ IfStatement(Sub(If(if a { }) - Ref(b))) })", "")]
    [DataRow("{ if a { }; -b }", "Block({ IfStatement(If(if a { }) ;) ExprStatement(Neg(- Ref(b))) })", "")]
    [DataRow("{ a - b c }", "Block({ ExprStatement(Sub(Ref(a) - Ref(b))) ExprStatement(Ref(c)) })", "(1,9): error SYN0002: expected ';', found 'c'")]
    public void StatementsLikeW5Logic(string text, string shape, string error)
    {
        var tree = Statements.Parse(text);
        AreEqual(error, InMemoryParser.Errors(tree));
        AreEqual(shape, Statements.Shape(tree.Root));
    }

    private static InMemoryParser Statements => statements ??= new InMemoryParser("""
        token Id = [a-z]+;
        trivia Space = [ ]+;
        keyword if;
        Block = '{' statements:Statement* '}';
        Statement^ = IfStatement @prefer | ExprStatement;
        IfStatement = &'if' value:Expr ';'?;
        ExprStatement = value:Expr (';' | &'}');
        Expr = left:Expr '-' right:Expr @Sub prefer
             | '-' value:Expr @Neg
             | 'if' cond:Id '{' '}' @If
             | value:Id @Ref;
        """);

    private static InMemoryParser? statements;

    [TestMethod]
    public void RecoveryKeepsTheFollowingStatements()
    {
        var tree = Parser.Parse("let x = ; let y = 2; print y;");
        AreEqual(1, tree.Diagnostics.Count);
        var program = (ProgramSyntax)SyntaxNodes.Wrap(tree.Root)!;
        AreEqual(3, program.Statements.Count());
        AreEqual("y", ((LetSyntax)program.Statements.ElementAt(1)).Name!.Text);
    }

    /// <summary>
    /// Deletes, duplicates and swaps tokens of valid programs at random: the parser never throws,
    /// ends, and the tree holds exactly the input text.
    /// </summary>
    [TestMethod]
    public void MutationFuzzer()
    {
        var sample = "let a = 1 + 2 * (b - 3); /* x */ print -a / (2 + c); let d = ((a));\nprint d;";
        var tokens = Lexer.Tokenize(sample).Where(x => x.Kind != SyntaxKind.EndOfFile)
            .Select(x => sample.Substring(x.Start, x.Length)).ToList();
        var random = new Random(3);
        for (int run = 0; run < 3000; run++)
        {
            var parts = tokens.ToList();
            for (int m = random.Next(1, 5); m > 0; m--)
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
            var text = string.Concat(parts);
            var tree = Parser.Parse(text);
            AreEqual(text, tree.Root.ToFullString(), text);
            IsTrue(tree.Diagnostics.Count <= parts.Count + 1, text);
        }
    }

    /// <summary>
    /// Nested too deep (more than the depth limit, and more than the stack allows): one error,
    /// the parser ends, the tree holds the text, and the next statement is parsed.
    /// </summary>
    [TestMethod]
    [Timeout(60000)]
    [DataRow("(", "1", ")")]
    [DataRow("(", "1", "")]
    [DataRow("(", "", "")]
    [DataRow("-", "1", "")]
    [DataRow("- (", "1", ")")]
    [DataRow("1 + ", "1", "")]
    [DataRow("1 * ", "1", "")]
    public void DeepNestingIsAnErrorNotACrash(string open, string inner, string close)
    {
        foreach (var count in new[] { 1000, 30000 })
        {
            var text = "print " + string.Concat(Enumerable.Repeat(open, count)) + inner + string.Concat(Enumerable.Repeat(close, count)) + ";\nprint 2;";
            var tree = Parser.Parse(text);
            AreEqual(text, tree.Root.ToFullString());
            StringAssert.Contains(Errors(tree), "error CALC0005: the text is nested too deep");
            IsTrue(tree.Diagnostics.Count <= 3, Errors(tree));
            IsInstanceOfType<PrintSyntax>(((ProgramSyntax)SyntaxNodes.Wrap(tree.Root)!).Statements.Last());
        }
    }

    /// <summary>Linear time: a long text parses quickly and without deep recursion.</summary>
    [TestMethod]
    public void LongInput()
    {
        var text = string.Concat(Enumerable.Range(0, 50000).Select(i => $"let v{i} = {i} * (v{i} + 1) - 2;\n"));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var tree = Parser.Parse(text);
        watch.Stop();
        AreEqual(0, tree.Diagnostics.Count);
        AreEqual(50001, tree.Root.ChildNodes().Count() + 1);
        IsTrue(watch.Elapsed < TimeSpan.FromSeconds(10), watch.Elapsed.ToString());
    }
}
