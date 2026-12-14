namespace W5Logic.Tests;

/// <summary>
/// The class set of each real mode: the mode classes are in the namespace of the group, the
/// other classes of a mode in its own namespace, and a mode name that can't be such a namespace
/// is an error.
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

    private static CompileResult Compile(string text)
        => Compilation.Compile([("a.w5logic", text)], new CompileOptions { Namespace = "Test" });

    private static string Format(CompileResult result)
        => string.Join("\n", result.Diagnostics);

    /// <summary>The code of the namespace <c>Test.&lt;mode&gt;</c>.</summary>
    private static string ModeCode(string code, string mode)
    {
        var start = code.IndexOf($"namespace Test.{mode}\n{{\n", StringComparison.Ordinal);
        IsTrue(start >= 0, code);
        var end = code.IndexOf("\nnamespace ", start + 1, StringComparison.Ordinal);
        return end < 0 ? code[start..] : code[start..end];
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
}
