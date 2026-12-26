namespace W5Logic.Tests;

/// <summary>
/// Every function with wrong arguments (too few, too many, wrong kinds, named) gives diagnostics,
/// never an internal error of the compiler.
/// </summary>
[TestClass]
public class FunctionArgumentsTest
{
    private static readonly string[] Arguments =
    [
        "",
        "1",
        "$this",
        "x = 1",
        "label L",
        "1, 2",
        "$this, label L",
        "$this, label L, x",
        "$this, label L, x = 1",
        "$this, character C",
        "$x, true",
        "1, 2, 3",
        "{1}, {2}",
        "1, label L",
        "label L, label L",
        "$this, 1",
        "\"a\", character C",
    ];

    public static IEnumerable<object[]> Calls
        => Functions.Registry.CallFunctions.Keys.SelectMany(name => Arguments.Select(args => new object[] { $"{name}({args})" }))
            .Concat(Functions.Registry.PipedFunctions.Keys.SelectMany(name => Arguments.Select(args => new object[] { $"@character | {name}({args})" })));

    [TestMethod]
    [DynamicData(nameof(Calls))]
    public void WrongArgumentsAreNoInternalError(string call)
    {
        var result = Compilation.Compile([("a.w5logic", $$"""
            label L { target { character } with int x; }
            character C { func create { let $y = {{call}}; notify character N({ $this }); } }
            """)], new CompileOptions { Namespace = "Test" });
        var internalErrors = result.Diagnostics.Where(x => x.Code == DiagnosticCodes.Internal).ToList();
        AreEqual(0, internalErrors.Count, string.Join("\n", result.Diagnostics));
        if (!result.HasErrors)
            CSharpCheck.Compiles(result.Code.Single().Text);
    }

    /// <summary>Arguments with the names of mode settings, for a source with a real mode that declares them.</summary>
    private static readonly string[] SettingArguments =
    [
        "b",
        "i",
        "s",
        "o",
        "who",
        "nothing",
        "b, i",
        "x = b",
        "option O",
        "setting(b)",
    ];

    public static IEnumerable<object[]> SettingCalls
        => Functions.Registry.CallFunctions.Keys.SelectMany(name => SettingArguments.Select(args => new object[] { $"{name}({args})" }))
            .Concat(Functions.Registry.PipedFunctions.Keys.SelectMany(name => SettingArguments.Select(args => new object[] { $"@character | {name}({args})" })));

    /// <summary>The functions with setting names as arguments, in a mode group with a real mode.</summary>
    [TestMethod]
    [DynamicData(nameof(SettingCalls))]
    public void SettingArgumentsAreNoInternalError(string call)
    {
        var result = Compilation.Compile([("a.w5logic", $$"""
            option O;
            mode M {
                character { C }
                with bool b = true;
                with int{0, 5} i = 1;
                with string{"a"} s = "a";
                with option{O} o = option O;
                with character who;
            }
            phase P { func next { phase P } func background { "" } func theme { "#000000" } func start { true } }
            label L { target { character } with int x; }
            character C { func create { let $y = {{call}}; notify character N({ $this }); } }
            """)], new CompileOptions { Namespace = "Test" });
        var internalErrors = result.Diagnostics.Where(x => x.Code == DiagnosticCodes.Internal).ToList();
        AreEqual(0, internalErrors.Count, string.Join("\n", result.Diagnostics));
        if (!result.HasErrors)
            CSharpCheck.Compiles(result.Code.Single().Text);
    }

    /// <summary>Arguments with factions, for a source that declares one.</summary>
    private static readonly string[] FactionArguments =
    [
        "faction F",
        "$this, faction F",
        "$this, faction F, faction F",
        "faction F, $this",
        "$this, faction_of($this)",
        "{ faction F }",
        "$this, { faction F }",
    ];

    public static IEnumerable<object[]> FactionCalls
        => Functions.Registry.CallFunctions.Keys.SelectMany(name => FactionArguments.Select(args => new object[] { $"{name}({args})" }))
            .Concat(Functions.Registry.PipedFunctions.Keys.SelectMany(name => FactionArguments.Select(args => new object[] { $"@character | {name}({args})" })));

    /// <summary>The functions with factions as arguments, in a mode group that declares factions.</summary>
    [TestMethod]
    [DynamicData(nameof(FactionCalls))]
    public void FactionArgumentsAreNoInternalError(string call)
    {
        var result = Compilation.Compile([("a.w5logic", $$"""
            faction F;
            label L { target { character } with int x; with faction side; }
            character C { faction F; func create { let $y = {{call}}; notify character N({ $this }); } }
            """)], new CompileOptions { Namespace = "Test" });
        var internalErrors = result.Diagnostics.Where(x => x.Code == DiagnosticCodes.Internal).ToList();
        AreEqual(0, internalErrors.Count, string.Join("\n", result.Diagnostics));
        if (!result.HasErrors)
            CSharpCheck.Compiles(result.Code.Single().Text);
    }

    /// <summary>The functions in an invariant, where the built-ins of the invariants are allowed.</summary>
    public static IEnumerable<object[]> InvariantCalls
        => Functions.Registry.CallFunctions.Keys.SelectMany(name => Arguments.Select(args => new object[] { $"{name}({args})" }));

    [TestMethod]
    [DynamicData(nameof(InvariantCalls))]
    public void WrongArgumentsInAnInvariantAreNoInternalError(string call)
    {
        var result = Compilation.Compile([("a.w5logic", $$"""
            label L { target { character } with int x; }
            character C { }
            invariant I { for let $c = @all_character { let $y = {{call.Replace("$this", "$c")}}; } }
            """)], new CompileOptions { Namespace = "Test" });
        var internalErrors = result.Diagnostics.Where(x => x.Code == DiagnosticCodes.Internal).ToList();
        AreEqual(0, internalErrors.Count, string.Join("\n", result.Diagnostics));
        if (!result.HasErrors)
            CSharpCheck.Compiles(result.Code.Single().Text);
    }
}
