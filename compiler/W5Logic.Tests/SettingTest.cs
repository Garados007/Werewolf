namespace W5Logic.Tests;

/// <summary>
/// Mode settings: the diagnostics point at the right place, the info lists the settings of each
/// real mode, and the generated code compiles.
/// </summary>
[TestClass]
public class SettingTest
{
    private const string Phase = """
        phase P {
            func start { true }
            func next { phase P }
            func background { "b" }
            func theme { "#000000" }
        }
        character C {}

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
    public void ASettingCantBeNamedLikeAType()
    {
        // `bool`, `int` and `string` after `with` start the type of a new setting
        foreach (var type in new[] { "bool", "int", "string" })
        {
            var result = Compile($$"""
                abstract mode Base { with bool {{type}}x = true; }
                mode M : Base { character { C } with {{type}} = true; }
                """);
            IsTrue(result.Diagnostics.Any(x => x.IsError && x.Code.EndsWith("0002", StringComparison.Ordinal)), string.Join("\n", result.Diagnostics));
        }
    }

    [TestMethod]
    public void ASettingNamedLikeATypeIsWarned()
    {
        // the setting works in its mode, but no mode can change its default
        foreach (var type in new[] { "bool", "int", "string" })
        {
            var source = Phase + $"mode M {{ character {{ C }} with bool {type} = true; }}";
            var result = Compile($"mode M {{ character {{ C }} with bool {type} = true; }}");
            IsFalse(result.Diagnostics.Any(x => x.IsError), string.Join("\n", result.Diagnostics));
            var warning = result.Diagnostics.Single(x => x.Code == DiagnosticCodes.Setting);
            AreEqual(type, source.Substring(warning.Span.Start, warning.Span.Length));
        }
    }

    [TestMethod]
    public void AnUnknownSettingPointsAtItsName()
        => AreEqual((DiagnosticCodes.Setting, "rounds"), Error("""
            mode M { character { C } with bool flag = true; }
            label L { target { character } }
            scene S { phase P; func start { if setting(rounds) > 1 { for let $c = @character { add($c, label L); } } } }
            """));

    [TestMethod]
    public void TheRealModesThatLackASettingAreNamed()
    {
        var result = Compile("""
            mode One { character { C } with bool flag = true; }
            mode Two { character { C } }
            label L { target { character } }
            scene S { phase P; func start { if setting(flag) { for let $c = @character { add($c, label L); } } } }
            """);
        // the call gives no value in `Two`: its type errors follow
        var error = result.Diagnostics.Single(x => x.Code == DiagnosticCodes.Setting);
        StringAssert.EndsWith(error.Message, "(in the real mode `Two`)");
    }

    [TestMethod]
    public void AnIfOnTheModeNarrowsTheModes()
        => IsFalse(Compile("""
            mode One { character { C } with bool flag = true; }
            mode Two { character { C } }
            label L { target { character } }
            scene S {
                phase P;
                func start {
                    #if (mode One)
                    if setting(flag) { for let $c = @character { add($c, label L); } }
                    #end
                }
            }
            """).HasErrors);

    [TestMethod]
    public void TheInfoListsTheSettingsOfEachRealMode()
    {
        var result = Compile("""
            option A;
            option B;
            abstract mode Base {
                with int{1, } rounds = 2;
                with option{A, B} rule = option A;
                with string{"^x"} name = "x1";
                with character who;
            }
            mode One : Base { character { C } with rounds = 4; with bool flag = false; }
            mode Two : Base { character { C } }
            """);
        IsFalse(result.HasErrors, string.Join("\n", result.Diagnostics));
        var one = result.Info!.RealModes["One"].Settings;
        CollectionAssert.AreEqual(new[] { "rounds", "rule", "name", "who", "flag" }, one.Select(x => x.Name).ToArray());
        AreEqual(4L, one[0].Default);
        AreEqual(1L, one[0].Min);
        IsNull(one[0].Max);
        AreEqual("option", one[1].Type);
        AreEqual("A", one[1].Default);
        CollectionAssert.AreEqual(new[] { "A", "B" }, one[1].Options);
        CollectionAssert.AreEqual(new[] { "^x" }, one[2].Patterns);
        AreEqual("character", one[3].Type);
        IsNull(one[3].Default);
        var two = result.Info.RealModes["Two"].Settings;
        AreEqual(2L, two[0].Default);
        AreEqual(4, two.Count);
        // the options of an option setting are part of the mode, also without other use
        CollectionAssert.Contains(result.Info.RealModes["Two"].Options, "B");
    }

    [TestMethod]
    public void TheCodeOfEveryTypeCompiles()
    {
        var result = Compile("""
            option A;
            option B;
            mode M {
                character { C }
                with bool flag = true;
                with int{-5, 5} number = -1;
                with string{"^a", "b$"} text = "ab";
                with option{A, B} rule = option B;
                with character who;
            }
            label L {
                target { character }
                with int n;
                with string s;
            }
            scene S {
                phase P;
                func start {
                    for let $c = @character {
                        if setting(flag) && setting(rule) == option B {
                            add($c, label L, n = setting(number), s = setting(text));
                        }
                    }
                    if let $who = setting(who) {
                        add($who, label L, n = 0, s = "");
                    }
                }
            }
            """);
        IsFalse(result.HasErrors, string.Join("\n", result.Diagnostics));
        CSharpCheck.Compiles(result.Code.Single().Text);
    }

    [TestMethod]
    public void AStringEscapeIsReadInThePattern()
    {
        var result = Compile("""
            mode M { character { C } with string{"^\\d+\u0021$"} code = "12!"; }
            """);
        IsFalse(result.HasErrors, string.Join("\n", result.Diagnostics));
        CollectionAssert.AreEqual(new[] { "^\\d+!$" }, result.Info!.RealModes["M"].Settings[0].Patterns);
    }

    [TestMethod]
    public void SurrogateEscapesMakeOneCharacter()
    {
        var result = Compile("""
            mode M { character { C } with string{"^\uD83D\uDE00"} smile = "\uD83D\uDE00!"; }
            """);
        IsFalse(result.HasErrors, string.Join("\n", result.Diagnostics));
        CollectionAssert.AreEqual(new[] { "^\U0001F600" }, result.Info!.RealModes["M"].Settings[0].Patterns);
        CSharpCheck.Compiles(result.Code.Single().Text);
    }

    [TestMethod]
    public void AnOptionComparedInAVotingIsNoChoiceOfIt()
    {
        var result = Compile("""
            option A;
            option B;
            option Skip;
            mode M { character { C } with option{A, B} rule = option A; }
            voting V {
                func voting_option {
                    if setting(rule) == option B { {option Skip} } else { {} }
                }
                func can_vote { setting(rule) != option A }
                func choice { }
                func empty { }
            }
            """);
        IsFalse(result.HasErrors, string.Join("\n", result.Diagnostics));
        CollectionAssert.AreEqual(new[] { "Skip" }, result.Info!.Votings["V"].UsedOptions);
    }
}
