namespace W5Logic.Tests;

/// <summary>
/// Factions: the diagnostics of a wrong use point at the right place, and the generated code of
/// a mode with factions compiles.
/// </summary>
[TestClass]
public class FactionTest
{
    private const string Phase = """
        phase P {
            func start { true }
            func next { phase P }
            func background { "b" }
            func theme { "#000000" }
        }

        """;

    private static CompileResult Compile(string text)
        => Compilation.Compile([("a.w5logic", Phase + text)], new CompileOptions { Namespace = "Test" });

    /// <summary>The single error of the code and the source text it points at.</summary>
    private static (string Code, string Text) Error(string text)
    {
        var result = Compile(text);
        var errors = result.Diagnostics.Where(x => x.IsError).ToList();
        AreEqual(1, errors.Count, string.Join("\n", result.Diagnostics));
        var source = Phase + text;
        return (errors[0].Code, source.Substring(errors[0].Span.Start, errors[0].Span.Length));
    }

    [TestMethod]
    public void ACharacterOfAModeNeedsAFaction()
        => AreEqual((DiagnosticCodes.Faction, "B"), Error("""
            faction F;
            mode M { character { A, B } }
            character A { faction F; }
            character B { }
            """));

    [TestMethod]
    public void ACharacterNoModeDealsNeedsNoFaction()
        => IsFalse(Compile("""
            faction F;
            mode M { character { A } }
            character A { faction F; }
            character Hidden { }
            """).HasErrors);

    [TestMethod]
    public void TheFactionCanComeFromABase()
        => IsFalse(Compile("""
            faction F;
            mode M { character { A } }
            abstract character Base { faction F; }
            character A : Base { }
            """).HasErrors);

    [TestMethod]
    public void AFactionLineInAGroupWithoutFactionsIsAnError()
        => AreEqual((DiagnosticCodes.Faction, "F"), Error("""
            mode M { character { A } }
            character A { faction F; }
            """));

    [TestMethod]
    public void AFactionReferenceInAGroupWithoutFactionsIsAnError()
        => AreEqual((DiagnosticCodes.Faction, "F"), Error("""
            mode M { character { A } }
            character A { func create { let $f = faction F; notify character N({ @this }); } }
            """));

    [TestMethod]
    public void AFactionFunctionInAGroupWithoutFactionsIsAnError()
    {
        const string text = """
            mode M { character { A } }
            character A { func create { if has_not_faction(@this, faction_of(@this)) { notify X; } } }
            """;
        var result = Compile(text);
        var errors = result.Diagnostics.Where(x => x.IsError).ToList();
        AreEqual(
            "W5L1108 has_not_faction, W5L1108 faction_of",
            string.Join(", ", errors.Select(x => $"{x.Code} {(Phase + text).Substring(x.Span.Start, x.Span.Length)}")),
            string.Join("\n", result.Diagnostics));
    }

    [TestMethod]
    public void AFactionInALabelOfAGroupWithoutFactionsIsAnError()
        => AreEqual((DiagnosticCodes.Faction, "faction"), Error("""
            mode M { character { A } }
            character A { }
            label L { target { character } with faction side; }
            """));

    [TestMethod]
    public void AnUnknownFactionIsAnError()
        => AreEqual((DiagnosticCodes.UnknownReference, "G"), Error("""
            faction F;
            mode M { character { A } }
            character A { faction G; }
            """));

    [TestMethod]
    public void TwoFactionLinesAreAnError()
        => AreEqual((DiagnosticCodes.Faction, "faction G;"), Error("""
            faction F;
            faction G;
            character A { faction F; faction G; }
            """));

    [TestMethod]
    public void AShorthandHasNoCheck()
        => AreEqual((DiagnosticCodes.Faction, "check"), Error("""
            faction F;
            win W { faction F; func check { true } }
            """));

    [TestMethod]
    public void AShorthandHasNoHasOne()
        => AreEqual((DiagnosticCodes.Faction, "has_one"), Error("""
            faction F;
            win W { faction F; func has_one { @character } }
            """));

    [TestMethod]
    public void AnInheritedCheckOfAShorthandIsReportedAtTheWin()
        => AreEqual((DiagnosticCodes.Faction, "W"), Error("""
            faction F;
            abstract win Base { func check { true } }
            abstract win Other { func check { false } }
            win W : Base, Other { faction F; }
            """));

    [TestMethod]
    public void AShorthandBaseWithACheckIsReportedOnlyAtTheBase()
        => AreEqual((DiagnosticCodes.Faction, "check"), Error("""
            faction F;
            abstract win Base { faction F; func check { true } }
            win W : Base { }
            win X : Base { }
            """));

    [TestMethod]
    public void AnUnknownFactionReferenceIsOneError()
        => AreEqual((DiagnosticCodes.UnknownReference, "G"), Error("""
            faction F;
            mode M { character { A } }
            character A { faction F; func create { set_faction(@this, faction G); } }
            """));

    [TestMethod]
    public void AModeWithOnlyShorthandWinsIsAWarning()
    {
        var result = Compile("""
            faction F;
            mode M { character { A } win { W } }
            character A { faction F; }
            win W { faction F; }
            """);
        var warning = result.Diagnostics.Single();
        AreEqual(DiagnosticCodes.Faction, warning.Code);
        IsFalse(warning.IsError);
        AreEqual("M", (Phase + """
            faction F;
            mode M { character { A } win { W } }
            """).Substring(warning.Span.Start, warning.Span.Length));
        StringAssert.Contains(warning.Message, "No win of mode M has a check of its own");
    }

    [TestMethod]
    public void AModeWithAWinOfItsOwnCheckIsNoWarning()
        => AreEqual(0, Compile("""
            faction F;
            mode M { character { A } win { W, Empty } }
            character A { faction F; }
            win W { faction F; }
            win Empty { func check { empty(@character) } }
            """).Diagnostics.Count);

    [TestMethod]
    public void BasesWithDifferentFactionsAreAWarning()
    {
        var result = Compile("""
            faction F;
            faction G;
            mode M { character { A, B } }
            abstract character BF { faction F; }
            abstract character BG { faction G; }
            character A : BF, BG { }
            character B : BF, BG { faction G; }
            """);
        // the mode has no wins: that is another warning
        var warning = result.Diagnostics.Single(x => !x.Message.StartsWith("No win of mode"));
        AreEqual(DiagnosticCodes.Faction, warning.Code);
        IsFalse(warning.IsError);
        var source = Phase + """
            faction F;
            faction G;
            mode M { character { A, B } }
            abstract character BF { faction F; }
            abstract character BG { faction G; }
            character A
            """;
        AreEqual(source.Length - 1, warning.Span.Start);
        StringAssert.Contains(warning.Message, "different factions (F, G); it takes F");
    }

    [TestMethod]
    public void WinnerIsAFreeNameOutsideAShorthand()
    {
        var result = Compile("""
            mode M { character { A } win { W } }
            character A { func create { let $winner = 1; if $winner == 2 { enabled(@this, false); } } }
            win W { func check { false } func winner { let $winner = @character; $winner } }
            invariant I {
                let $winner = @winner;
                if let $w = @win {
                    assert(empty($winner) || $w == win W, "the win W", winner = $winner);
                }
            }
            """);
        AreEqual("", string.Join("\n", result.Diagnostics));
    }

    [TestMethod]
    public void ATemplateInlinedIntoAShorthandMayDeclareAnyName()
    {
        var result = Compile("""
            faction Wolves;
            mode M { character { A } win { W, E } }
            character A { faction Wolves; }
            template func t($c) { let $winner = $c; let $members = $winner; $members }
            win W { faction Wolves; func winner { #t(@members) } }
            win E { func check { empty(@character) } }
            """);
        AreEqual("", string.Join("\n", result.Diagnostics));
        CSharpCheck.Compiles(result.Code.Single().Text);
    }

    [TestMethod]
    public void TheOldNameOfTheMembersPointsToTheBuiltin()
    {
        var result = Compile("""
            faction Wolves;
            mode M { character { A } win { W } }
            character A { faction Wolves; }
            win W { faction Wolves; func winner { $winner } }
            """);
        StringAssert.Contains(string.Join("\n", result.Diagnostics), "Variable $winner not defined. Built-in variables start with `@`: `@members`");
    }

    [TestMethod]
    public void TheCodeOfAModeWithFactionsCompiles()
    {
        var result = Compile("""
            faction Village;
            faction Wolves;
            mode M { character { A, B } win { V, W, E } }
            character A { faction Village; }
            character B {
                faction Wolves;
                func view { if faction_of(@viewer) == faction Wolves { character B } else { character A } }
            }
            scene S {
                phase P;
                func start {
                    for let $c = @character | has_not_faction(faction Wolves) {
                        set_faction($c, faction Wolves);
                        add($c, label Side, side = faction_of($c));
                    }
                }
            }
            label Side { target { character } with faction side; }
            win V { faction Village; }
            win E { func check { empty(@character) } }
            win W { faction Wolves; func winner { @members | filter($x, has_faction($x, faction Wolves)) } }
            invariant OneSide {
                for let $c = @all_character {
                    assert(faction_of($c) in { faction Village, faction Wolves }, "known faction", character = $c);
                }
                if let $w = @win {
                    assert($w != win V || empty(@winner | has_not_faction(faction Village)), "the village wins alone");
                }
            }
            """);
        AreEqual("", string.Join("\n", result.Diagnostics));
        CSharpCheck.Compiles(result.Code.Single().Text);
    }
}
