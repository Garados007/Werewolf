namespace W5Logic.Tests;

/// <summary>
/// <c>change_role</c> and the label member <c>role_bound;</c>: the diagnostics of a wrong use and
/// the generated code.
/// </summary>
[TestClass]
public class RoleChangeTest
{
    private const string Phase = """
        phase P {
            func start { true }
            func next { phase P }
            func background { "b" }
            func theme { "#000000" }
        }
        mode M { character { A, B } }
        character A { }
        character B { }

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
    public void ARoleBoundLabelImplementsTheMarker()
    {
        var result = Compile("""
            abstract label Base { role_bound; }
            label Own { target { character } role_bound; }
            label Inherited : Base { target { character } }
            label Moves { target { character } }
            scene S {
                phase P;
                func start {
                    for let $c = @character {
                        add($c, label Own);
                        add($c, label Inherited);
                        add($c, label Moves);
                    }
                }
            }
            """);
        AreEqual("", string.Join("\n", result.Diagnostics.Where(x => x.IsError)));
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        StringAssert.Contains(code, "class Label_Own : Werewolf.Theme.Labels.ILabel, Werewolf.Theme.Labels.IRoleBoundLabel");
        StringAssert.Contains(code, "class Label_Inherited : Werewolf.Theme.Labels.ILabel, Werewolf.Theme.Labels.IRoleBoundLabel");
        StringAssert.Contains(code, "class Label_Moves : Werewolf.Theme.Labels.ILabel, Werewolf.Theme.Labels.ICharacterLabel");
    }

    [TestMethod]
    public void RoleBoundIsGivenOnlyOnce()
        => AreEqual((DiagnosticCodes.InvalidForm, "role_bound;"), Error("""
            label L { target { character } role_bound; role_bound; }
            """));

    [TestMethod]
    public void RoleBoundNeedsALabelOnCharacters()
        => AreEqual((DiagnosticCodes.InvalidForm, "L"), Error("""
            label L { target { mode } role_bound; }
            """));

    [TestMethod]
    public void AnAbstractRoleBoundLabelNeedsNoTarget()
        => IsFalse(Compile("""
            abstract label L { role_bound; }
            """).HasErrors);

    [TestMethod]
    public void ChangeRoleCallsTheEngine()
    {
        var result = Compile("""
            scene S {
                phase P;
                func start {
                    for let $c = @character | has_character(character A) {
                        change_role($c, character B);
                    }
                }
            }
            """);
        AreEqual("", string.Join("\n", result.Diagnostics.Where(x => x.IsError)));
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        StringAssert.Contains(code, "game.ChangeRole(");
    }

    [TestMethod]
    public void ChangeRoleNeedsTwoArguments()
        => AreEqual(DiagnosticCodes.Call, Error("""
            scene S {
                phase P;
                func start {
                    change_role(@character);
                }
            }
            """).Code);

    [TestMethod]
    public void ChangeRoleIsNotAllowedInAReadOnlyFunc()
        => IsTrue(Compile("""
            character C {
                func view {
                    change_role(@this, character B);
                    character C
                }
            }
            """).HasErrors);

    [TestMethod]
    public void AnInheritedRoleBoundNeedsALabelOnCharacters()
        => AreEqual((DiagnosticCodes.InvalidForm, "L2"), Error("""
            abstract label L0 { role_bound; }
            abstract label L1 : L0 { }
            label L2 : L1 { target { mode } }
            """));

    [TestMethod]
    public void ChangeRoleIsNotAllowedInAWinCheck()
        => AreEqual((DiagnosticCodes.Call, "change_role"), Error("""
            win W {
                func check {
                    for let $c = @character { change_role($c, character A); }
                    true
                }
            }
            """));

    [TestMethod]
    public void ChangeRoleIsNotAllowedInTheCreateOfACharacter()
        => AreEqual((DiagnosticCodes.Call, "change_role"), Error("""
            character C {
                func create { change_role(@this, character A); }
            }
            """));

    [TestMethod]
    public void ChangeRoleIsNotAllowedInALabelHook()
        => AreEqual((DiagnosticCodes.Call, "change_role"), Error("""
            label L {
                target { character }
                func attach_character { change_role(@target, character A); }
            }
            """));

    [TestMethod]
    public void ChangeRoleIsAllowedInTheCreateOfAVoting()
        => AreEqual("", string.Join("\n", Compile("""
            voting V {
                func create { for let $c = @character { change_role($c, character A); } }
                func voting_option { @character }
                func can_vote { true }
                func can_view { true }
                func choice { }
                func empty { }
            }
            scene S { phase P; func start { spawn voting V; } }
            """).Diagnostics.Where(x => x.IsError)));

    [TestMethod]
    public void ChangeRoleToARoleTheModeDoesNotListIsAnError()
        => AreEqual((DiagnosticCodes.Call, "character C"), Error("""
            character C { }
            scene S {
                phase P;
                func start { for let $c = @character { change_role($c, character C); } }
            }
            """));
}
