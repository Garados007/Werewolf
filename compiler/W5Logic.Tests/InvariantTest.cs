namespace W5Logic.Tests;

/// <summary>
/// The invariants (<c>invariant name { ... }</c>): the code the compiler writes for them, the
/// paths of their asserts and the comparison of an option with a character. The rules of the
/// binder are in the diagnostics snapshot <c>Semantics/Errors/invariants.w5logic</c>, the
/// runtime in the fixture <c>Basic/Invariants</c> of W5Logic.Fixtures.Tests.
/// </summary>
[TestClass]
public class InvariantTest
{
    private const string Phase = """
        phase P {
            func start { true }
            func next { phase P }
            func background { "b" }
            func theme { "#000000" }
        }

        """;

    private static CompileResult Compile(params (string Path, string Text)[] sources)
        => Compilation.Compile(sources, new CompileOptions { Namespace = "Test" });

    private static string Format(CompileResult result)
        => string.Join("\n", result.Diagnostics);

    [TestMethod]
    public void EachRealModeGetsItsInvariantsWithItsIfBranch()
    {
        var result = Compile(("a.w5logic", Phase + """
            mode A { character { C } }
            mode B { character { C, D } }
            character C { }
            character D { }
            invariant Roles {
                for let $c = @all_character {
                    #if (character D)
                        assert(role($c) == character C || role($c) == character D, "C or D", character = $c);
                    #else
                        assert(role($c) == character C, "only C", character = $c);
                    #end
                }
            }
            """));
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        // the mode classes run the invariants of their own class set
        StringAssert.Contains(code, "global::Test.A.Invariants.Check(game, report);");
        StringAssert.Contains(code, "global::Test.B.Invariants.Check(game, report);");
        var a = code[code.IndexOf("namespace Test.A", StringComparison.Ordinal)..code.IndexOf("namespace Test.B", StringComparison.Ordinal)];
        var b = code[code.IndexOf("namespace Test.B", StringComparison.Ordinal)..];
        StringAssert.Contains(a, "private static void Invariant_Roles(GameRoom game, Werewolf.Theme.InvariantReport _report)");
        StringAssert.Contains(a, "\"only C\"");
        IsFalse(a.Contains("\"C or D\"", StringComparison.Ordinal), a);
        StringAssert.Contains(b, "\"C or D\"");
        IsFalse(b.Contains("\"only C\"", StringComparison.Ordinal), b);
    }

    [TestMethod]
    public void WithoutInvariantsThereIsNoInvariantCode()
    {
        var result = Compile(("a.w5logic", Phase + "mode A { character { C } }\ncharacter C { }\n"));
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        IsFalse(code.Contains("Invariants", StringComparison.Ordinal), code);
        IsFalse(code.Contains("CheckInvariants", StringComparison.Ordinal), code);
    }

    [TestMethod]
    [DataRow("/repo/modes/group/logic/", "/repo/modes/group/logic/sub/b.w5logic", "sub/b.w5logic:2")]
    [DataRow("C:\\repo\\logic\\", "C:\\repo\\logic\\b.w5logic", "b.w5logic:2")]
    [DataRow("", "b.w5logic", "b.w5logic:2")]
    public void TheAssertNamesItsFileRelativeToTheSources(string root, string path, string location)
    {
        var result = Compile(
            (root + "a.w5logic", Phase),
            (path, "invariant I {\n    assert(true, \"m\");\n}\n"));
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        StringAssert.Contains(code, $"_report.Assert(game, true, \"I\", \"{location}\", \"m\")");
        CSharpCheck.Compiles(code);
    }

    [TestMethod]
    [DataRow(new[] { "a/b/c.w5logic", "a/b/d/e.w5logic" }, "a/b/")]
    [DataRow(new[] { "a\\b\\c.w5logic", "a/x.w5logic" }, "a/")]
    [DataRow(new[] { "/abs/c.w5logic" }, "/abs/")]
    [DataRow(new[] { "c.w5logic", "a/d.w5logic" }, "")]
    public void TheSourceRootIsTheFolderAllSourcesHaveInCommon(string[] paths, string root)
        => AreEqual(root, Compilation.SourceRoot(paths));

    [TestMethod]
    public void AnOptionComparesWithACharacter()
    {
        var result = Compile(("a.w5logic", Phase + """
            option O;
            character C { }
            voting V {
                func voting_option { @character }
                func choice {
                    if let $c = $character {
                        if $choice == $c { notify Same; }
                        if $c != $choice { notify Other; }
                    }
                    if $choice == option O { notify O; }
                    if $choice != option O { notify NotO; }
                }
                func empty { }
            }
            """));
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        StringAssert.Contains(code, "Werewolf.Theme.Tools.IsOptionOf(@choice, @c)");
        StringAssert.Contains(code, "!Werewolf.Theme.Tools.IsOptionOf(@choice, @c)");
        StringAssert.Contains(code, "@choice is Option_O)");
        StringAssert.Contains(code, "@choice is not Option_O)");
        CSharpCheck.Compiles(code);
    }

    [TestMethod]
    public void AValueComparesWithAComputedType()
    {
        var result = Compile(("a.w5logic", Phase + """
            character C { }
            character U { }
            invariant I {
                for let $c = @character {
                    for let $d = @character {
                        assert($c == role($d), "same role");
                        assert(role($d) != $c, "other role");
                        assert(role($c) in {character U, character C}, "known");
                        assert(seen_role($c, $d) == role($d), "seen");
                    }
                }
            }
            """));
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        StringAssert.Contains(code, "((@d).GetType()).IsInstanceOfType(@c)");
        StringAssert.Contains(code, "!((@d).GetType()).IsInstanceOfType(@c)");
        CSharpCheck.Compiles(code);
    }

    [TestMethod]
    public void OutsideOfAnInvariantItsVariableNamesAreFree()
    {
        var result = Compile(("a.w5logic", Phase + """
            label L { target { character } with int n; }
            template func t() { let $phase = 1; $phase + 1 }
            character C {
                func create {
                    let $scene = 2;
                    let $game_over = #t();
                    add($this, label L, n = $scene + $game_over);
                }
            }
            """));
        AreEqual("", Format(result));
        CSharpCheck.Compiles(result.Code.Single().Text);
    }

    [TestMethod]
    public void FlattenNeedsACollectionOfCollections()
    {
        var result = Compile(("a.w5logic", Phase + """
            label L { target { character } }
            character C { func create { flatten(1); add($this, label L); } }
            """));
        StringAssert.Contains(Format(result), "a.w5logic(8,29): error W5L1201: `flatten` needs a collection of collections");
    }

    [TestMethod]
    public void ACharacterArgumentIsNamedByItsKind()
    {
        var result = Compile(("a.w5logic", Phase + """
            character C { }
            invariant I {
                for let $c = @all_character {
                    assert(enabled($c), "enabled", character = $c, phase = $phase);
                }
            }
            """));
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        StringAssert.Contains(code, "new Werewolf.Theme.InvariantArgument(\"character\", @c)");
        StringAssert.Contains(code, "new Werewolf.Theme.InvariantArgument(\"phase\", @phase)");
        CSharpCheck.Compiles(code);
    }

    [TestMethod]
    public void AnInvariantChangesItsOwnVariables()
    {
        var result = Compile(("a.w5logic", Phase + """
            character C { }
            label L { target { character } }
            template func count($col) { length($col) }
            invariant I {
                let $enabled = 0;
                let $seen = @character;
                for let $c = @all_character {
                    if enabled($c) {
                        let $enabled = $enabled + 1;
                    }
                }
                assert($enabled == #count(@character), "count", $enabled, $seen | has(label L));
            }
            """));
        AreEqual("", Format(result));
        CSharpCheck.Compiles(result.Code.Single().Text);
    }
}
