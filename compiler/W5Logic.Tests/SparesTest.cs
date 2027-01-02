namespace W5Logic.Tests;

/// <summary>
/// Spare cards: <c>spare N;</c>, <c>func select_spares</c>, <c>spares($c)</c>, role values as
/// voting choices and in the faction filters: the diagnostics and the generated code.
/// </summary>
[TestClass]
public class SparesTest
{
    private const string Prelude = """
        faction Village;
        faction Wolves;
        phase P {
            func start { true }
            func next { phase P }
            func background { "b" }
            func theme { "#000000" }
        }
        win E { func check { empty(@character) } }
        character Wolf { faction Wolves; }

        """;

    private static CompileResult Compile(string text)
        => Compilation.Compile([("a.w5logic", Prelude + text)], new CompileOptions { Namespace = "Test" });

    /// <summary>The single error of the code and the source text it points at.</summary>
    private static (string Code, string Text) Error(string text)
    {
        var result = Compile(text);
        var errors = result.Diagnostics.Where(x => x.IsError).ToList();
        AreEqual(1, errors.Count, string.Join("\n", result.Diagnostics));
        var source = Prelude + text;
        return (errors[0].Code, source.Substring(errors[0].Span.Start, errors[0].Span.Length));
    }

    /// <summary>The code has errors, one of them with the code <paramref name="code"/>.</summary>
    private static void Errors(string code, string text)
    {
        var result = Compile(text);
        IsTrue(result.Diagnostics.Any(x => x.IsError && x.Code == code), string.Join("\n", result.Diagnostics));
    }

    private static string Code(string text)
    {
        var result = Compile(text);
        AreEqual("", string.Join("\n", result.Diagnostics.Where(x => x.IsError)));
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        return code;
    }

    [TestMethod]
    public void TheModeCountsTheSpareCards()
    {
        var code = Code("""
            mode M { character { Wolf, Thief, Copy } win { E } }
            abstract character Base { faction Village; spare 2; }
            character Thief : Base { }
            character Copy : Base { spare 1; }
            """);
        StringAssert.Contains(code, "\"Thief\" => 2,");
        StringAssert.Contains(code, "\"Copy\" => 1,");
        StringAssert.Contains(code, "public override Werewolf.Theme.Faction? GetDefaultFaction(Type role)");
    }

    [TestMethod]
    public void SpareIsGivenOnlyOnce()
        => AreEqual((DiagnosticCodes.InvalidForm, "spare 1;"), Error("""
            mode M { character { Wolf, Thief } win { E } }
            character Thief { faction Village; spare 2; spare 1; }
            """));

    [TestMethod]
    public void SpareNeedsAtLeastOneCard()
        => AreEqual((DiagnosticCodes.InvalidForm, "spare 0;"), Error("""
            mode M { character { Wolf, Thief } win { E } }
            character Thief { faction Village; spare 0; }
            """));

    [TestMethod]
    public void SelectSparesFiltersTheRolesByFaction()
    {
        var code = Code("""
            mode M { character { Wolf, Thief } win { E } }
            character Thief {
                faction Village;
                spare 2;
                func select_spares { @pool | filter($r, has_not_faction($r, faction Wolves)) }
            }
            """);
        StringAssert.Contains(code, "public override IEnumerable<Type>? SelectSpares(GameRoom game, IReadOnlyList<Type> pool)");
        StringAssert.Contains(code, "Werewolf.Theme.Tools.HasFaction(game, ");
    }

    [TestMethod]
    public void SelectSparesOnlyReadsTheGame()
        => AreEqual(DiagnosticCodes.Call, Error("""
            mode M { character { Wolf, Thief } win { E } }
            label L { target { mode } }
            character Thief {
                faction Village;
                spare 2;
                func select_spares { add(@game, label L); @pool }
            }
            """).Code);

    [TestMethod]
    public void AVotingOffersTheSpareCards()
    {
        var code = Code("""
            mode M { character { Wolf, Thief } win { E } }
            character Thief { faction Village; spare 2; }
            scene S {
                phase P;
                func start {
                    for let $t = @character | has_character(character Thief) {
                        spawn voting Choose with targets({$t}) with choices(spares($t));
                        if any(spares($t) | has_faction(faction Wolves)) { }
                    }
                }
            }
            voting Choose {
                target each;
                func voting_option { {} }
                func choice {
                    if let $role = @chosen_role { change_role(@target, $role); }
                }
                func empty { }
            }
            """);
        StringAssert.Contains(code, "new Werewolf.Theme.RoleOption(game, _x)");
        StringAssert.Contains(code, "Werewolf.Theme.Tools.Spares(");
        StringAssert.Contains(code, "var role = choice is Werewolf.Theme.RoleOption _roleOption");
    }

    [TestMethod]
    public void SpareHasAnUpperLimit()
        => AreEqual((DiagnosticCodes.InvalidForm, "spare 99999999999;"), Error("""
            mode M { character { Wolf, Thief } win { E } }
            character Thief { faction Village; spare 99999999999; }
            """));

    [TestMethod]
    public void SelectSparesWithoutSpareIsAWarning()
    {
        var result = Compile("""
            mode M { character { Wolf, Thief } win { E } }
            character Thief { faction Village; func select_spares { @pool } }
            """);
        AreEqual("", string.Join("\n", result.Diagnostics.Where(x => x.IsError)));
        IsTrue(result.Diagnostics.Any(x => x.Code == DiagnosticCodes.Unused && x.Message.Contains("select_spares")),
            string.Join("\n", result.Diagnostics));
    }

    [TestMethod]
    public void PoolIsOnlyKnownInSelectSpares()
        => AreEqual(DiagnosticCodes.Variable, Error("""
            mode M { character { Wolf, Thief } win { E } }
            character Thief { faction Village; spare 1; func create { if any(@pool) { } } }
            """).Code);

    [TestMethod]
    public void ChosenRoleIsOptional()
        => AreEqual(DiagnosticCodes.Type, Error("""
            mode M { character { Wolf, Thief } win { E } }
            character Thief { faction Village; spare 1; }
            voting V { target each; func voting_option { {} } func choice { change_role(@target, @chosen_role); } func empty { } }
            """).Code);

    [TestMethod]
    public void ChosenRoleIsNotKnownWithMultiEach()
        => Errors(DiagnosticCodes.Variable, """
            mode M { character { Wolf, Thief } win { E } }
            character Thief { faction Village; spare 1; }
            voting V { target multi_each; func voting_option { {} } func choice { if let $r = @chosen_role { } } func empty { } }
            """);

    [TestMethod]
    public void SparesNeedsACharacter()
        => AreEqual(DiagnosticCodes.Type, Error("""
            mode M { character { Wolf, Thief } win { E } }
            character Thief { faction Village; spare 1; func create { if any(spares(character Wolf)) { } } }
            """).Code);

    [TestMethod]
    public void ChoicesDontMixRolesAndCharacters()
        => AreEqual(DiagnosticCodes.Type, Error("""
            mode M { character { Wolf, Thief } win { E } }
            character Thief { faction Village; spare 1; }
            voting V { target each; func voting_option { {} } func choice { } func empty { } }
            scene S { phase P; func start { for let $t = @character { spawn voting V with targets({$t}) with choices({$t, character Wolf}); } } }
            """).Code);

    [TestMethod]
    public void VotingOptionDoesNotReturnRoles()
        => Errors(DiagnosticCodes.Type, """
            mode M { character { Wolf, Thief } win { E } }
            character Thief { faction Village; spare 1; }
            voting V { target each; func voting_option { {character Wolf} } func choice { } func empty { } }
            """);

    /// <summary>
    /// <c>@chosen_role</c> read in a lambda, in a template and in the choice of a base voting: the
    /// choice still gets its <c>role</c> variable.
    /// </summary>
    [TestMethod]
    [DataRow("if any(@character | filter($x, if let $r = @chosen_role { $r == character Wolf } else { false })) { }")]
    [DataRow("#take(@target)")]
    public void ChosenRoleIsFoundInNestedCode(string body)
    {
        var code = Code($$"""
            mode M { character { Wolf, Thief } win { E } }
            character Thief { faction Village; spare 1; }
            template func take($c) { if let $r = @chosen_role { change_role($c, $r); } }
            voting V { target each; func voting_option { {} } func choice { {{body}} } func empty { } }
            scene S { phase P; func start { for let $t = @character { spawn voting V with targets({$t}) with choices(spares($t)); } } }
            """);
        StringAssert.Contains(code, "var role = choice is Werewolf.Theme.RoleOption _roleOption");
    }

    [TestMethod]
    public void ChosenRoleIsFoundInABaseVoting()
    {
        var code = Code("""
            mode M { character { Wolf, Thief } win { E } }
            character Thief { faction Village; spare 1; }
            abstract voting Base { target each; func voting_option { {} } func choice { if let $r = @chosen_role { change_role(@target, $r); } } func empty { } }
            voting V : Base { }
            scene S { phase P; func start { for let $t = @character { spawn voting V with targets({$t}) with choices(spares($t)); } } }
            """);
        StringAssert.Contains(code, "var role = choice is Werewolf.Theme.RoleOption _roleOption");
    }

    [TestMethod]
    [DataRow("{}")]
    [DataRow("{character Wolf, character Thief}")]
    public void ChoicesAreEmptyOrLiteralRoles(string choices)
        => Code($$"""
            mode M { character { Wolf, Thief } win { E } }
            character Thief { faction Village; spare 1; }
            voting V { target each; func voting_option { {} } func choice { } func empty { } }
            scene S { phase P; func start { for let $t = @character { spawn voting V with targets({$t}) with choices({{choices}}); } } }
            """);

    [TestMethod]
    public void ADerivedCharacterInheritsSelectSpares()
    {
        var code = Code("""
            mode M { character { Wolf, Thief } win { E } }
            abstract character Base { faction Village; spare 2; func select_spares { @pool | has_faction(faction Village) } }
            character Thief : Base { }
            """);
        StringAssert.Contains(code, "\"Thief\" => 2,");
        StringAssert.Contains(code, "public override IEnumerable<Type>? SelectSpares(GameRoom game, IReadOnlyList<Type> pool)");
    }

    [TestMethod]
    public void ACharacterOutsideTheModeBringsNoSpares()
    {
        var code = Code("""
            mode M { character { Wolf, Thief } win { E } }
            character Thief { faction Village; spare 2; }
            character Lone { faction Village; spare 3; }
            """);
        StringAssert.Contains(code, "\"Thief\" => 2,");
        IsFalse(code.Contains("\"Lone\" =>"), code);
        IsFalse(code.Contains("role == typeof(Test.Character_Lone)") || code.Contains("role == typeof(Character_Lone)"), code);
    }

    [TestMethod]
    public void SpareIsAlsoAName()
        => Code("""
            mode M { character { Wolf, spare } win { E } }
            character spare { faction Village; spare 1; }
            label spare { target { character } }
            scene S { phase P; func start { let $spare = 1; if $spare == 1 { for let $c = @character { add($c, label spare); } } } }
            """);
}
