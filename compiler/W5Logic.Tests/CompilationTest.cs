namespace W5Logic.Tests;

/// <summary>
/// <see cref="Compilation.Compile"/> on small sources: the binding of the syntax tree and the
/// diagnostics. The output of the real logic is checked by <see cref="GoldenTest"/>.
/// </summary>
[TestClass]
public partial class CompilationTest
{
    /// <summary>A phase with every required func; <c>start</c> is <paramref name="start"/>.</summary>
    private static string Phase(string start = "true") => $$"""
        phase P {
            func start { {{start}} }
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
    public void CompilesValidSources()
    {
        var result = Compile(("a.w5logic", Phase()));
        AreEqual("", Format(result));
        AreEqual(1, result.Code.Count);
        AreEqual(Compilation.CodeFileName, result.Code[0].HintName);
        StringAssert.Contains(result.Code[0].Text, "namespace Test;");
        StringAssert.Contains(result.Code[0].Text, "public sealed class Phase_P");
        IsNotNull(result.Info);
        AreEqual("P", string.Join(" ", result.Info.Phases));
    }

    [TestMethod]
    public void TheOrderOfTheSourcesDoesNotMatter()
    {
        (string, string) a = ("dir/a.w5logic", Phase());
        (string, string) b = ("dir/b.w5logic", "character B { }\ncharacter A { }\n");
        var forward = Compile(a, b);
        var backward = Compile(b, a);
        AreEqual("", Format(forward));
        AreEqual(forward.Code[0].Text, backward.Code[0].Text);
    }

    [TestMethod]
    [DataRow("#if (true) option O; #end", 1, "`#if` around declarations")]
    [DataRow("label L { target { } }", 11, "An empty label target")]
    public void ReportsUnsupportedDeclarations(string declaration, int column, string what)
    {
        var result = Compile(("a.w5logic", Phase() + declaration + "\n"));
        AreEqual($"a.w5logic(7,{column}): error W5L1001: {what} is not supported yet.",
            Format(result));
        AreEqual(0, result.Code.Count);
        IsNull(result.Info);
    }

    [TestMethod]
    [DataRow("#t(1)", "#t(1)")]
    [DataRow("@character | #t() | count() == 1", "#t()")]
    public void ReportsUnknownTemplates(string start, string part)
    {
        var source = Phase(start);
        var result = Compile(("a.w5logic", source));
        var column = source.Split('\n')[1].IndexOf(part, StringComparison.Ordinal) + 1;
        AreEqual($"a.w5logic(2,{column}): error W5L1105: Template `#t` not defined.", Format(result));
    }

    [TestMethod]
    [DataRow("@character | get(index = 0)", "@character | get(0)")]
    [DataRow("@character | filter(variable = $x, condition = $x == @this) | get(index = 0)", "@character | filter($x, $x == @this) | get(0)")]
    [DataRow("@character | filter(condition = $x == @this, variable = $x) | get(0)", "@character | filter($x, $x == @this) | get(0)")]
    [DataRow("@character | filter($x, condition = $x == @this,) | get(0,)", "@character | filter($x, $x == @this) | get(0)")]
    public void NamedArgumentsInPipeCalls(string named, string positional)
    {
        string Code(string value) => Compile(("a.w5logic", Phase() + $$"""
            character C {
                func view {
                    if let $c = {{value}} { character C } else { character C }
                }
            }
            """)).Code.Single().Text;
        AreEqual(Code(positional), Code(named));
    }

    [TestMethod]
    [DataRow("get(i = 0)", "i =", "W5L1301: `get` has no argument `i`. Arguments: `index`")]
    [DataRow("has(x = label L) | get(0)", "x =", "W5L1301: `has` takes no named arguments.")]
    [DataRow("filter(variable = $x, $x == @this) | get(0)", "$x ==", "W5L1301: A positional argument can't follow a named argument.")]
    [DataRow("filter($x, variable = $y) | get(0)", "variable = $y", "W5L1301: The argument `variable` is given twice.")]
    [DataRow("filter(condition = true) | get(0)", "true", "W5L1301: The argument `variable` is missing before `condition`.")]
    [DataRow("get(1 = 0)", "1", "W5L1002: The name of an argument must be a plain name.")]
    public void ReportsWrongNamedArgumentsInPipeCalls(string call, string part, string message)
    {
        var line = $"    func view {{ if let $c = @character | {call} {{ character C }} else {{ character C }} }}";
        var result = Compile(("a.w5logic", Phase() + "label L { target { character } }\ncharacter C {\n" + line + "\n}\n"));
        StringAssert.StartsWith(Format(result), $"a.w5logic(9,{line.IndexOf(part, StringComparison.Ordinal) + 1}): error {message}");
    }

    [TestMethod]
    public void TheNameOfAnArgumentMustBeAName()
    {
        var result = Compile(("a.w5logic", Phase("labels(1 = 2)")));
        StringAssert.Contains(Format(result), "a.w5logic(2,25): error W5L1002: The name of an argument must be a plain name.");
    }

    [TestMethod]
    public void BindsElseIfToANestedIf()
    {
        var result = Compile(("a.w5logic", Phase("if false { false } else if true { true } else { false }")));
        AreEqual("", Format(result));
        var nested = Compile(("a.w5logic", Phase("if false { false } else { if true { true } else { false } }")));
        AreEqual("", Format(nested));
        AreEqual(nested.Code[0].Text, result.Code[0].Text);
    }

    /// <summary>A scene of phase P with the statements as its <c>start</c>.</summary>
    private static string Scene(string statements) => Phase() + $$"""
        sequence S { step a { notify x; } }
        event E { func enable { true } func finished { true } }
        scene T {
            phase P;
            func start {
                {{statements}}
            }
        }

        """;

    [TestMethod]
    [DataRow("notify A;", "CoreNotification(null, \"A\")")]
    [DataRow("notify \"x y\";", "CoreNotification(null, \"x y\")")]
    [DataRow("let $x = \"a\"; notify $x;", "CoreNotification(null, @x)")]
    [DataRow("notify sequence S x;", "CoreNotification(\"S\", \"x\")")]
    [DataRow("notify sequence S \"x\";", "CoreNotification(\"S\", \"x\")")]
    [DataRow("let $x = \"a\"; notify sequence S $x;", "CoreNotification(\"S\", @x)")]
    [DataRow("spawn event *;", "game.AddRandomEvent();")]
    public void BindsStatements(string statements, string expected)
    {
        var result = Compile(("a.w5logic", Scene(statements)));
        AreEqual("", Format(result));
        StringAssert.Contains(result.Code[0].Text, expected);
    }

    /// <summary>
    /// A second <c>let</c> of the same name and type in an inner block assigns the variable of the
    /// outer block: a flag that the branches set.
    /// </summary>
    [TestMethod]
    public void ASecondLetOfTheSameTypeAssigns()
    {
        var result = Compile(("a.w5logic", """
            label Major { target { character } }
            sequence MajorInheritance { step a { notify x; } }
            label Killed {
                target { character }
                func attach_character {
                    let $handled = false;
                    if has(@target, label Major) {
                        let $handled = true;
                        spawn sequence MajorInheritance(@target);
                    }
                    if !$handled {
                        enabled(@target, false);
                    }
                }
            }
            """));
        AreEqual("", Format(result));
        var code = result.Code[0].Text;
        StringAssert.Contains(code, "var @handled = (false);\n");
        StringAssert.Contains(code, "    @handled = (true);\n");
        StringAssert.Contains(code, "if (!(@handled))");
        AreEqual(1, code.Split("var @handled").Length - 1, code);
    }

    /// <summary>The value of a phase's <c>start</c> func in the generated C#.</summary>
    private static string StartValue(string start)
    {
        var result = Compile(("a.w5logic", Phase(start)));
        AreEqual("", Format(result));
        CSharpCheck.Compiles(result.Code[0].Text);
        var code = result.Code[0].Text;
        var begin = code.IndexOf("public static bool IsStartPhase", StringComparison.Ordinal);
        var line = code[begin..].Split('\n').First(x => x.TrimStart().StartsWith("return ", StringComparison.Ordinal));
        return line.Trim()["return ".Length..^1];
    }

    [TestMethod]
    [DataRow("-1 < 0", "(-1L < 0L)")]
    [DataRow("- 1 < 0", "(-1L < 0L)")]
    [DataRow("-0 == 0", "(-0L == 0L)")]
    [DataRow("007 == 7", "(7L == 7L)")]
    [DataRow("2 - -1 == 3", "((2L - -1L) == 3L)")]
    [DataRow("-(1 + 2) == -3", "(-((1L + 2L)) == -3L)")]
    [DataRow("- -1 == 1", "(-(-1L) == 1L)")]
    [DataRow("-9223372036854775808 < 9223372036854775807", "(-9223372036854775808L < 9223372036854775807L)")]
    [DataRow("7 % 3 == 1", "((7L % 3L) == 1L)")]
    [DataRow("2 + 7 % 3 * 2 == 4", "((2L + ((7L % 3L) * 2L)) == 4L)")]
    [DataRow("3000000000 * 2 > 2000000000 * 2000000000", "((3000000000L * 2L) > (2000000000L * 2000000000L))")]
    public void WritesTheUnaryMinusAndTheRemainder(string start, string expected)
    {
        AreEqual(expected, StartValue(start));
    }

    [TestMethod]
    [DataRow("9223372036854775808 > 0", "9223372036854775808", "The integer 9223372036854775808 is out of range")]
    [DataRow("-9223372036854775809 < 0", "-9223372036854775809", "The integer -9223372036854775809 is out of range")]
    [DataRow("00000000000000000000000000001 > 0", "", "")]
    public void IntegersMustFitIn64Bits(string start, string part, string message)
    {
        var source = Phase(start);
        var result = Compile(("a.w5logic", source));
        if (part == "")
        {
            AreEqual("", Format(result));
            return;
        }
        var column = source.Split('\n')[1].IndexOf(part, StringComparison.Ordinal) + 1;
        StringAssert.StartsWith(Format(result), $"a.w5logic(2,{column}): error W5L1002: {message}");
    }

    [TestMethod]
    [DataRow("-true")]
    [DataRow("1 % true == 1")]
    public void TheUnaryMinusAndTheRemainderNeedIntegers(string start)
    {
        StringAssert.Contains(Format(Compile(("a.w5logic", Phase(start)))), "error W5L1201");
    }

    [TestMethod]
    [DataRow("1 in {1, 2}", "System.Linq.Enumerable.Contains(new List<long>()")]
    [DataRow("1 in {}", "System.Linq.Enumerable.Contains<long>([]")]
    [DataRow("\"a\" in {\"a\"}", "System.Linq.Enumerable.Contains(new List<string>()")]
    [DataRow("1 + 1 in {2} && true", "(System.Linq.Enumerable.Contains(new List<long>()")]
    [DataRow("phase P in {phase P}", "System.Linq.Enumerable.Contains(new List<System.Type>()")]
    [DataRow("!(1 in {2})", "!(System.Linq.Enumerable.Contains(")]
    public void WritesTheInOperator(string start, string expected)
    {
        var result = Compile(("a.w5logic", Phase(start)));
        AreEqual("", Format(result));
        CSharpCheck.Compiles(result.Code[0].Text);
        StringAssert.Contains(result.Code[0].Text, "return " + expected);
    }

    [TestMethod]
    [DataRow("1 in 1", "The right side of `in` must be a collection")]
    [DataRow("1 in {\"a\"}", "A value of type")]
    [DataRow("{1} in {1}", "The left side of `in` can't be a collection")]
    [DataRow("{1} in {{1}, {2}}", "The left side of `in` can't be a collection")]
    [DataRow("{1} in {}", "The left side of `in` can't be a collection")]
    [DataRow("phase P in {1}", "A value of type")]
    [DataRow("1 in {{1}}", "A value of type")]
    public void TheInOperatorNeedsAMatchingCollection(string start, string message)
    {
        StringAssert.Contains(Format(Compile(("a.w5logic", Phase(start)))), "error W5L1201: " + message);
    }

    [TestMethod]
    public void TheInOperatorFindsCharactersInCharacters()
    {
        var result = Compile(("a.w5logic", Phase() + """
            character C { }
            character D { func view { if @this in @character && @viewer in @character { character C } else { character D } } }
            """));
        AreEqual("", Format(result));
        CSharpCheck.Compiles(result.Code[0].Text);
        StringAssert.Contains(result.Code[0].Text, "System.Linq.Enumerable.Contains(game.EnabledPlayers");
    }

    [TestMethod]
    public void AnUnequalComparisonWithATypeIsNegated()
    {
        var result = Compile(("a.w5logic", Phase() + """
            option O;
            character C { func view { if @viewer != character C && @this == character C { character C } else { character C } } }
            voting V {
                func voting_option { @character }
                func choice {
                    if @choice != option O { notify NotO; }
                    if option O == @choice { notify O; }
                }
                func empty { }
            }
            """));
        AreEqual("", Format(result));
        var code = result.Code[0].Text;
        CSharpCheck.Compiles(code);
        StringAssert.Contains(code, "(@viewer).Character is not Character_C");
        StringAssert.Contains(code, "((this.Player!)).Character is Character_C");
        StringAssert.Contains(code, "@choice is not Option_O");
        StringAssert.Contains(code, "@choice is Option_O");
    }

    [TestMethod]
    public void AnOptionComparesWithACharacter()
    {
        var result = Compile(("a.w5logic", Phase() + """
            option O;
            character C { }
            voting V {
                func voting_option { @character }
                func choice {
                    if let $c = @chosen_character {
                        if @choice == $c { notify Same; }
                        if $c != @choice { notify Other; }
                    }
                    if @choice == option O { notify O; }
                    if @choice != option O { notify NotO; }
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
    public void FlattenNeedsACollectionOfCollections()
    {
        var result = Compile(("a.w5logic", Phase() + """
            label L { target { character } }
            character C { func create { flatten(1); add(@this, label L); } }
            """));
        StringAssert.Contains(Format(result), "a.w5logic(8,29): error W5L1201: `flatten` needs a collection of collections");
    }

    [TestMethod]
    [DataRow("true", "true")]
    [DataRow("!false", "!(false)")]
    [DataRow("true == false", "(true == false)")]
    public void TrueAndFalseAreLiterals(string start, string expected)
    {
        AreEqual(expected, StartValue(start));
    }

    [TestMethod]
    public void AnArgumentWithAWrongNameIsReportedOnce()
    {
        var result = Compile(("a.w5logic", Phase() + "character C { func view { if let $c = @character | get(1 = 0) { character C } else { character C } } }\n"));
        AreEqual("a.w5logic(7,56): error W5L1002: The name of an argument must be a plain name.", Format(result));
    }

    [TestMethod]
    public void TrueAndFalseAreNoNames()
    {
        // a name argument (the member of get_with) can't be a literal
        var result = Compile(("a.w5logic", Phase() + """
            label L { target { character } with bool true_; }
            character C { func view { if let $v = get_with(@this, label L, true) { character C } else { character C } } }
            """));
        StringAssert.Contains(Format(result), "error W5L1301: This kind of expression is not allowed. You are only allowed to specify a name.");
        StringAssert.Contains(Format(Compile(("a.w5logic", "character true { }"))), "error W5L0002");
    }

    /// <summary>
    /// Trailing commas in every list and block comments don't change the code. The sources have
    /// the same lines, so the line mapping is the same.
    /// </summary>
    [TestMethod]
    public void TrailingCommasAndBlockComments()
    {
        const string Plain = """
            mode M : N { character { C, D } win { W } }
            abstract mode N { }
            label L { target { character } with int x; }
            character C : B { func create { add(@this, label L, x = 1); } }
            abstract character B { }
            character D { func view { if let $c = {@this, @this} | get(0) { if $c == @this { character C } else { character D } } else { character D } } }
            win W { func check { length({1, 2}) == 2 } }
            """;
        const string Commas = """
            mode M : N, { character { C, D, } win { W, } }
            abstract mode N { }
            label L { target { character, } with int x; }
            character C : B, { func create { add(@this, label L, x = 1,); } }
            abstract character B { }
            character D { func view { if let $c = {@this, @this,} | get(0,) { if $c == @this { character C } else { character D } } else { character D } } }
            win W { func check { length({1, /* 3, */ 2,},) == /* * / */ 2 } }
            """;
        var plain = Compile(("a.w5logic", Phase() + Plain));
        var commas = Compile(("a.w5logic", Phase() + Commas));
        AreEqual("", Format(commas));
        AreEqual(plain.Code[0].Text, commas.Code[0].Text);
    }

    /// <summary>
    /// The contextual keywords are keywords only where a rule expects them; everywhere else they
    /// are names: of elements, label members, steps, event targets and names in calls. Names
    /// that are C# keywords are escaped in the C#.
    /// </summary>
    [TestMethod]
    public void ContextualKeywordsAreNames()
    {
        var result = Compile(("a.w5logic", """
            phase target {
                func start { true }
                func next { phase target }
                func background { "b" }
                func theme { "#000000" }
            }
            mode step { character { auto, with } win { after } }
            abstract character before { }
            character auto : before { }
            character with {
                func create {
                    add(@this, label string, string = "a", int = 1, bool = true, with = @this, class = 2);
                    spawn voting with with eligable({ @this });
                    spawn sequence step(@this);
                    notify after;
                    notify sequence step step;
                }
            }
            label string {
                target { character }
                with string string;
                with int int;
                with bool bool;
                with character with;
                with int class;
            }
            option int;
            voting with {
                func voting_option { { option int } }
                func choice { if let $c = @chosen_character { for let $l = labels($c) { if let $string = get_with($l, label string, string) { notify $string; } } } }
                func empty { }
            }
            sequence step {
                step step { notify bool; }
                auto step auto { }
                step target { }
            }
            event bool {
                func enable { true }
                func finished { true }
                target phase target { step after { } }
                target now { step before { } }
            }
            scene after { phase target; }
            scene before { phase target; before { after } }
            win after { func check { length(@character | has_character(character with)) > 0 } }
            """));
        AreEqual("", Format(result));
        var code = result.Code[0].Text;
        StringAssert.Contains(code, "public Label_string(string @string, long @int, bool @bool, Werewolf.Theme.Player with, long @class)");
        StringAssert.Contains(code, "@string: \"a\",");
        CSharpCheck.Compiles(code);
    }

    [TestMethod]
    public void ALabelWithSeveralTargets()
    {
        var result = Compile(("a.w5logic", Phase() + """
            label L { target { character, mode } }
            character C { func create { add(@this, label L); add(@game, label L); } }
            """));
        AreEqual("", Format(result));
        CSharpCheck.Compiles(result.Code[0].Text);
        StringAssert.Contains(Format(Compile(("a.w5logic", Phase() + """
            label L { target { character, mode } }
            scene S { phase P; func start { add(@this, label L); } }
            """))), "error W5L1201: Label `L` cannot be used for {TargetScene} but can only used for {TargetCharacter, TargetMode}");
    }

    [TestMethod]
    public void ParenthesesAreOnlyAGroup()
    {
        var plain = Compile(("a.w5logic", Phase("true && false")));
        var grouped = Compile(("a.w5logic", Phase("(true) && ((false))")));
        AreEqual("", Format(grouped));
        AreEqual(plain.Code[0].Text, grouped.Code[0].Text);
    }

    [TestMethod]
    public void BracesAreACollection()
    {
        var result = Compile(("a.w5logic", Scene("let $x = {1, 2}; let $y = $x;")));
        StringAssert.Contains(Format(result), "Variable $y is never used");
        StringAssert.Contains(result.Code[0].Text, "var @x = (new List<long>()");
    }

    [TestMethod]
    public void AbstractElementsWithBases()
    {
        var result = Compile(("a.w5logic", Phase() + """
            abstract win A { func check { true } }
            abstract win B : A { }
            win C : B { }
            mode M { win { C } }
            """));
        AreEqual("", Format(result));
        var code = result.Code[0].Text;
        StringAssert.Contains(code, "class Win_C");
        IsFalse(code.Contains("class Win_A", StringComparison.Ordinal), code);
        IsFalse(code.Contains("class Win_B", StringComparison.Ordinal), code);
        AreEqual("M", string.Join(" ", result.Info!.Modes));
    }

    /// <summary>The C# of one generated class.</summary>
    private static string Class(string code, string name)
    {
        var start = code.IndexOf($"public sealed class {name} ", StringComparison.Ordinal);
        if (start < 0)
            start = code.IndexOf($"public static class {name}\n", StringComparison.Ordinal);
        IsTrue(start >= 0, $"class {name} not found");
        var end = code.IndexOf("\npublic ", start + 1, StringComparison.Ordinal);
        return end < 0 ? code[start..] : code[start..end];
    }

    private static int Count(string text, string part) => text.Split(part).Length - 1;

    /// <summary>
    /// Funcs, steps and event targets are inherited by every kind; a func or step of the same name
    /// runs the parts of the bases first, the last part gives the value.
    /// </summary>
    [TestMethod]
    public void InheritsFuncsStepsAndTargets()
    {
        var result = Compile(("a.w5logic", Phase() + """
            abstract character B {
                func create { let $x = 1; notify a; if $x == 1 { notify c; } }
                func view { character C }
            }
            character C : B { func create { let $x = "b"; if $x == "b" { notify b; } } }
            character D : B { func view { character D } }
            abstract character Z { func create { notify z; } }
            abstract character X : Z { }
            abstract character Y : Z { }
            character Q : X, Y { }
            abstract win W0 { func check { true } }
            win W : W0 { }
            abstract sequence S0 { step a { notify x; } auto step b { } }
            sequence S : S0 { step b { notify y; } step c { } }
            // the mode uses the sequence
            scene R { phase P; func start { for let $c = @character { spawn sequence S($c); } } }
            abstract event E0 {
                func enable { true }
                func finished { true }
                target now { step s { notify e; } }
            }
            event E : E0 { target now { step t { } } }
            mode M { character { C, D, Q } win { W } }
            """));
        AreEqual("", Format(result));
        var code = result.Code[0].Text;
        CSharpCheck.Compiles(code);
        var c = Class(code, "Character_C");
        IsTrue(c.IndexOf("\"a\"", StringComparison.Ordinal) < c.IndexOf("\"b\"", StringComparison.Ordinal), c);
        StringAssert.Contains(c, "return typeof(Character_C);");
        var d = Class(code, "Character_D");
        StringAssert.Contains(d, "_ = typeof(Character_C);");
        StringAssert.Contains(d, "return typeof(Character_D);");
        AreEqual(1, Count(Class(code, "Character_Q"), "\"z\""));
        StringAssert.Contains(Class(code, "Win_W"), "return true;");
        var s = Class(code, "Sequence_S");
        StringAssert.Contains(s, "MaxStep => 3;");
        StringAssert.Contains(s, "0 => \"a\",");
        StringAssert.Contains(s, "1 => \"b\",");
        StringAssert.Contains(s, "2 => \"c\",");
        // the merged step b is a normal step: one of its parts is
        IsFalse(s.Contains("IsAutoStep", StringComparison.Ordinal), s);
        var e = Class(code, "Event_E");
        StringAssert.Contains(e, "MaxStep => 2;");
        StringAssert.Contains(e, "\"e\"");
    }

    /// <summary>
    /// w5logic allows the same name for variables in blocks after each other, C# doesn't when one
    /// block is inside the other or the scope is the whole block (out var of an if let): such
    /// variables get another name in C#.
    /// </summary>
    [TestMethod]
    [DataRow("for let $c = @character { if let $x = get(0, @character) { notify a; } } if let $x = get(0, @character) { notify b; }")]
    [DataRow("if let $x = get(0, @character) { notify a; } if let $x = get(1, @character) { notify b; }")]
    [DataRow("if let $x = get(0, @character) { notify a; } let $x = 1; notify character N(@character | filter($c, $x == 1));")]
    [DataRow("for let $x = @character { let $y = 1; notify character N(@character | filter($c, $y == 1)); } let $y = 2; for let $x = @character { notify b; } notify character N(@character | filter($c, $y == 2));")]
    [DataRow("for let $c = @character { let $c2 = $c; notify character N({ $c2 }); } let $c = 1; notify character N(@character | filter($d, $c == 1));")]
    [DataRow("for let $_ = @character { for let $_ = @character { notify a; } }")]
    [DataRow("if let $x = get(0, @character) { if let $y = get(1, @character) { notify a; } } if let $y = get(0, @character) { if let $x = get(1, @character) { notify b; } }")]
    [DataRow("let $x1 = 1; if let $x = get(0, @character) { notify a; } if let $x = get(1, @character) { notify b; } notify character N(@character | filter($c, $x1 == 1));")]
    public void VariablesOfTheSameNameInBlocksAfterEachOther(string statements)
    {
        var source = Phase() + "character C { func create { " + statements + " } }\n";
        // the uses of the variables are left out, the warnings don't matter here
        var result = Compile(("a.w5logic", source));
        IsFalse(result.HasErrors, Format(result));
        CSharpCheck.Compiles(result.Code[0].Text);
    }

    [TestMethod]
    public void AVariableKeepsItsNameWithoutAConflict()
    {
        var result = Compile(("a.w5logic", Phase() + """
            character C {
                func create {
                    if length(@character) > 0 { let $x = 1; notify character N(@character | filter($c, $x == 1)); }
                    else { let $x = 2; notify character N(@character | filter($c, $x == 2)); }
                    if let $y = get(0, @character) { notify a; }
                    if let $y = get(1, @character) { notify b; }
                }
            }
            """));
        var code = Class(result.Code[0].Text, "Character_C");
        CSharpCheck.Compiles(result.Code[0].Text);
        // two blocks side by side: no conflict
        AreEqual(2, Count(code, "var @x = "));
        // the second out var of the same block gets a number
        StringAssert.Contains(code, "out var @y, out _");
        StringAssert.Contains(code, "out var @y1, out _");
    }

    /// <summary>The notifications of a class in the order of the code.</summary>
    private static string Notifications(string code)
        => string.Join(" ", NotificationPattern().Matches(code).Select(x => x.Groups[1].Value));

    [System.Text.RegularExpressions.GeneratedRegex("CoreNotification\\(null, \"([a-z0-9]+)\"\\)")]
    private static partial System.Text.RegularExpressions.Regex NotificationPattern();

    /// <summary>
    /// The parts of a merged func run in declaration order: the bases as listed, each with its
    /// own bases first, a base reached twice once, then the own part. Steps the same.
    /// </summary>
    [TestMethod]
    public void MergedCodeRunsInDeclarationOrder()
    {
        var result = Compile(("a.w5logic", Phase() + """
            abstract scene A { phase P; func start { notify a; } }
            abstract scene B : A { func start { notify b; } }
            abstract scene C : A { func start { notify c; } }
            scene D : B, C { func start { notify d; } }
            scene E : C, B { }
            abstract scene F { func start { notify f; } }
            scene G : F, A { after { D, E } }
            abstract sequence SA { step x { notify xa; } step y { notify ya; } }
            abstract sequence SB { step y { notify yb; } step z { notify zb; } }
            sequence S : SA, SB { step x { notify xs; } step w { notify ws; } }
            """));
        AreEqual("", Format(result));
        var code = result.Code[0].Text;
        CSharpCheck.Compiles(code);
        AreEqual("a b c d", Notifications(Class(code, "Scene_D")));
        AreEqual("a c b", Notifications(Class(code, "Scene_E")));
        AreEqual("f a", Notifications(Class(code, "Scene_G")));
        var s = Class(code, "Sequence_S");
        AreEqual("xa xs ya yb zb ws", Notifications(s));
        StringAssert.Contains(s, "0 => \"x\",");
        StringAssert.Contains(s, "1 => \"y\",");
        StringAssert.Contains(s, "2 => \"z\",");
        StringAssert.Contains(s, "3 => \"w\",");
    }

    /// <summary>
    /// A func of a base is checked again in the context of every element that inherits it: a
    /// voting without target has no <c>@target</c>.
    /// </summary>
    [TestMethod]
    public void InheritedFuncsAreCheckedInTheContextOfTheElement()
    {
        var source = Phase() + """
            abstract voting Base { target each; func can_vote { @target == @voter } func can_view { true } }
            voting W : Base { target all; func voting_option { @character } func choice { } func empty { } }
            """;
        var result = Compile(("a.w5logic", source));
        AreEqual(string.Join("\n",
            "a.w5logic(7,53): error W5L1202: The built-in variable `@target` doesn't exist here",
            "a.w5logic(7,53): error W5L1201: The expected value type is not returned. Expected: Character. Returned: None",
            "a.w5logic(8,8): error W5L1102: `func can_vote` of voting Base doesn't fit voting W; see the errors there."),
            Format(result));
    }

    /// <summary>
    /// A built-in variable is written with <c>@</c>; <c>$x</c> for a built-in points to the
    /// built-in that the func has, also for the names that changed.
    /// </summary>
    [TestMethod]
    public void ABuiltinWithDollarPointsToTheBuiltinOfTheFunc()
    {
        var result = Compile(("a.w5logic", Phase() + """
            character C { }
            scene S { phase P; func can_message { $character == character C } func start { notify n; } }
            voting V {
                func can_vote { $voter == @voter }
                func voting_option { @character }
                func choice { if let $c = $character { notify character N({ $c }); } }
                func empty { }
            }
            """));
        var text = Format(result);
        StringAssert.Contains(text, "Variable $character not defined. Built-in variables start with `@`: `@participant`");
        StringAssert.Contains(text, "Variable $character not defined. Built-in variables start with `@`: `@chosen_character`");
        StringAssert.Contains(text, "Variable $voter not defined. Built-in variables start with `@`: `@voter`");
    }

    [TestMethod]
    public void AVariableOfTheCodeWithTheNameOfABuiltinGetsAnotherCSharpName()
    {
        var result = Compile(("a.w5logic", Phase() + """
            label L { target { character } }
            voting V {
                target each;
                func voting_option { @character }
                func choice {
                    for let $target = @character { add($target, label L); }
                    add(@target, label L);
                }
                func empty { }
            }
            """));
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        StringAssert.Contains(code, "@target1");
        CSharpCheck.Compiles(code);
    }

    [TestMethod]
    public void AnAbstractElementIsCheckedWithTheMembersOfItsBases()
    {
        var result = Compile(("a.w5logic", Phase() + """
            abstract voting A { target each; }
            abstract voting Base : A { func can_vote { @target == @voter } func choice { } func empty { } }
            voting V : Base { }
            abstract voting B { func can_view { true } }
            voting X : B { target each; func choice { } func empty { } }
            character C { func create { spawn voting V; spawn voting X; } }
            """));
        AreEqual("", Format(result));
        CSharpCheck.Compiles(result.Code[0].Text);
    }

    /// <summary>The checks and the info use the members of the bases.</summary>
    [TestMethod]
    public void ChecksUseTheMembersOfTheBases()
    {
        var result = Compile(("a.w5logic", Phase() + """
            abstract scene Night { phase P; func start { notify n; } }
            scene Wolves : Night { }
            scene Seer : Night { after { Wolves } }
            abstract voting Each { target each; func empty { } }
            voting Kill : Each {
                func choice { if let $c = @chosen_character { if $c == @target { notify k; } } }
            }
            abstract label WithBy { target { character } with character by; }
            label Killed : WithBy { }
            abstract sequence Base { step a { notify a; } }
            sequence Death : Base { step b { notify b; } }
            character C {
                func create {
                    add(@this, label Killed, by = @this);
                    spawn voting Kill with targets({ @this });
                    spawn sequence Death(@this);
                }
            }
            mode M { character { C } }
            """));
        AreEqual("", Format(result));
        var code = result.Code[0].Text;
        CSharpCheck.Compiles(code);
        StringAssert.Contains(code, "foreach (var _target in ");
        StringAssert.Contains(Class(code, "Phase_P"), "new Scene_Wolves()");
        StringAssert.Contains(Class(code, "Phase_P"), "new Scene_Seer()");
        IsFalse(code.Contains("Scene_Night", StringComparison.Ordinal), code);
        var info = result.Info!;
        AreEqual("Seer Wolves", string.Join(" ", info.Scenes));
        AreEqual(LogicTools.LabelTarget.Character, info.Labels["Killed"].Target);
        AreEqual("a b", string.Join(" ", info.Sequences["Death"].Steps));
    }

    [TestMethod]
    public void AbstractElementsNeedNoRequiredFuncsButTheirElementsDo()
    {
        var result = Compile(("a.w5logic", Phase() + """
            abstract voting A { func empty { } }
            voting B : A { }
            abstract scene S { }
            """));
        AreEqual("a.w5logic(8,1): error W5L1103: required function `choice` not defined", Format(result));
    }

    /// <summary>Abstract elements have no class: no start phase, no event and no info.</summary>
    [TestMethod]
    public void AbstractPhasesEventsAndLabelsHaveNoCodeAndNoInfo()
    {
        var result = Compile(("a.w5logic", Phase() + """
            abstract phase A {
                func start { false }
                func next { phase P }
                func background { "b" }
                func theme { "#000000" }
            }
            abstract event E { func enable { true } func finished { true } target now { step s { } } }
            event F : E { }
            abstract label L { target { character } }
            label M : L { }
            mode X { }
            """));
        AreEqual("", Format(result));
        var code = result.Code[0].Text;
        CSharpCheck.Compiles(code);
        IsFalse(code.Contains("Phase_A", StringComparison.Ordinal), code);
        IsFalse(code.Contains("Event_E", StringComparison.Ordinal), code);
        StringAssert.Contains(code, "typeof(global::Test.X.Event_F)");
        AreEqual("P", string.Join(" ", result.Info!.Phases));
        AreEqual("F", string.Join(" ", result.Info.Events));
        AreEqual("M", string.Join(" ", result.Info.Labels.Keys));
    }

    /// <summary>Some errors are only found when the inheritance is resolved (after the other
    /// checks); they must be reported without code as well.</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ReportsErrorsOfTheInheritanceWithoutCode(bool emitCode)
    {
        var result = Compilation.Compile([("a.w5logic", Phase() + """
            abstract label L1 { target { character } with character x; }
            label L2 : L1 { target { character } with int x; }
            """)], new CompileOptions { EmitCode = emitCode });
        StringAssert.Contains(Format(result), "error W5L1101: Cannot redefine member x with type");
        IsTrue(result.HasErrors);
        IsNull(result.Info);
        AreEqual(0, result.Code.Count);
    }

    [TestMethod]
    public void ReportsSemanticErrorsWithCodeAndPosition()
    {
        var result = Compile(("dir/a.w5logic", Phase("phase Q == phase P")));
        StringAssert.Contains(Format(result), "dir/a.w5logic(2,24): error W5L1105: Phase Q not found");
        AreEqual(0, result.Code.Count);
        IsNull(result.Info);
    }

    [TestMethod]
    public void ReportsSyntaxErrorsWithThePath()
    {
        var result = Compile(("a.w5logic", "phase P {"));
        IsTrue(result.HasErrors);
        IsTrue(result.Diagnostics.All(x => x.Path == "a.w5logic" && x.Code.StartsWith("W5L0", StringComparison.Ordinal)), Format(result));
    }

    [TestMethod]
    [Timeout(60000)]
    [DataRow(1000)]
    [DataRow(30000)]
    public void ALongChainIsAnErrorNotACrash(int count)
    {
        var chain = string.Concat(Enumerable.Repeat("1 + ", count)) + "1";
        var result = Compile(("a.w5logic", $"character A {{ func valid_usage {{ {chain} }} }}"));
        AreEqual(1, result.Diagnostics.Count, Format(result));
        AreEqual("W5L0005", result.Diagnostics[0].Code, Format(result));
    }

    [TestMethod]
    public void AValueThatIsNotUsedIsDiscardedInCSharp()
    {
        var result = Compile(("a.w5logic", Phase() + """
            label M { target { character } }
            character C {
                func create {
                    if has(@this, label M) { add(@this, label M); 1 } else { 2 };
                    add(@this, label M);
                }
            }
            """));
        // the values of the `if` are reported
        AreEqual("10 10", string.Join(" ", result.Diagnostics.Select(x => x.Line)), Format(result));
        IsFalse(result.HasErrors);
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        StringAssert.Contains(code, "_ = (1L);");
        StringAssert.Contains(code, "_ = (2L);");
    }

    [TestMethod]
    [DataRow("let $a = length({});", "{}")]
    [DataRow("let $a = if has(@this, label M) { {} } else { {} };", "{}")]
    public void AnEmptyCollectionWithoutAKnownTypeIsAnError(string statement, string part)
    {
        var line = $"    func create {{ {statement} add(@this, label L, n = length($a)); }}";
        var result = Compile(("a.w5logic", Phase() + $$"""
            label L { target { character } with int n; }
            label M { target { character } }
            character C {
            {{line}}
            }
            """));
        StringAssert.StartsWith(Format(result),
            $"a.w5logic(10,{line.IndexOf(part, StringComparison.Ordinal) + 1}): error W5L1201: The type of an empty collection can't be inferred here.");
        IsFalse(result.Diagnostics.Any(x => !x.IsError && x.Code != "W5L1901"));
    }

    [TestMethod]
    public void AnEmptyCollectionWhereCSharpCantInferItsTypeIsWrittenWithItsType()
    {
        var result = Compile(("a.w5logic", Phase() + """
            voting V { func choice { } func empty { } }
            voting VE { target each; func choice { } func empty { } }
            character C {
                func create {
                    notify character X({});
                    spawn voting V with choices({}) with eligable({}) with viewer({});
                    spawn voting VE with targets({});
                }
            }
            """));
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        StringAssert.Contains(code, "new List<Werewolf.Theme.Player>()\n");
        StringAssert.Contains(code, "choices: new List<Werewolf.Theme.VoteOption>(), eligable: []");
        StringAssert.Contains(code, "foreach (var _target in new List<Werewolf.Theme.Player>())");
    }

    [TestMethod]
    public void WritesTheDocs()
    {
        var result = Compilation.Compile([("a.w5logic", Phase())], new CompileOptions { WriteDocs = true, EmitCode = false });
        AreEqual("", Format(result));
        AreEqual(0, result.Code.Count);
        AreEqual("Functions.md Node-Methods.md Elements.md", string.Join(" ", result.Docs.Select(x => x.HintName)));
        StringAssert.StartsWith(result.Docs[0].Text, "# Functions\n");
        StringAssert.StartsWith(result.Docs[2].Text, "# Elements\n");
        StringAssert.Contains(result.Docs[1].Text, "### func `start`");
    }
}
