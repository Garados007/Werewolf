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

    [TestMethod]
    public void TemplatesCantDeclareTheVariablesOfTheFunc()
    {
        var result = Compile(("a.w5logic", Phase + """
            template func t() { let $this = 1; $this }
            """));
        AreEqual("a.w5logic(7,25): error W5L1202: Cannot redefine variable $this", Format(result));
    }

    [TestMethod]
    public void EveryVariableOfAFuncIsAnImplicitVariable()
    {
        var result = Compilation.Compile([("a.w5logic", Phase)], new CompileOptions { WriteDocs = true });
        var methods = result.Docs.Single(x => x.HintName == "Node-Methods.md").Text;
        var names = methods.Split('\n')
            .Where(x => x.StartsWith("- `$", StringComparison.Ordinal))
            .Select(x => x[3..x.IndexOf('`', 3)])
            .Distinct()
            .Order(StringComparer.Ordinal);
        AreEqual(string.Join(" ", names), string.Join(" ", names.Where(Validator.ImplicitVariables.Contains)));
    }
}
