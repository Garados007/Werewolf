using System.Runtime.CompilerServices;

namespace W5Logic.GrammarCheck.Tests;

/// <summary>
/// Checks the w5logic grammar (<c>compiler/W5Logic.Core/w5logic.grammar</c>) with an independent
/// LR tool: the grammar is converted into plain BNF (<see cref="BnfConverter"/>) and Farkle's
/// LALR(1) builder must find no conflicts other than the ones the <c>prefer</c> marks resolve on
/// purpose. LALR(1) and the generator's LL(1) check are different algorithms, so this confirms
/// that the grammar is unambiguous independently of the generator's own analysis. Only the
/// syntax is checked; Farkle's lexer is not used (every token is a virtual terminal).
/// <para>How the constructs of the grammar format are mapped:</para>
/// <list type="number">
/// <item><b>Tokens.</b> Every keyword, punctuation literal and declared token is one terminal.
/// A contextual keyword is a terminal of its own. Our lexer reads it as a <c>Name</c>, and the
/// parser takes it as the keyword wherever a rule expects the keyword. So the check runs twice:
/// with the contextual keywords as reserved words, and with each <c>Name</c> replaced by
/// <c>Name|contextual = Name | 'target' | 'step' | …</c> (the word can also be a name
/// everywhere). The second run could still hide a place where a word can be both, because an LR
/// parser can decide that by the next token while our parser always takes the keyword. That run
/// also looks for such places directly in the LR table
/// (<see cref="LalrResult.ContextualOverlaps"/>): it must find none.</item>
/// <item><b>Pratt rule <c>Expr</c></b> → a stratified grammar, without any precedence
/// declarations (they could resolve conflicts silently). Level 0 holds the operands, level k
/// the operator alternative k in file order (1 = binds tightest, as in the generator) plus the
/// chain to level k - 1, and <c>Expr</c> itself is the loosest level. Infix
/// <c>E_k = E_k op E_k-1</c> (left), <c>E_k-1 op E_k</c> (<c>right</c>),
/// <c>E_k-1 op E_k-1</c> (<c>nonassoc</c>); prefix <c>op E_k</c>; postfix <c>E_k op</c>
/// (<c>Expr '|' PipeCall</c> is postfix: it ends with <c>PipeCall</c>). This accepts the same
/// expressions as the Pratt parser as long as every prefix operator binds tighter than every
/// infix operator; the converter refuses other Pratt rules.</item>
/// <item><b><c>prefer</c></b>, four uses, each with a test that it is needed
/// (<see cref="EveryPreferIsNeeded"/>):
/// <list type="bullet">
/// <item>On an alternative (<c>BlockExpressionStatement @prefer</c> in <c>Statement</c>): it
/// wins over the later alternatives on the tokens it can start with. Mapped exactly like
/// that: the later alternatives are restricted to inputs that don't start with those tokens
/// (<c>Statement → ExpressionStatement!{'for','if'}</c>, a copy of the rule whose expression
/// can't start with <c>if</c> or <c>for</c>). This leaves no conflict.</item>
/// <item>On a Pratt operator (<c>'+' | '-'</c>): the operator continues the expression even
/// if its token could follow it. In the LR table this is a shift-reduce conflict on
/// <c>-</c>, shift wanted, where the reduce ends the operand and builds a looser level of
/// <c>Expr</c> (after <c>if c { } - 1</c> the <c>- 1</c> could be a new statement).</item>
/// <item>The optional and repeated items of a <c>prefer</c> alternative are greedy
/// (<c>name:Name arguments:Arguments?</c>): a shift-reduce conflict on <c>(</c>, shift wanted,
/// where the reduce leaves the optional item empty. The same for the name of a type ref
/// (<c>kind:(…) name:Name?</c>): a shift-reduce conflict on <c>Name</c> (and on the
/// contextual keywords when they are names), shift wanted, where the reduce leaves the type
/// ref without its name (<c>character = $c</c> as the name of an argument).</item>
/// </list>
/// The last two stay conflicts in the table; <see cref="LalrCheck"/> marks each conflict with
/// the <c>prefer</c> it matches, and the test asserts the exact list of conflicts. A conflict
/// without such a <c>prefer</c> fails the test.</item>
/// <item><b>Lookahead <c>&amp;x</c></b> (zero width).
/// <list type="bullet">
/// <item>At the start with items after it
/// (<c>BlockExpressionStatement = &amp;('if' | 'for') value:Expr end:';'?</c>): a restriction
/// of FIRST: the rest of the sequence restricted to inputs that start with those tokens
/// (<c>Expr&amp;{'for','if'}</c>, a copy of the levels of <c>Expr</c> down to the operands
/// <c>If</c> and <c>For</c>).</item>
/// <item>At the end (<c>ExpressionStatement = value:Expr (';' | &amp;('}' | '#else' |
/// '#end'))</c>): the lookahead on several tokens is one zero-width form per token. For each
/// token <c>t</c>, a nonterminal that can end with <c>&amp;t</c> gets a variant <c>N@t</c> with
/// exactly those forms (the lookahead removed), and keeps only the other forms itself. The
/// variant is used where the input after it starts with <c>t</c>: in front of the literal
/// (<c>Block → '{' Statement*@'}' '}'</c>, <c>Statement*@'}' → Statement* Statement@'}'</c>,
/// <c>CondStatement → '#if' '(' Expr ')' Statement*@'#end' '#end'</c>), or in front of the
/// forms of the next symbols that start with <c>t</c> (<c>Statement*@'#else'
/// CondStatementElse?&amp;{'#else'} '#end'</c>, the optional item restricted to its forms that
/// start with <c>#else</c>). So the last statement before <c>}</c>, <c>#else</c> or <c>#end</c>,
/// and only that one, can omit the <c>;</c>, which is what the generated parser does: it accepts
/// the form exactly when the next token is one of the three.</item>
/// </list></item>
/// <item><b>Repetitions</b> → helper nonterminals: <c>x?</c> → <c>H = ε | x</c>, <c>x*</c> →
/// <c>H = ε | H x</c>, <c>x+</c> → <c>H = x | H x</c>, separated lists with an optional trailing
/// separator <c>x ** s</c> → <c>H = ε | L | L s</c> and <c>x ++ s</c> → <c>H = L | L s</c> with
/// <c>L = x | L s x</c>; groups <c>( … | … )</c> → a helper with one production per option.
/// Labels and node names don't change the syntax and are dropped.</item>
/// </list>
/// </summary>
[TestClass]
public class W5LogicGrammarCheckTest
{
    public TestContext TestContext { get; set; } = null!;

    private static string Root([CallerFilePath] string file = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    private static string Grammar => File.ReadAllText(Path.Combine(Root(), "compiler", "W5Logic.Core", "w5logic.grammar"));

    /// <summary>The conflicts of the LALR(1) table, each resolved by a prefer.</summary>
    private static readonly string[] expected =
    [
        "shift-reduce on '(': shift, or reduce Expr#0:Arguments? → ε  [prefer: greedy 'Arguments?' in Expr#0]",
        "shift-reduce on '-': shift, or reduce Expr#5 → Expr#4  [prefer on ('+' | '-') in Expr]",
        "shift-reduce on '-': shift, or reduce Expr#5 → Expr#4 Expr#5:('==' | '!=' | '<' | '<=' | '>' | '>=' | 'in') Expr#4  [prefer on ('+' | '-') in Expr]",
        "shift-reduce on '-': shift, or reduce Expr#5&{'for','if'} → Expr#4&{'for','if'}  [prefer on ('+' | '-') in Expr]",
        "shift-reduce on '-': shift, or reduce Expr#5&{'for','if'} → Expr#4&{'for','if'} Expr#5:('==' | '!=' | '<' | '<=' | '>' | '>=' | 'in') Expr#4  [prefer on ('+' | '-') in Expr]",
        "shift-reduce on Name: shift, or reduce Expr#0:Name? → ε  [prefer: greedy 'Name?' in Expr#0]",
    ];

    /// <summary>
    /// The contextual keywords that are also names: after a type keyword (<c>character</c>,
    /// <c>phase</c>, ...) the name of the type ref is taken greedily, like any other name.
    /// </summary>
    private static readonly string[] contextualNames =
        ["after", "auto", "before", "bool", "flag", "int", "role_bound", "spare", "step", "string", "target", "voters", "with"];

    /// <summary>
    /// The places where a contextual keyword is a keyword and a name: after <c>with</c> in a mode,
    /// <c>bool</c>, <c>int</c> and <c>string</c> start the type of a new setting, a name changes
    /// the default of an inherited one. The parser checks contextual keywords by their text first,
    /// so a setting can't be named <c>bool</c>, <c>int</c> or <c>string</c> (a syntax error).
    /// </summary>
    private static readonly string[] expectedOverlaps =
    [
        "'bool' is a keyword and a name after state N (Name|contextual → 'bool')",
        "'int' is a keyword and a name after state N (Name|contextual → 'int')",
        "'string' is a keyword and a name after state N (Name|contextual → 'string')",
    ];

    private static IEnumerable<string> Expected(bool contextualAsNames)
        => expected.Concat(contextualAsNames
            ? contextualNames.Select(x => $"shift-reduce on '{x}': shift, or reduce Expr#0:Name? → ε  [prefer: greedy 'Name?' in Expr#0]")
            : []);

    private LalrResult Check(string grammar, bool contextualAsNames)
    {
        var (bnf, preferredOperators) = BnfConverter.Convert(grammar, contextualAsNames);
        var result = LalrCheck.Run(bnf, preferredOperators);
        TestContext.WriteLine(result.Summary);
        foreach (var conflict in result.Conflicts)
            TestContext.WriteLine(conflict.ToString());
        return result;
    }

    [TestMethod]
    [DataRow(false, DisplayName = "contextual keywords reserved")]
    [DataRow(true, DisplayName = "contextual keywords also names")]
    public void OnlyThePreferConflicts(bool contextualAsNames)
    {
        var result = Check(Grammar, contextualAsNames);
        AreEqual("", string.Join("\n", result.Errors));
        AreEqual("", string.Join("\n", result.Unexplained), "conflicts that no prefer explains");
        AreEqual(string.Join("\n", Expected(contextualAsNames).Order(StringComparer.Ordinal)), string.Join("\n", result.Conflicts.Select(x => x.ToString()).Distinct().Order(StringComparer.Ordinal)));
        AreEqual(
            string.Join("\n", contextualAsNames ? expectedOverlaps : []),
            string.Join("\n", result.ContextualOverlaps.Select(x => System.Text.RegularExpressions.Regex.Replace(x, @"state \d+", "state N")).Order(StringComparer.Ordinal)));
    }

    /// <summary>
    /// Without any one of the four prefer marks the grammar has a conflict that nothing explains.
    /// </summary>
    [TestMethod]
    [DataRow("BlockExpressionStatement @prefer", "BlockExpressionStatement", "reduce-reduce on ';'")]
    [DataRow("@Binary prefer", "@Binary", "shift-reduce on '-'")]
    [DataRow("@NameRef prefer", "@NameRef", "shift-reduce on '('")]
    [DataRow("@TypeRef prefer", "@TypeRef", "shift-reduce on Name")]
    public void EveryPreferIsNeeded(string marked, string unmarked, string conflict)
    {
        var grammar = Grammar;
        var at = grammar.IndexOf(marked, StringComparison.Ordinal);
        IsTrue(at >= 0 && grammar.IndexOf(marked, at + 1, StringComparison.Ordinal) < 0, $"'{marked}' must be in the grammar once");
        var result = Check(grammar.Remove(at, marked.Length).Insert(at, unmarked), false);
        AreEqual("", string.Join("\n", result.Errors));
        IsTrue(result.Unexplained.Any(x => x.Text.StartsWith(conflict, StringComparison.Ordinal)), $"expected an unexplained {conflict}");
    }
}
