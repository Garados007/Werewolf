namespace W5Logic.GrammarCheck.Tests;

/// <summary>
/// The check itself on small grammars: it finds conflicts in ambiguous grammars, accepts a
/// conflict only where a prefer asks for it, and maps Pratt rules, lookaheads and lists without
/// conflicts of its own.
/// </summary>
[TestClass]
public class ConflictDetectionTest
{
    private const string Tokens = """
        token Name = [a-z]+;
        trivia Space = [ \n]+;
        """;

    private static LalrResult Check(string rules, bool contextualAsNames = false)
    {
        var (bnf, preferredOperators) = BnfConverter.Convert(Tokens + "\n" + rules, contextualAsNames);
        var result = LalrCheck.Run(bnf, preferredOperators);
        AreEqual("", string.Join("\n", result.Errors));
        return result;
    }

    private static string Unexplained(LalrResult result)
        => string.Join("\n", result.Unexplained.Select(x => x.Text).Distinct().Order(StringComparer.Ordinal));

    private const string DanglingElse = """
        keyword if else;
        File = statements:Statement*;
        Statement^ = If | Call;
        If = 'if' condition:Name then:Statement ('else' else:Statement)? MARK;
        Call = name:Name ';';
        """;

    [TestMethod]
    public void DanglingElseIsAConflict()
    {
        var result = Check(DanglingElse.Replace(" MARK", ""));
        AreEqual("shift-reduce on 'else': shift, or reduce If:('else' Statement)? → ε", Unexplained(result));
    }

    [TestMethod]
    public void PreferMakesTheElseGreedy()
    {
        var result = Check(DanglingElse.Replace(" MARK", " @prefer"));
        AreEqual("", Unexplained(result));
        AreEqual(1, result.Conflicts.Count);
        AreEqual("prefer: greedy '('else' Statement)?' in If", result.Conflicts[0].ExplainedBy);
    }

    [TestMethod]
    public void AlternativesThatStartAlike()
    {
        var result = Check("""
            keyword x;
            File = value:Value;
            Value^ = A | B;
            A = 'x' name:Name;
            B = 'x' name:Name;
            """);
        AreEqual("reduce-reduce on end of input: reduce A → 'x' Name, or reduce B → 'x' Name", Unexplained(result));
    }

    [TestMethod]
    public void PreferOnAnAlternativeRestrictsTheLaterOnes()
    {
        const string rules = """
            keyword x;
            File = values:Value*;
            Value^ = A MARK | B;
            A = 'x' name:Name ';';
            B = 'x' name:Name ';' | name:Name ';';
            """;
        var plain = Check(rules.Replace(" MARK", ""));
        IsTrue(plain.Unexplained.Any(x => x.Text == "reduce-reduce on end of input: reduce A → 'x' Name ';', or reduce B → 'x' Name ';'"), Unexplained(plain));
        var preferred = Check(rules.Replace(" MARK", " @prefer"));
        IsFalse(preferred.Conflicts.Count > 0, string.Join("\n", preferred.Conflicts));
    }

    [TestMethod]
    public void PrattRuleHasNoConflicts()
    {
        var result = Check("""
            token Number = [0-9]+;
            File = value:Expr;
            Expr = left:Expr '!' @Factorial
                 | op:'-' value:Expr @Negate
                 | left:Expr '^' right:Expr @Power right
                 | left:Expr op:('*' | '/') right:Expr @Binary
                 | left:Expr op:('+' | '-') right:Expr @Binary
                 | left:Expr '==' right:Expr @Equal nonassoc
                 | value:Name @Variable
                 | value:Number @Number
                 | '(' value:Expr ')' @Group;
            """);
        IsFalse(result.Conflicts.Count > 0, string.Join("\n", result.Conflicts));
    }

    [TestMethod]
    public void PrefixLooserThanInfixIsRefused()
    {
        _ = ThrowsExactly<NotSupportedException>(() => Check("""
            File = value:Expr;
            Expr = left:Expr '*' right:Expr @Binary
                 | op:'-' value:Expr @Negate
                 | left:Expr '+' right:Expr @Binary
                 | value:Name @Variable;
            """));
    }

    [TestMethod]
    public void LookaheadBeforeTheClosingBrace()
    {
        var result = Check("""
            File = blocks:Block*;
            Block = '{' items:Item* '}';
            Item = value:Name (';' | &'}');
            """);
        IsFalse(result.Conflicts.Count > 0, string.Join("\n", result.Conflicts));
    }

    /// <summary>
    /// The <c>;</c> can be left out before each of the tokens: the item list gets a variant per
    /// token, also where the token comes from an optional item (<c>#else</c>).
    /// </summary>
    [TestMethod]
    public void LookaheadOnSeveralTokens()
    {
        const string rules = """
            File = blocks:Block*;
            Block = '{' items:Item* '}' | '#if' items:Item* else:Else? '#end';
            Else = '#else' items:Item*;
            Item = value:Name (';' | &('}' | '#else' | '#end'));
            """;
        var (bnf, preferredOperators) = BnfConverter.Convert(Tokens + "\n" + rules, false);
        var result = LalrCheck.Run(bnf, preferredOperators);
        AreEqual("", string.Join("\n", result.Errors));
        IsFalse(result.Conflicts.Count > 0, string.Join("\n", result.Conflicts));
        var productions = bnf.Reachable().SelectMany(x => x.Productions).Select(x => x.ToString()).ToList();
        CollectionAssert.Contains(productions, "Block → '{' Block:Item*@'}' '}'");
        CollectionAssert.Contains(productions, "Block → '#if' Block:Item*#2@'#else' Block:Else?&{'#else'} '#end'");
        CollectionAssert.Contains(productions, "Block → '#if' Block:Item*#2@'#end' '#end'");
        CollectionAssert.Contains(productions, "Else@'#end' → '#else' Else:Item*@'#end'");
        // the ;-less item only at the end of its list
        IsFalse(productions.Any(x => x.Contains("@'}' Item", StringComparison.Ordinal) || x.Contains("Item@'}' Item", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void SeparatedListsWithTrailingSeparator()
    {
        var result = Check("""
            File = lists:List*;
            List = '(' items:Name ** ',' ')' | '[' items:Name ++ ',' ']';
            """);
        IsFalse(result.Conflicts.Count > 0, string.Join("\n", result.Conflicts));
    }

    private const string ContextualStep = """
        contextual step;
        File = members:Member*;
        Member^ = Step | Call;
        Step = 'step' name:Name ';';
        Call = name:Name ';';
        """;

    /// <summary>
    /// <c>step;</c> is a call of the name <c>step</c>, but a recursive descent parser takes
    /// <c>step</c> as the keyword there. LR(1) sees no conflict (the next token decides), so only
    /// the overlap check finds it, and only when contextual keywords can be names.
    /// </summary>
    [TestMethod]
    public void ContextualKeywordWhereANameCanStand()
    {
        var reserved = Check(ContextualStep);
        IsFalse(reserved.Conflicts.Count > 0 || reserved.ContextualOverlaps.Count > 0);
        var names = Check(ContextualStep, contextualAsNames: true);
        IsFalse(names.Conflicts.Count > 0, string.Join("\n", names.Conflicts));
        AreEqual(1, names.ContextualOverlaps.Count, string.Join("\n", names.ContextualOverlaps));
        StringAssert.StartsWith(names.ContextualOverlaps[0], "'step' is a keyword and a name");
    }

    [TestMethod]
    public void ContextualKeywordWhereNoNameCanStand()
    {
        var names = Check("""
            contextual step;
            File = members:Member*;
            Member^ = Step | Call;
            Step = 'step' name:Name ';';
            Call = '(' name:Name ')';
            """, contextualAsNames: true);
        IsFalse(names.Conflicts.Count > 0 || names.ContextualOverlaps.Count > 0);
    }
}
