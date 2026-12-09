using W5Logic.Binding;

namespace W5Logic.Tests;

/// <summary>
/// The <see cref="Binder"/>: the symbols of the declarations, the syntax of the bound nodes and
/// the inheritance.
/// </summary>
[TestClass]
public class BinderTest
{
    private static (BoundProgram Program, DiagnosticBag Diagnostics) Bind(string text)
    {
        var parsed = Compilation.Parse("a.w5logic", text);
        AreEqual(0, parsed.Tree.Diagnostics.Count);
        var diagnostics = new DiagnosticBag();
        var symbols = Binder.BindFile(parsed.File, parsed.Tree, diagnostics);
        return (new BoundProgram(symbols, diagnostics), diagnostics);
    }

    private static string Format(DiagnosticBag diagnostics) => string.Join("\n", diagnostics.Items);

    [TestMethod]
    public void BindsTheDeclarationsInOrder()
    {
        var text = """
            option O;
            abstract character B { }
            character A : B { func enable { true } }
            """;
        var (program, diagnostics) = Bind(text);
        AreEqual("", Format(diagnostics));
        // kind by kind, each kind in declaration order
        CollectionAssert.AreEqual(
            new[] { "Character B", "Character A", "Option O" },
            program.All.Select(x => $"{x.Kind} {x.Name.Text}").ToList());
        var b = program.Characters["B"];
        IsTrue(b.IsAbstract);
        // the place of an abstract element starts at `abstract`
        AreEqual(text.IndexOf("abstract", StringComparison.Ordinal), b.Location!.Span.Start);
        AreEqual("B", program.Characters["A"].Bases.Single().Text);
        AreEqual("enable", program.Characters["A"].Funcs.Single().Name.Text);
    }

    [TestMethod]
    public void BoundNodesCarryTheirSyntax()
    {
        var (program, diagnostics) = Bind("""
            character A {
                func create {
                    let $x = @character | filter($c, !has($c, label L) && 1 + 2 > 0);
                    if let $first = $x | get(0) { notify character N({ $first }); }
                    for let $c = $x { notify sequence S $c; }
                    #if (true) spawn event *; #end
                }
            }
            """);
        AreEqual("", Format(diagnostics));
        var nodes = program.Characters["A"].Funcs.Single().Body
            .GetAll(_ => true)
            .OfType<BoundNode>()
            .ToList();
        IsTrue(nodes.Count > 20, $"{nodes.Count}");
        foreach (var node in nodes)
        {
            IsNotNull(node.Syntax, node.GetType().Name);
            AreEqual(node.Syntax.Span, node.Location!.Span, node.GetType().Name);
        }
        var names = nodes
            .OfType<IBoundParent>()
            .SelectMany(x => x.GetChildren())
            .OfType<Identifier>()
            .ToList();
        IsTrue(names.Count > 5, $"{names.Count}");
        foreach (var name in names)
        {
            AreEqual(name.Text, name.Token!.Text);
            AreEqual(name.Token.Span, name.Location!.Span);
        }
    }

    [TestMethod]
    public void ResolvesTheInheritanceOnce()
    {
        var (program, diagnostics) = Bind("""
            abstract label A { target { character } with int x; func view { true } }
            abstract label B : A { target { phase } with bool x; }
            label C : B { }
            label D : B { with string y; }
            abstract label U { target { character } }
            """);
        Binder.CheckInheritance(program);
        AreEqual("", Format(diagnostics));
        Binder.ResolveInheritance(program);
        Binder.ResolveInheritance(program);
        // the conflict of `x` between A and B is reported once, although B is a base of C and D
        AreEqual(1, diagnostics.Items.Count(x => x.IsError), Format(diagnostics));
        var b = program.Labels["B"];
        AreSame(b.Resolved, program.Labels["B"].Resolved);
        var d = program.Labels["D"].Resolved;
        AreEqual(LogicTools.LabelTarget.Character | LogicTools.LabelTarget.Phase, d.Target);
        CollectionAssert.AreEqual(new[] { "y", "x" }, d.Withs.Select(x => x.Name.Text).ToList());
        // a merged func has no syntax of its own
        IsNull(d.Funcs.Single().Syntax);
        // the declared members stay as they are
        AreEqual(LogicTools.LabelTarget.Character, program.Labels["A"].Target);
        AreEqual(1, program.Labels["D"].Withs.Count);
        // abstract elements are only resolved as a base
        IsTrue(program.Labels["A"].IsResolved);
        IsFalse(program.Labels["U"].IsResolved);
    }

    /// <summary>
    /// A character or win inherited twice (a repeated base or a diamond) is listed once, at
    /// its first place.
    /// </summary>
    [TestMethod]
    public void MergesTheCharactersAndWinsOfModesOnce()
    {
        var (program, diagnostics) = Bind("""
            mode Repeated : MB, MB { character { A1 } }
            abstract mode MB { character { A3 } win { W } }
            mode Diamond : MB1, MB2 { character { A1 } win { W2 } }
            abstract mode MB1 : MB0 { character { A2 } }
            abstract mode MB2 : MB0 { character { A1, A4 } win { W } }
            abstract mode MB0 { character { A3 } win { W } }
            """);
        Binder.CheckInheritance(program);
        Binder.ResolveInheritance(program);
        AreEqual("", Format(diagnostics));
        var repeated = program.Modes["Repeated"].Resolved;
        CollectionAssert.AreEqual(new[] { "A1", "A3" }, repeated.Characters.Select(x => x.Text).ToList());
        CollectionAssert.AreEqual(new[] { "W" }, repeated.Wins.Select(x => x.Text).ToList());
        var diamond = program.Modes["Diamond"].Resolved;
        CollectionAssert.AreEqual(new[] { "A1", "A2", "A3", "A4" }, diamond.Characters.Select(x => x.Text).ToList());
        CollectionAssert.AreEqual(new[] { "W2", "W" }, diamond.Wins.Select(x => x.Text).ToList());
        // the declared members stay as they are
        CollectionAssert.AreEqual(new[] { "A1" }, program.Modes["Repeated"].Characters.Select(x => x.Text).ToList());
    }

    [TestMethod]
    public void TheMembersOfWinsSequencesAndEventsAreNotInherited()
    {
        var (program, diagnostics) = Bind("""
            abstract win A { func check { true } }
            win B : A { }
            abstract sequence S { step a { notify x; } }
            sequence T : S { }
            abstract event E { func enable { true } }
            event F : E { }
            """);
        Binder.CheckInheritance(program);
        Binder.ResolveInheritance(program);
        AreEqual("", Format(diagnostics));
        AreSame(program.Wins["B"], program.Wins["B"].Resolved);
        AreSame(program.Sequences["T"], program.Sequences["T"].Resolved);
        AreSame(program.Events["F"], program.Events["F"].Resolved);
    }
}
