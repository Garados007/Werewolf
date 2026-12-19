namespace W5Logic.Tests;

/// <summary>
/// <c>#if</c> on the facts of a real mode and the class set of each real mode: the chosen branch
/// replaces the <c>#if</c> in the code of the mode, the classes of a mode are in its own
/// namespace, and a condition that is no fact of a mode is an error.
/// </summary>
[TestClass]
public class ModeConditionTest
{
    private const string Phase = """
        phase P {
            func next { phase P }
            func background { "b" }
            func theme { "#000000" }
        }

        """;

    /// <summary>A scene of phase P with <paramref name="statements"/> as its <c>start</c>.</summary>
    private static string Scene(string statements) => Phase + $$"""
        scene S {
            phase P;
            func start {
                {{statements}}
            }
        }

        """;

    private static CompileResult Compile(string text)
        => Compilation.Compile([("a.w5logic", text)], new CompileOptions { Namespace = "Test" });

    private static string Format(CompileResult result)
        => string.Join("\n", result.Diagnostics);

    private static string Errors(CompileResult result)
        => string.Join("\n", result.Diagnostics.Where(x => x.IsError));

    private const string NoModeTakes = "warning W5L1106: No real mode takes the";

    /// <summary>The code of the namespace <c>Test.&lt;mode&gt;</c>.</summary>
    private static string ModeCode(string code, string mode)
    {
        var start = code.IndexOf($"namespace Test.{mode}\n{{\n", StringComparison.Ordinal);
        IsTrue(start >= 0, code);
        var end = code.IndexOf("\nnamespace ", start + 1, StringComparison.Ordinal);
        return end < 0 ? code[start..] : code[start..end];
    }

    [TestMethod]
    public void ResolvesTheConditionForEachRealMode()
    {
        var result = Compile(Scene("""
            #if (F)
                notify InA;
            #else
                notify NotInA;
            #end
            """) + """
            mode A { flag { F } }
            mode B { }
            """);
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        var a = ModeCode(code, "A");
        var b = ModeCode(code, "B");
        StringAssert.Contains(a, "\"InA\"");
        IsFalse(a.Contains("NotInA", StringComparison.Ordinal), a);
        StringAssert.Contains(b, "\"NotInA\"");
        IsFalse(b.Contains("\"InA\"", StringComparison.Ordinal), b);
        // no runtime check of the mode
        IsFalse(code.Contains("if (", StringComparison.Ordinal) && code.Contains("Mode_A)", StringComparison.Ordinal), code);
    }

    [TestMethod]
    public void TheModeClassesAreInTheGroupNamespace()
    {
        var result = Compile(Phase + """
            character C { }
            mode A { character { C } }
            mode B { character { C } }
            """);
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        StringAssert.Contains(code, "namespace Test\n{\npublic sealed class Mode_A : GameMode");
        StringAssert.Contains(code, "\"C\" => new global::Test.A.Character_C(this),");
        StringAssert.Contains(code, "\"C\" => new global::Test.B.Character_C(this),");
        StringAssert.Contains(ModeCode(code, "A"), "public sealed class Character_C");
        StringAssert.Contains(ModeCode(code, "B"), "public sealed class Character_C");
        AreEqual("A B", string.Join(" ", result.Info!.RealModes.Keys));
    }

    [TestMethod]
    public void WithoutANamespaceTheModeClassesAreGlobal()
    {
        var result = Compilation.Compile([("a.w5logic", Phase + "mode A { }\n")]);
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        StringAssert.Contains(code, "using Werewolf.Theme;\n\npublic sealed class Mode_A : GameMode");
        StringAssert.Contains(code, "namespace A\n{\npublic sealed class Phase_P : Phase");
    }

    [TestMethod]
    [DataRow("mode A", true)]
    [DataRow("mode B", false)]
    [DataRow("mode Base", true)]
    [DataRow("character C", true)]
    [DataRow("character D", false)]
    [DataRow("win W", true)]
    [DataRow("F", true)]
    [DataRow("G", false)]
    [DataRow("true", true)]
    [DataRow("false", false)]
    [DataRow("!F", false)]
    [DataRow("F && G", false)]
    [DataRow("F || G", true)]
    [DataRow("!(F && G) && character C", true)]
    public void EvaluatesTheFactsOfTheMode(string condition, bool expected)
    {
        var result = Compile(Scene($"#if ({condition}) notify Yes; #else notify No; #end") + """
            character C { }
            character D { }
            win W { func check { false } }
            abstract mode Base { flag { F } }
            mode A : Base { character { C } win { W } }
            mode B { flag { G } }
            """);
        AreEqual("", Errors(result));
        var a = ModeCode(result.Code.Single().Text, "A");
        StringAssert.Contains(a, expected ? "\"Yes\"" : "\"No\"");
        IsFalse(a.Contains(expected ? "\"No\"" : "\"Yes\"", StringComparison.Ordinal), a);
    }

    [TestMethod]
    public void TheChosenBranchReplacesTheIf()
    {
        // the last statement of the branch is the value of the func; a `let` of the branch is
        // visible after it; #if nests
        var result = Compile(Phase + """
            phase Q {
                func start {
                    #if (F)
                        let $x = true;
                    #else
                        let $x = false;
                    #end
                    #if (mode A)
                        #if (!F) false #else $x #end
                    #else
                        false
                    #end
                }
                func next { phase P }
                func background { "b" }
                func theme { "#000000" }
            }
            mode A { flag { F } }
            """);
        // the nested #if is reached by the modes of its branch only
        AreEqual($"""
            a.w5logic(8,14): {NoModeTakes} `#else` branch of this condition: its code is never used.
            a.w5logic(13,14): {NoModeTakes} `#else` branch of this condition: its code is never used.
            a.w5logic(14,18): {NoModeTakes} `#if` branch of this condition: its code is never used.
            """.Replace("\r", "", StringComparison.Ordinal), Format(result));
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        var start = code[code.IndexOf("public static bool IsStartPhase", code.IndexOf("class Phase_Q", StringComparison.Ordinal), StringComparison.Ordinal)..];
        start = start[..start.IndexOf("\n    }\n", StringComparison.Ordinal)];
        StringAssert.Contains(start, "var @x = (true);");
        StringAssert.Contains(start, "return @x;");
        IsFalse(start.Contains("false", StringComparison.Ordinal), start);
    }

    [TestMethod]
    public void AnIfInATemplateCalledThroughAPipeIsResolvedForEachMode()
    {
        // the pipe calls the template for each element: as a statement and with a value
        var result = Compile(Scene("""
            @character | #mark();
            if (length({ 10, 20 } | #shift()) == 2) {
                notify Shifted;
            }
            """) + """
            label Kissed { target { character } }
            label Marked { target { character } }
            template func mark($c) {
                #if (F)
                    add($c, label Kissed);
                #else
                    add($c, label Marked);
                #end
            }
            template func shift($x) {
                #if (mode A) $x + 1 #else $x + 2 #end
            }
            mode A { flag { F } }
            mode B { }
            """);
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        var a = ModeCode(code, "A");
        var b = ModeCode(code, "B");
        StringAssert.Contains(a, "new Label_Kissed()");
        IsFalse(a.Contains("new Label_Marked()", StringComparison.Ordinal), a);
        StringAssert.Contains(b, "new Label_Marked()");
        IsFalse(b.Contains("new Label_Kissed()", StringComparison.Ordinal), b);
        StringAssert.Contains(a, "+ 1L)");
        IsFalse(a.Contains("+ 2L)", StringComparison.Ordinal), a);
        StringAssert.Contains(b, "+ 2L)");
        IsFalse(b.Contains("+ 1L)", StringComparison.Ordinal), b);
    }

    [TestMethod]
    public void WithoutARealModeEveryFactIsFalse()
    {
        var result = Compile(Scene("#if (F || true) notify Yes; #else notify No; #end") + "abstract mode M { flag { F } }\n");
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        StringAssert.Contains(code, "\"Yes\"");
        IsFalse(code.Contains("\"No\"", StringComparison.Ordinal), code);
        StringAssert.Contains(code, "namespace Test;");
    }

    [TestMethod]
    public void OnlyTheChosenBranchIsTypeChecked()
    {
        var text = Scene("#if (G) let $x = 1 + true; #end") + "abstract mode Other { flag { G } }\nmode A { }\n";
        AreEqual("", Errors(Compile(text)));

        var result = Compile(text + "mode B : Other { }\nmode C { }\n");
        var diagnostics = result.Diagnostics.Where(x => x.IsError).ToList();
        IsTrue(diagnostics.Count > 0, Format(result));
        foreach (var diagnostic in diagnostics)
            StringAssert.EndsWith(diagnostic.Message, " (in the real mode `B`)");
    }

    [TestMethod]
    public void AnErrorOfAllModesIsReportedOnce()
    {
        var result = Compile(Scene("let $x = 1 + true;") + "mode A { }\nmode B { }\n");
        IsTrue(result.HasErrors);
        IsFalse(Format(result).Contains("real mode", StringComparison.Ordinal), Format(result));
        AreEqual(result.Diagnostics.Count, result.Diagnostics.Distinct().Count());
    }

    [TestMethod]
    public void BothBranchesAreBound()
    {
        // a binder error in a branch that no mode chooses
        var result = Compile(Scene("#if (false) let $y = 99999999999999999999; #end") + "mode A { }\n");
        StringAssert.Contains(Format(result), "error W5L1002: The integer 99999999999999999999 is out of range");
    }

    [TestMethod]
    public void TheInfoListsTheElementsOfEachMode()
    {
        var result = Compile(Scene("""
            #if (character C)
                spawn voting V;
                notify character Seen(@character);
            #end
            """) + """
            character C { }
            character D { }
            character Unknown { }
            label L { target { character } }
            voting V {
                target all;
                func targets { @character | has(label L) }
                func choice { }
                func empty { }
            }
            win W { func check { false } func winner { @character | has_character(character Unknown) } }
            mode A { character { C } win { W } }
            mode B { character { D } }
            """);
        AreEqual("", Format(result));
        var info = result.Info!;
        AreEqual("C D Unknown", string.Join(" ", info.Characters));
        AreEqual("V", string.Join(" ", info.Votings.Keys));
        AreEqual("Seen", string.Join(" ", info.PlayerNotification));
        var a = info.RealModes["A"];
        AreEqual("C Unknown", string.Join(" ", a.Characters));
        AreEqual("V", string.Join(" ", a.Votings.Keys));
        AreEqual("L", string.Join(" ", a.Labels.Keys));
        AreEqual("Seen", string.Join(" ", a.PlayerNotification));
        AreEqual("P", string.Join(" ", a.Phases));
        AreEqual("S", string.Join(" ", a.Scenes));
        var b = info.RealModes["B"];
        AreEqual("D", string.Join(" ", b.Characters));
        AreEqual("", string.Join(" ", b.Votings.Keys));
        AreEqual("", string.Join(" ", b.Labels.Keys));
        AreEqual("", string.Join(" ", b.PlayerNotification));
        AreEqual("S", string.Join(" ", b.Scenes));
    }

    [TestMethod]
    public void EachModeHasOnlyTheClassesItUses()
    {
        var result = Compile(Scene("""
            #if (character C)
                spawn voting V;
            #end
            """) + """
            character C { }
            character D { }
            option O;
            option Unused;
            label L { target { character } }
            voting V {
                target all;
                func voting_option { { option O } }
                func choice { for let $c = @character { add($c, label L); } }
                func empty { }
            }
            win W { func check { false } }
            win NoMode { func check { false } }
            mode A { character { C } win { W } }
            mode B { character { D } }
            """);
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        static List<string> Classes(string code)
            => [.. code.Split('\n')
                .Where(x => x.StartsWith("public ", StringComparison.Ordinal) && x.Contains(" class ", StringComparison.Ordinal))
                .Select(x => x.Split(' ').SkipWhile(y => y != "class").ElementAt(1))
                .Order(StringComparer.Ordinal)];
        // the phases and scenes of the group, the characters and wins of the mode, and what
        // their code names: A spawns the voting, which names the option and the label
        AreEqual("Character_C Label_L Option_O Phase_P Scene_S Voting_V Win_W", string.Join(" ", Classes(ModeCode(code, "A"))));
        AreEqual("Character_D Phase_P Scene_S", string.Join(" ", Classes(ModeCode(code, "B"))));
        // the info lists the same elements
        var a = result.Info!.RealModes["A"];
        AreEqual("C L O V", string.Join(" ", a.Characters.Concat(a.Labels.Keys).Concat(a.Options).Concat(a.Votings.Keys)));
        var b = result.Info.RealModes["B"];
        AreEqual("D", string.Join(" ", b.Characters.Concat(b.Labels.Keys).Concat(b.Options).Concat(b.Votings.Keys)));
    }

    [TestMethod]
    public void AModeUsesWhatItsInvariantsName()
    {
        var result = Compile(Phase + """
            label L { target { character } }
            label Unused { target { character } }
            invariant I {
                for let $c = @all_character | has(label L) {
                    assert(false, "has L", character = $c);
                }
            }
            mode A { }
            """);
        AreEqual("", Format(result));
        AreEqual("L Unused", string.Join(" ", result.Info!.Labels.Keys));
        AreEqual("L", string.Join(" ", result.Info.RealModes["A"].Labels.Keys));
    }

    /// <summary>The error and its place: the text <paramref name="at"/> in the source.</summary>
    [TestMethod]
    [DataRow("character X", "X", "W5L1105", "`#if` tests the character `X`, but there is no character `X`.")]
    [DataRow("mode X", "X", "W5L1105", "`#if` tests the mode `X`, but there is no mode `X`.")]
    [DataRow("win X", "X", "W5L1105", "`#if` tests the win `X`, but there is no win `X`.")]
    [DataRow("X", "X", "W5L1105", "No mode sets the flag `X` (`flag { X }` in a mode).")]
    [DataRow("!C", "C", "W5L1105", "No mode sets the flag `C`. To test the character, write `character C`.")]
    [DataRow("phase P", "phase P", "W5L1106", "A mode doesn't list its phases: `#if` can't test `phase P`.")]
    [DataRow("F && any(@character)", "any(@character)", "W5L1106", "`#if` tests facts of the real mode, not values of a game.")]
    [DataRow("F == true", "F == true", "W5L1106", "`#if` tests facts of the real mode, not values of a game.")]
    public void ReportsConditionsThatAreNoFacts(string condition, string at, string code, string message)
    {
        var text = Scene($"#if ({condition}) notify Yes; #end") + "character C { }\nmode A { flag { F } }\n";
        var result = Compile(text);
        var diagnostic = result.Diagnostics.Single();
        AreEqual(code, diagnostic.Code, Format(result));
        StringAssert.StartsWith(diagnostic.Message, message);
        var start = text.IndexOf("#if (", StringComparison.Ordinal) + 5 + condition.IndexOf(at, StringComparison.Ordinal);
        AreEqual(new Syntax.TextSpan(start, at.Length), diagnostic.Span);
        AreEqual(0, result.Code.Count);
    }

    [TestMethod]
    [DataRow("mode Phase { }", "Phase", "the generated code uses the name `Phase`")]
    [DataRow("mode System { }", "System", "the generated code uses the name `System`")]
    [DataRow("mode Werewolf { }", "Werewolf", "the generated code uses the name `Werewolf`")]
    [DataRow("mode class { }", "class", "can't have the name of a C# keyword")]
    [DataRow("mode __arglist { }", "__arglist", "can't have the name of a C# keyword")]
    [DataRow("mode B { }\nmode Mode_B { }", "Mode_B", "the generated code uses the name `Mode_B`")]
    public void ReportsModeNamesThatCantBeANamespace(string modes, string name, string message)
    {
        var text = Phase + modes + "\n";
        var result = Compile(text);
        var diagnostic = result.Diagnostics.Single();
        AreEqual("W5L1107", diagnostic.Code, Format(result));
        StringAssert.Contains(diagnostic.Message, message);
        AreEqual(new Syntax.TextSpan(text.IndexOf($"mode {name} ", StringComparison.Ordinal) + 5, name.Length), diagnostic.Span);
        AreEqual(0, result.Code.Count);
        IsNull(result.Info);
    }

    [TestMethod]
    public void ModeNamesTheCodeDoesNotUseCompile()
    {
        var result = Compile(Phase + "character C { }\nmode step { character { C } }\nmode Plain { }\n");
        AreEqual("", Format(result));
        CSharpCheck.Compiles(result.Code.Single().Text);
    }

    /// <summary>
    /// Names of members, parameters and locals of the mode class: the mode class names the
    /// classes of a mode with the full namespace.
    /// </summary>
    [TestMethod]
    [DataRow("Users", "LanguageTheme", "ToString")]
    [DataRow("phases", "game", "events", "_")]
    [DataRow("type", "count", "error", "name")]
    public void ModeNamesOfMembersOfTheModeClassCompile(params string[] names)
    {
        var text = Phase + "character C { }\nwin W { func check { false } }\nevent E { target now { step s { } } }\n"
            + string.Concat(names.Select(x => $"mode {x} {{ character {{ C }} win {{ W }} }}\n"));
        var result = Compile(text);
        AreEqual("", Format(result));
        CSharpCheck.Compiles(result.Code.Single().Text);

        result = Compilation.Compile([("a.w5logic", text)]);
        AreEqual("", Format(result));
        CSharpCheck.Compiles(result.Code.Single().Text);
    }

    [TestMethod]
    public void TheNamesOfABranchNoModeTakesAreChecked()
    {
        var text = Scene("""
            #if (character Wolf)
                no_such_function(label Nope);
                spawn voting NoVoting;
                notify sequence NoSequence Id;
                let $x = @character | no_such_pipe() | #no_template();
                Unknown;
            #end
            """) + "character V { }\ncharacter Wolf { }\nmode A { character { V } }\n";
        var result = Compile(text);
        IsTrue(result.HasErrors);
        var expected = new (string Code, string At, string Message)[]
        {
            ("W5L1106", "character Wolf", "No real mode takes the `#if` branch of this condition: its code is never used."),
            ("W5L1105", "no_such_function", "Function `no_such_function` not defined"),
            ("W5L1105", "Nope", "Label Nope not found"),
            ("W5L1105", "NoVoting", "Voting NoVoting not found"),
            ("W5L1105", "NoSequence", "Sequence NoSequence not found"),
            ("W5L1105", "no_such_pipe", "Function `no_such_pipe` not defined"),
            ("W5L1105", "#no_template", "Template `#no_template` not defined."),
            ("W5L1105", "Unknown", "Name Unknown not found"),
        };
        AreEqual(expected.Length, result.Diagnostics.Count, Format(result));
        foreach (var (code, at, message) in expected)
        {
            var diagnostic = result.Diagnostics.SingleOrDefault(x => x.Message == message);
            IsNotNull(diagnostic, Format(result));
            AreEqual(code, diagnostic.Code);
            AreEqual(new Syntax.TextSpan(text.IndexOf(at, StringComparison.Ordinal), at.Length), diagnostic.Span);
        }
    }

    [TestMethod]
    public void TheNamesOfABranchNoModeTakesCanBeFound()
    {
        // the templates of the element and its bases and at the root, the elements and functions
        var result = Compile(Phase + """
            template func root() { 1 }
            abstract scene Base {
                template func inBase() { 2 }
            }
            label L { target { character } }
            character V { }
            scene S : Base {
                phase P;
                func start {
                    #if (false)
                        let $x = #root() + #inBase();
                        let $y = any(@character | has(label L));
                        spawn voting Vote;
                        notify x;
                    #end
                }
            }
            voting Vote {
                target all;
                func choice { }
                func empty { }
            }
            mode A { character { V } }
            """);
        AreEqual("", Errors(result));
        StringAssert.Contains(Format(result), NoModeTakes);
    }

    [TestMethod]
    public void WithoutARealModeNoBranchIsReported()
    {
        // a group without a real mode takes the #else branches; its names are still checked
        var result = Compile(Scene("#if (F) notify Yes; #else notify No; #end") + "abstract mode M { flag { F } }\n");
        AreEqual("", Format(result));

        var text = Scene("#if (F) spawn voting Nope; #end") + "abstract mode M { flag { F } }\n";
        result = Compile(text);
        var diagnostic = result.Diagnostics.Single();
        AreEqual("W5L1105", diagnostic.Code, Format(result));
        AreEqual(new Syntax.TextSpan(text.IndexOf("Nope", StringComparison.Ordinal), 4), diagnostic.Span);
    }

    [TestMethod]
    [DataRow("F", "true")]
    [DataRow("!F", "false")]
    [DataRow("mode A || mode B", "true")]
    public void ReportsAConditionWithTheSameValueForEveryMode(string condition, string value)
    {
        var text = Scene($"#if ({condition}) notify Yes; #end\n#if (G) #else notify NoG; #end") + "mode A { flag { F, G } }\nmode B { flag { F } }\n";
        var result = Compile(text);
        var diagnostic = result.Diagnostics.Single();
        AreEqual("W5L1106", diagnostic.Code, Format(result));
        IsFalse(diagnostic.IsError);
        AreEqual(
            value == "true"
                ? "The condition is true for every real mode that reaches it (`A`, `B`): the `#if` isn't needed."
                : "No real mode takes the `#if` branch of this condition: its code is never used.",
            diagnostic.Message);
        AreEqual(new Syntax.TextSpan(text.IndexOf(condition, StringComparison.Ordinal), condition.Length), diagnostic.Span);
    }
}
