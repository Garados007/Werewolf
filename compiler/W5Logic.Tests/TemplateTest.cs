namespace W5Logic.Tests;

/// <summary>
/// Template functions (issue #102): where a call finds its template, how it is inlined and that
/// the generated C# compiles. The runtime behavior is tested by the fixture <c>Basic/Templates</c>.
/// </summary>
[TestClass]
public class TemplateTest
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

    /// <summary>The code of one generated class.</summary>
    private static string Class(string code, string name)
    {
        var start = code.IndexOf($"public sealed class {name} ", StringComparison.Ordinal);
        IsTrue(start >= 0, $"{name} not found");
        var end = code.IndexOf("public sealed class ", start + 1, StringComparison.Ordinal);
        return end < 0 ? code[start..] : code[start..end];
    }

    [TestMethod]
    public void ACallFindsTheTemplateOfTheElementThenOfTheClosestBaseThenAtTheRoot()
    {
        var result = Compile(("a.w5logic", Phase + """
            label L { target { character } with int n; }
            template func v() { 1000 }
            abstract character A { template func v() { 1 } }
            abstract character B { template func v() { 2 } }
            abstract character AA : A { }
            character FirstListed : A, B { func create { add(@this, label L, n = #v()); } }
            character Order : B, A { func create { add(@this, label L, n = #v()); } }
            character Closest : AA, B { func create { add(@this, label L, n = #v()); } }
            character Root { func create { add(@this, label L, n = #v()); } }
            character Own : A { template func v() { 5 } func create { add(@this, label L, n = #v()); } }
            """), ("b.w5logic", """
            // a base in another file
            character OtherFile : AA { func create { add(@this, label L, n = #v()); } }
            """));
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        StringAssert.Contains(Class(code, "Character_FirstListed"), "n: 1L");
        StringAssert.Contains(Class(code, "Character_Order"), "n: 2L");
        StringAssert.Contains(Class(code, "Character_Closest"), "n: 2L");
        StringAssert.Contains(Class(code, "Character_Root"), "n: 1000L");
        StringAssert.Contains(Class(code, "Character_Own"), "n: 5L");
        StringAssert.Contains(Class(code, "Character_OtherFile"), "n: 1L");
    }

    [TestMethod]
    public void TemplatesInSequencesAndEventsAndEveryKindOfBodyCompile()
    {
        var result = Compile(("a.w5logic", Phase + """
            label L { target { character } with int n; }
            label M { target { character } }
            /// notify with a variable that is the argument: computed into a variable
            template func tell($id) { notify $id; }
            /// a filter and `if let` with their own variables
            template func first_marked($c) {
                if let $x = get(0, $c | filter($y, has($y, label M))) { $x } else { @this }
            }
            template func twice($x) { $x + $x }
            template func each($c) { for let $x = $c { add($x, label M); } }
            character C {
                template func count() { length(@character | filter($x, has($x, label M))) }
                func create {
                    #tell(#id("a"));
                    { "d" } | #tell();
                    let $x = #twice(#twice(length(@character)));
                    add(@this, label L, n = #twice($x) + #twice(#count()));
                    #each(@character);
                    add(#first_marked(@character), label M);
                    for let $c = @character {
                        #each({ $c });
                        add($c, label L, n = #twice(1));
                    }
                    let $all = @character | filter($c, #twice(length(@character)) == #count());
                    if #count() > 0 {
                        spawn sequence S(#pick(#twice(1), $all));
                    }
                }
            }
            template func id($x) { $x }
            template func pick($i, $c) { if let $x = get($i, $c) { $x } else { @this } }
            sequence S {
                template func mark($c) { add($c, label M); }
                step a { #mark(@target); #tell("b"); }
            }
            event E {
                template func ok() { true }
                func enable { #ok() }
                func finished { #ok() }
                target phase P {
                    step a { #tell("c"); }
                }
            }
            """));
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        // the variables of a template have C# names that the logic can't use
        StringAssert.Contains(code, "var @x = ");
        StringAssert.Contains(code, "var @_t_x = ");
        // the collection argument is computed once before the body
        StringAssert.Contains(code, "var @_t_c = (game.EnabledCharacters).AsList();");
        StringAssert.Contains(code, "foreach (var @_t_x in @_t_c)");
        StringAssert.Contains(code, ".Where(_t_y_");
        // the id of a notify is a variable
        StringAssert.Contains(code, "var @_t_id = (\"a\");");
    }

    [TestMethod]
    public void TheOtherSideOfAComparisonWithATemplateThatChangesTheGameHasNoEffect()
    {
        var result = Compile(("a.w5logic", Phase + """
            label L { target { character } with int n; }
            template func marked($c) { add($c, label L, n = 1); length({ $c }) }
            character C {
                func create {
                    if #marked(@this) == 1 { add(@this, label L, n = 2); }
                }
            }
            """));
        // no warning that the `1` could be removed
        AreEqual("", Format(result));
        CSharpCheck.Compiles(result.Code.Single().Text);
    }

    [TestMethod]
    public void ABodyThatChangesTheGameCanBeAnExpression()
    {
        var result = Compile(("a.w5logic", Phase + """
            label L { target { character } with int n; }
            sequence S { step s { } }
            template func told($c) { notify Hello; length({ $c }) }
            template func spawned($c) { spawn sequence S($c); 1 }
            character C {
                func create {
                    add(@this, label L, n = #told(@this) + #spawned(@this));
                    if 1 != #told(@this) { notify B; }
                }
            }
            """));
        AreEqual("", Format(result));
        CSharpCheck.Compiles(result.Code.Single().Text);
    }

    [TestMethod]
    public void ACallWithAnErrorInsideTheTemplateNamesTheCall()
    {
        var result = Compile(("a.w5logic", Phase + """
            template func bad($c) { $c + "x" }
            character C {
                func view {
                    if #bad(1) == 2 { character C } else { character C }
                }
            }
            """));
        AreEqual(
            "a.w5logic(7,30): error W5L1201: type String was returned but Int was expected (in template `#bad` called at a.w5logic(10,12))",
            Format(result));
    }

    [TestMethod]
    public void APipeIntoATemplateMapsEachElement()
    {
        var result = Compile(("a.w5logic", Phase + """
            label L { target { character } with int n; }
            label M { target { character } }
            template func marked($x) { has($x, label M) }
            template func plus($x, $y) { $x + $y }
            template func mark($c, $l) { add($c, $l); }
            character C {
                func create {
                    // a value: the collection of the values
                    add(@this, label L, n = length(@character | #marked() | filter($b, $b)));
                    add(@this, label L, n = length({ 1, 2 } | #plus(length(@character)) | #plus(1)));
                    // built-in pipes before and after
                    add(@this, label L, n = length(@character | has(label M) | #marked() | filter($b, !$b)));
                    // a single value is a call
                    add(@this, label L, n = if #marked(@this) { 1 } else { 0 });
                    // a statement: the loop of the statements
                    @character | #mark(label M);
                    for let $item = @character { { $item } | #mark(label M); }
                }
            }
            """));
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        // the loop variable has a name that the logic can't use
        StringAssert.Contains(code, ".Select(@_t_item =>");
        StringAssert.Contains(code, "foreach (var @_t_item in ");
    }

    [TestMethod]
    [DataRow("1 | #mark();", "1 | #mark()")]
    [DataRow("@this | #mark();", "@this | #mark()")]
    public void APipeIntoATemplateNeedsACollection(string statement, string part)
    {
        var line = $"    func create {{ {statement} }}";
        var result = Compile(("a.w5logic", Phase + $$"""
            label M { target { character } }
            template func mark($c) { add($c, label M); }
            character C {
            {{line}}
            }
            """));
        // (the body of the template may report more errors about the type of the value)
        StringAssert.Contains(Format(result),
            $"a.w5logic(10,{line.IndexOf(part, StringComparison.Ordinal) + 1}): error W5L1201: The value before `| #mark(...)` must be a collection: the pipe calls `#mark` for each element. Call `#mark(value, ...)` for a single value.");
    }

    [TestMethod]
    public void AValueOfATemplateThatIsNotUsedIsDiscardedInCSharp()
    {
        var result = Compile(("a.w5logic", Phase + """
            label L { target { character } with int n; }
            label M { target { character } }
            template func mark($c) { add($c, label M); 1 }
            character C {
                func create {
                    #mark(@this);
                    add(@this, label L, n = #mark(@this));
                }
            }
            """));
        // the value of the template is used by the other call: no warning in the template
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        StringAssert.Contains(code, "_ = (1L);");
    }

    [TestMethod]
    public void AWarningInATemplateIsReportedOnceWithoutTheCalls()
    {
        var result = Compile(("a.w5logic", Phase + """
            template func t($a) { let $unused = 1; $a }
            character C {
                func view {
                    if #t(true) && #t(true) { character C } else { character C }
                }
            }
            """));
        AreEqual("a.w5logic(7,23): warning W5L1901: Variable $unused is never used and this statement can be removed.", Format(result));
    }

    [TestMethod]
    public void ATemplateThatHidesATemplateThatTheBaseCallsIsAWarning()
    {
        var result = Compile(("a.w5logic", Phase + """
            label L { target { character } with int n; }
            abstract character Base {
                template func value() { 1 }
                func create { add(@this, label L, n = #value()); }
            }
            character C : Base {
                template func value() { 2 }
            }
            character D : Base {
                template func other() { 3 }
            }
            """));
        AreEqual(
            "a.w5logic(13,19): warning W5L1101: `#value` doesn't change the code of character Base: it keeps calling the template of character Base (a call looks for the template where the code is written).",
            Format(result));
        // the code of the base calls the template of the base
        IsFalse(result.Code.Single().Text.Contains("n: 2L", StringComparison.Ordinal));
    }

    [TestMethod]
    public void AnEmptyCollectionAsTheArgumentOfATemplateNeedsAKnownType()
    {
        const string line = "    func create { let $a = #wrap({}); add(@this, label L, n = length($a)); }";
        var result = Compile(("a.w5logic", Phase + $$"""
            label L { target { character } with int n; }
            template func wrap($x) { $x }
            character C {
            {{line}}
            }
            """));
        StringAssert.StartsWith(Format(result),
            $"a.w5logic(10,{line.IndexOf("{}", StringComparison.Ordinal) + 1}): error W5L1201: The type of an empty collection can't be inferred here.");
        IsFalse(result.Diagnostics.Any(x => !x.IsError && x.Code != "W5L1901"));
    }

    [TestMethod]
    public void AnEmptyCollectionOfATemplateIsWrittenWithItsType()
    {
        var result = Compile(("a.w5logic", Phase + """
            template func none() { {} }
            character C {
                func create {
                    notify character X(#none());
                }
            }
            """));
        AreEqual("", Format(result));
        var code = result.Code.Single().Text;
        CSharpCheck.Compiles(code);
        StringAssert.Contains(code, "new List<Werewolf.Theme.Character>()\n");
    }

    [TestMethod]
    public void TemplatesMayDeclareTheNamesOfTheBuiltins()
    {
        var result = Compile(("a.w5logic", Phase + """
            template func t() { let $this = 1; let $target = $this; $target }
            label L { target { character } with int n; }
            character C { func create { add(@this, label L, n = #t()); } }
            """));
        AreEqual("", Format(result));
        CSharpCheck.Compiles(result.Code.Single().Text);
    }

    [TestMethod]
    public void EveryVariableOfAFuncIsABuiltinVariable()
    {
        var result = Compilation.Compile([("a.w5logic", Phase)], new CompileOptions { WriteDocs = true });
        var names = result.Docs
            .SelectMany(x => x.Text.Split('\n'))
            .Where(x => x.StartsWith("- `@", StringComparison.Ordinal) && x.IndexOf('`', 3) > 3)
            .Select(x => x[3..x.IndexOf('`', 3)])
            .Where(x => !W5Logic.Functions.Registry.Globals.ContainsKey(x))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();
        AreEqual(
            string.Join(" ", Validator.BuiltinVariables.Keys.Order(StringComparer.Ordinal)),
            string.Join(" ", names));
    }

    [TestMethod]
    public void TheBuiltinVariablesAndCollectionsHaveDifferentNames()
    {
        AreEqual("", string.Join(" ", Validator.BuiltinVariables.Keys.Where(W5Logic.Functions.Registry.Globals.ContainsKey)));
    }

    [TestMethod]
    public void TooManyNestedCallsAreAnError()
    {
        // each level calls the one below twice: 2^20 calls
        var templates = string.Concat(Enumerable.Range(1, 20).Select(i => $"template func t{i}($x) {{ #t{i - 1}($x) + #t{i - 1}($x) }}\n"));
        var result = Compile(("a.w5logic", Phase + """
            template func t0($x) { $x }
            character C { func create { let $a = #t20(1); } }

            """ + templates));
        StringAssert.Contains(Format(result), "error W5L1301: Too many template calls to inline (more than 10000); the templates call each other too often.");
        AreEqual(1, result.Diagnostics.Count, Format(result));
    }

    [TestMethod]
    public void ALongChainOfCallsIsSearchedForLoopsWithoutOverflowingTheStack()
    {
        // t10000 calls t9999 ... calls t0, without a loop; the search for loops starts at the
        // first declared template, t10000, and follows the whole chain
        const int length = 10000;
        var templates = string.Concat(Enumerable.Range(1, length).Reverse().Select(i => $"template func t{i}() {{ #t{i - 1}() + 1 }}\n"));
        var result = Compile(("a.w5logic", Phase + templates + "template func t0() { 0 }\n"));
        AreEqual("", Format(result));
    }

    [TestMethod]
    public void AnUncalledTemplateIsCheckedForNamesArgumentsAndLoopsButNotForTypes()
    {
        var result = Compile(("a.w5logic", Phase + """
            template func unused($a) { $a + "x" }
            """));
        // the types of a template are checked where it is called
        AreEqual("", Format(result));
        IsFalse(result.Code.Single().Text.Contains("\"x\"", StringComparison.Ordinal));
    }
}
