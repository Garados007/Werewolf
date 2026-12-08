using W5Logic.GrammarGen;
using W5Logic.GrammarGen.Automata;
using W5Logic.GrammarGen.Reader;
using W5Logic.GrammarGen.Resolve;

namespace W5Logic.GrammarGen.Tests;

[TestClass]
public class AutomatonTest
{
    internal static (LexerAutomaton automaton, string diagnostics) Build(string text)
    {
        var diagnostics = new DiagnosticBag();
        var file = GrammarParser.Parse(text, diagnostics);
        var grammar = Resolver.Resolve(file, diagnostics);
        var automaton = LexerAutomaton.Build(grammar, diagnostics);
        return (automaton, ReaderTest.Diagnostics(diagnostics, text));
    }

    /// <summary>The tokens of a text as "Name:text" (bad tokens as "!:text").</summary>
    internal static string Lex(LexerAutomaton automaton, string input)
    {
        var parts = new List<string>();
        for (int pos = 0; pos < input.Length;)
        {
            var (token, length) = automaton.Dfa.Match(input, pos);
            parts.Add($"{(token < 0 ? "!" : automaton.Tokens[token].Name)}:{input.Substring(pos, length)}");
            pos += length;
        }
        return string.Join(" ", parts);
    }

    internal const string Language = """
        fragment Letter = [a-zA-Z_];
        token Ident = Letter (Letter | [0-9])*;
        token Int = [0-9]+;
        token Str = '"' (~["\\\n] | '\\' .)* '"';
        trivia Space = [ \t\r\n]+;
        trivia Line = '//' ~[\n]*;
        trivia Block = '/*' .*? '*/';
        keyword if else;
        contextual step;
        File = (Ident | Int | Str | 'if' | 'else' | 'step' | '=' | '==' | '/' | '*')*;
        """;

    [TestMethod]
    public void LongestMatchAndPriority()
    {
        var (automaton, diagnostics) = Build(Language);
        AreEqual("", diagnostics);
        AreEqual("IfKeyword:if Space:  Ident:iff Space:  ElseKeyword:else Space:  Ident:else2",
            Lex(automaton, "if iff else else2"));
        AreEqual("EqualsEqualsToken:== EqualsEqualsToken:== EqualsToken:=",
            Lex(automaton, "====="));
        AreEqual("Int:12 Ident:ab Space:  Str:\"x\\\"y\"", Lex(automaton, "12ab \"x\\\"y\""));
        AreEqual("Ident", automaton.ContextualBase["step"].Name);
    }

    [TestMethod]
    public void NonGreedyEndsAtTheShortestMatch()
    {
        var (automaton, _) = Build(Language);
        AreEqual("Block:/* a * / */ Space:  AsteriskToken:* SlashToken:/", Lex(automaton, "/* a * / */ */"));
        AreEqual("Line:// x /* y Space:\n Ident:z", Lex(automaton, "// x /* y\nz"));
    }

    [TestMethod]
    public void BadTokens()
    {
        var (automaton, _) = Build(Language);
        // unknown characters in a row form one bad token
        AreEqual("!:§§ Ident:x !:€", Lex(automaton, "§§x€"));
        // an unterminated string ends at the line break; an unterminated comment at the end
        AreEqual("!:\"abc Space:\n Ident:x", Lex(automaton, "\"abc\nx"));
        AreEqual("Ident:a !:/* never closed", Lex(automaton, "a/* never closed"));
    }

    [TestMethod]
    public void ReportsBadTokens()
    {
        var (_, diagnostics) = Build("""
            token A = 'x';
            token B = 'x';
            token C = 'y'*;
            keyword when;
            contextual each;
            File = A B C 'when' 'each';
            """);
        AreEqual("""
            (2,7): error GG0300: token 'B' is never produced: every text it matches is matched by a token with higher priority (keywords first, then file order)
            (3,7): error GG0301: token 'C' can match the empty text
            (5,12): error GG0302: the contextual keyword 'each' must be lexed as one token that is not a keyword (e.g. an identifier)
            """, diagnostics);
    }

    /// <summary>
    /// (a|b)*abb: 5 states after the subset construction, 4 after minimization (dragon book,
    /// examples 3.36 and 3.40).
    /// </summary>
    [TestMethod]
    public void DragonBookMinimization()
    {
        var (automaton, _) = Build("token T = ('a' | 'b')* 'a' 'b' 'b';\nFile = T;");
        AreEqual(5, automaton.Unminimized.StateCount);
        AreEqual(4, automaton.Dfa.StateCount);
        AssertMinimal(automaton.Dfa);
    }

    [TestMethod]
    public void MinimizedAutomatonIsMinimalAndEquivalent()
    {
        foreach (var grammar in new[]
        {
            Language,
            "token A = ('ab' | 'a' 'b'+ | 'abc');\ntoken B = 'a' [a-c]*;\nFile = (A | B)*;",
            "token N = [0-9]+ ('.' [0-9]+)?;\ntoken D = '.';\ntoken R = [0-9]+ '..';\nFile = (N | D | R)*;",
            "trivia C = '<!' .*? '!>' | '<' .*? '>';\ntoken X = [a-z<>!]+;\nFile = X*;",
        })
        {
            var (automaton, diagnostics) = Build(grammar);
            AreEqual("", diagnostics, grammar);
            IsTrue(automaton.Dfa.StateCount <= automaton.Unminimized.StateCount);
            AssertMinimal(automaton.Dfa);
            var random = new Random(42);
            var alphabet = "ab0129.<>!/*\"\\ \nxyzc€";
            for (int run = 0; run < 2000; run++)
            {
                var input = new string([.. Enumerable.Range(0, random.Next(1, 12)).Select(_ => alphabet[random.Next(alphabet.Length)])]);
                for (int pos = 0; pos < input.Length; pos++)
                {
                    var a = automaton.Dfa.Match(input, pos);
                    var b = automaton.Unminimized.Match(input, pos);
                    if (a.Token >= 0 || b.Token >= 0)
                        AreEqual(b, a, $"{grammar}\ninput {input} at {pos}");
                }
            }
        }
    }

    /// <summary>
    /// No two states of the automaton accept the same language: for every pair, a reachable
    /// pair of states with different accepted tokens exists (search on the product automaton).
    /// </summary>
    private static void AssertMinimal(Dfa dfa)
    {
        int Target(int s, int c) => s < 0 ? -1 : dfa.Next[s][c];
        int AcceptOf(int s) => s < 0 ? -2 : dfa.Accept[s];
        for (int p = 0; p < dfa.StateCount; p++)
        {
            for (int q = p + 1; q < dfa.StateCount; q++)
            {
                var seen = new HashSet<(int, int)> { (p, q) };
                var queue = new Queue<(int, int)>([(p, q)]);
                var distinguishable = false;
                while (queue.Count > 0 && !distinguishable)
                {
                    var (a, b) = queue.Dequeue();
                    if (AcceptOf(a) != AcceptOf(b))
                    {
                        distinguishable = true;
                        break;
                    }
                    for (int c = 0; c < dfa.Classes.Count; c++)
                    {
                        var next = (Target(a, c), Target(b, c));
                        if (next != (-1, -1) && seen.Add(next))
                            queue.Enqueue(next);
                    }
                }
                IsTrue(distinguishable, $"states {p} and {q} are equivalent");
            }
        }
    }

    /// <summary>
    /// A non-greedy token stops at its first match, other tokens go on: the longest match and
    /// the priority still decide (found by an adversarial review).
    /// </summary>
    [TestMethod]
    public void NonGreedyTokenDoesntStopOtherTokens()
    {
        var (first, _) = Build("token A = 'xy';\ntrivia B = 'x' .*? 'y';\nFile = A*;");
        AreEqual("A:xy", Lex(first, "xyzy").Split(' ')[0]);
        var (second, _) = Build("trivia B = '/*' .*? '*/';\ntoken O = '/*' [a-z*/]+;\nFile = O*;");
        AreEqual("O:/**/x", Lex(second, "/**/x"));
        AreEqual("B:/* */", Lex(second, "/* */"));
    }

    [TestMethod]
    public void TooManyStatesIsAnError()
    {
        // (a|b)* a (a|b){16}: the deterministic automaton has 2^17 states
        var text = "token T = ('a' | 'b')* 'a'" + string.Concat(Enumerable.Repeat(" ('a' | 'b')", 16)) + ";\nFile = T;";
        var (_, diagnostics) = Build(text);
        StringAssert.Contains(diagnostics, "error GG0303: the token patterns need more than 20000 automaton states");
    }
}
