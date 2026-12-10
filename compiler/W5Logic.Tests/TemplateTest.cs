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
            character FirstListed : A, B { func create { add($this, label L, n = #v()); } }
            character Order : B, A { func create { add($this, label L, n = #v()); } }
            character Closest : AA, B { func create { add($this, label L, n = #v()); } }
            character Root { func create { add($this, label L, n = #v()); } }
            character Own : A { template func v() { 5 } func create { add($this, label L, n = #v()); } }
            """), ("b.w5logic", """
            // a base in another file
            character OtherFile : AA { func create { add($this, label L, n = #v()); } }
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
                if let $x = get(0, $c | filter($y, has($y, label M))) { $x } else { $this }
            }
            template func twice($x) { $x + $x }
            template func each($c) { for let $x = $c { add($x, label M); } }
            character C {
                template func count() { length(@character | filter($x, has($x, label M))) }
                func create {
                    #tell("a" | #id());
                    let $x = #twice(#twice(length(@character)));
                    add($this, label L, n = #twice($x) + #twice(#count()));
                    #each(@character);
                    add(#first_marked(@character), label M);
                    for let $c = @character {
                        #each({ $c });
                        add($c, label L, n = #twice(1));
                    }
                    let $all = @character | filter($c, #twice(length(@character)) == #count());
                    if #count() > 0 {
                        spawn sequence S(#twice(1) | #pick($all));
                    }
                }
            }
            template func id($x) { $x }
            template func pick($i, $c) { if let $x = get($i, $c) { $x } else { $this } }
            sequence S {
                template func mark($c) { add($c, label M); }
                step a { #mark($target); #tell("b"); }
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
        StringAssert.Contains(code, "foreach (var @_t_x in game.EnabledCharacters)");
        StringAssert.Contains(code, ".Where(_t_y_");
        // the id of a notify is a variable
        StringAssert.Contains(code, "var @_t_id = (\"a\");");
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
    public void AnUnusedTemplateIsCheckedButNotInlined()
    {
        var result = Compile(("a.w5logic", Phase + """
            template func unused($a) { $a + "x" }
            """));
        // the types of a template are checked where it is called
        AreEqual("", Format(result));
        IsFalse(result.Code.Single().Text.Contains("\"x\"", StringComparison.Ordinal));
    }
}
