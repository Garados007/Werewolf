using W5Logic.Binding;

namespace W5Logic.Tests;

/// <summary>
/// The doc comments (<c>///</c>): what they document, their summary, links and tags, the
/// warnings and the elements page of <c>--write-docs</c>.
/// </summary>
[TestClass]
public class DocCommentTest
{
    private const string Phase = """
        phase P {
            func start { true }
            func next { phase P }
            func background { "b" }
            func theme { "#000000" }
        }

        """;

    private static (BoundProgram Program, DiagnosticBag Diagnostics) Bind(string text)
    {
        var parsed = Compilation.Parse("a.w5logic", text);
        AreEqual(0, parsed.Tree.Diagnostics.Count);
        var diagnostics = new DiagnosticBag();
        var symbols = Binder.BindFile(parsed.File, parsed.Tree, diagnostics);
        return (new BoundProgram(symbols, diagnostics), diagnostics);
    }

    private static CompileResult Compile(string text, bool docs = false)
        => Compilation.Compile([("a.w5logic", Phase + text)], new CompileOptions { WriteDocs = docs });

    private static string Format(CompileResult result) => string.Join("\n", result.Diagnostics);

    [TestMethod]
    public void DocumentsDeclarationsAndMembers()
    {
        var (program, diagnostics) = Bind("""
            /// The hunter.
            ///
            /// Shoots when he dies.
            character Hunter {
                /// Seen by the others.
                func view { character Hunter }
            }
            // an ordinary comment between the doc comment and the element
            /// Abstract base.
            // more
            abstract label L {
                /// The killer.
                with character by;
            }
            /// An option.
            option O;
            sequence S {
                /// First.
                step a { }
                /// Second.
                auto step b { }
            }
            event E {
                target now {
                    /// A step of a target.
                    step c { }
                }
            }
            character Plain { }
            """);
        AreEqual("", string.Join("\n", diagnostics.Items));
        var hunter = program.Characters["Hunter"];
        AreEqual("The hunter.\n\nShoots when he dies.", hunter.Doc!.Text);
        AreEqual("The hunter.", hunter.Doc.Summary);
        AreEqual("Seen by the others.", hunter.Funcs.Single().Doc!.Text);
        AreEqual("Abstract base.", program.Labels["L"].Doc!.Text);
        AreEqual("The killer.", program.Labels["L"].Withs.Single().Doc!.Text);
        AreEqual("An option.", program.Options["O"].Doc!.Text);
        AreEqual("First. Second.", string.Join(" ", program.Sequences["S"].Steps.Select(x => x.Doc!.Text)));
        AreEqual("A step of a target.", program.Events["E"].Targets.Single().Steps.Single().Doc!.Text);
        IsNull(program.Characters["Plain"].Doc);
    }

    [TestMethod]
    public void ParsesTheSummaryLinksAndTags()
    {
        var (program, _) = Bind("""
            /// Wakes up every night
            /// and may kill one player.
            ///
            /// The potions are tracked by [label A] and [label B].
            /// @character is the global, no tag.
            /// @see [voting V]
            /// @see character C
            /// @since 4.8
            /// @param $x the argument
            ///   on two lines
            ///
            /// More text after the tags.
            //// an ordinary comment
            character C { }
            """);
        var doc = program.Characters["C"].Doc!;
        AreEqual("Wakes up every night and may kill one player.", doc.Summary);
        AreEqual("Wakes up every night\nand may kill one player.\n\nThe potions are tracked by [label A] and [label B].\n@character is the global, no tag.\n\nMore text after the tags.", doc.Text);
        AreEqual("see [voting V] | see character C | since 4.8 | param $x the argument on two lines",
            string.Join(" | ", doc.Tags.Select(x => $"{x.Name} {x.Text}")));
        AreEqual("label A | label B | voting V | character C",
            string.Join(" | ", doc.Links.Select(x => $"{x.Kind} {x.Name}")));
    }

    [TestMethod]
    public void ReportsUnknownLinksAndMisplacedDocs()
    {
        var text = """
            /// See [character Hunter] and [character Huntr].
            /// @see label Nothing
            character Hunter {
                func create {
                    /// not here
                    notify x;
                }
            }
            /// nothing after it
            """;
        var result = Compile(text);
        var lines = (Phase + text).Split('\n');
        int Line(string part) => Array.FindIndex(lines, x => x.Contains(part, StringComparison.Ordinal)) + 1;
        int Column(string part) => lines[Line(part) - 1].IndexOf(part, StringComparison.Ordinal) + 1;
        AreEqual(string.Join("\n",
            $"a.w5logic({Line("[character Huntr]")},{Column("[character Huntr]")}): warning W5L1902: The link names character `Huntr`, which is not defined.",
            $"a.w5logic({Line("@see")},{Column("@see")}): warning W5L1902: The link names label `Nothing`, which is not defined.",
            $"a.w5logic({Line("/// not here")},{Column("/// not here")}): warning W5L1902: A doc comment documents a declaration, func, step, with field, setting, template or invariant; there is none after it.",
            $"a.w5logic({Line("/// nothing after it")},1): warning W5L1902: A doc comment documents a declaration, func, step, with field, setting, template or invariant; there is none after it."),
            Format(result));
        AreEqual(1, result.Code.Count);
    }

    [TestMethod]
    public void ADocCommentInAConstructThatIsNotSupportedIsNotReported()
    {
        var result = Compile("""
            /// declarations in an #if
            #if (true)
            /// inside
            option O;
            #end
            """);
        AreEqual("a.w5logic(8,1): error W5L1001: `#if` around declarations is not supported yet.", Format(result));
    }

    [TestMethod]
    public void AnInvariantHasADocComment()
    {
        var result = Compile("""
            /// At most one player has the label.
            invariant i {
                /// not here
                assert(true, "always");
            }
            """);
        AreEqual("a.w5logic(9,5): warning W5L1902: A doc comment documents a declaration, func, step, with field, setting, template or invariant; there is none after it.",
            Format(result));
    }

    [TestMethod]
    public void ChecksTheParamTagsOfTemplatesAndWritesThemOnTheElementsPage()
    {
        var text = """
            /// Adds one.
            /// @param $x the value
            /// @param $y no argument
            /// @param
            template func inc($x) {
                /// not here
                $x + 1
            }
            character C {
                /// The value of [character C].
                /// @param $v the value
                template func value($v) { #inc($v) }
                func create { }
            }
            """;
        var result = Compile(text, docs: true);
        var lines = (Phase + text).Split('\n');
        int Line(string part) => Array.FindIndex(lines, x => x.Contains(part, StringComparison.Ordinal)) + 1;
        int Column(string part) => lines[Line(part) - 1].IndexOf(part, StringComparison.Ordinal) + 1;
        AreEqual(string.Join("\n",
            $"a.w5logic({Line("@param $y")},{Column("@param $y")}): warning W5L1902: `@param` documents `$y`, which is no argument of `#inc`.",
            $"a.w5logic({Array.IndexOf(lines, "/// @param") + 1},5): warning W5L1902: `@param` needs the name of an argument of `#inc`.",
            $"a.w5logic({Line("/// not here")},{Column("/// not here")}): warning W5L1902: A doc comment documents a declaration, func, step, with field, setting, template or invariant; there is none after it."),
            Format(result));
        var page = result.Docs.Single(x => x.HintName == "Elements.md").Text;
        StringAssert.Contains(page, "#### `template func value($v)`\n\nThe value of [character C](#character-c).\n\n- **Argument** $v the value\n");
        StringAssert.EndsWith(page, "## Template functions\n\n### `template func inc($x)`\n\nAdds one.\n\n- **Argument** $x the value\n- **Argument** $y no argument\n- **Argument** \n");
    }

    [TestMethod]
    public void TheElementsPageKeepsCodeAndUnknownLinksAndFindsBaseDocs()
    {
        var result = Compile("""
            /// See `[label L]` and [character Missing] and [character a].
            ///
            /// ```
            /// [character A]
            /// ```
            character A : Base { func create { } }
            /// The small a.
            character a { }
            abstract character Base {
                /// Created.
                func create { }
            }
            """, docs: true);
        // only the link outside of code to an unknown element is reported
        StringAssert.Contains(Format(result), "warning W5L1902: The link names character `Missing`");
        AreEqual(1, result.Diagnostics.Count, Format(result));
        var page = result.Docs.Single(x => x.HintName == "Elements.md").Text;
        StringAssert.Contains(page, "See `[label L]` and [character Missing] and [character a](#character-a-1).");
        StringAssert.Contains(page, "```\n[character A]\n```");
        StringAssert.Contains(page, "| [A](#character-a) |");
        StringAssert.Contains(page, "| [a](#character-a-1) | The small a. |");
        // the func without a doc shows the doc of the base
        StringAssert.Contains(page, "#### `func create`\n\nCreated.");
    }

    [TestMethod]
    public void WritesTheElementsPage()
    {
        var result = Compile("""
            /// The hunter shoots a player when he dies, see [voting HunterKill].
            ///
            /// Second paragraph | with a pipe.
            /// @since 4.8
            /// @see voting HunterKill
            character Hunter : Villager {
                /// Everybody sees the hunter.
                func view { character Hunter }
            }
            abstract character Villager { }
            /// Kills a player.
            voting HunterKill {
                func choice { }
                func empty { }
            }
            """, docs: true);
        AreEqual("", Format(result));
        var page = result.Docs.Single(x => x.HintName == "Elements.md").Text;
        StringAssert.Contains(page, """
            ## Characters

            | Name | Summary |
            |-|-|
            | [Hunter](#character-hunter) | The hunter shoots a player when he dies, see [voting HunterKill](#voting-hunterkill). |
            | [Villager](#character-villager) |  |

            ### character Hunter

            *bases: [character Villager](#character-villager)*

            The hunter shoots a player when he dies, see [voting HunterKill](#voting-hunterkill).

            Second paragraph | with a pipe.

            - **Since** 4.8
            - **See** [voting HunterKill](#voting-hunterkill)

            #### `func view`

            Everybody sees the hunter.

            ### character Villager

            *abstract*

            ## Phases
            """.ReplaceLineEndings("\n"));
        StringAssert.Contains(page, "| [P](#phase-p) |  |");
        StringAssert.Contains(page, "| [HunterKill](#voting-hunterkill) | Kills a player. |");
        StringAssert.EndsWith(page, "### voting HunterKill\n\nKills a player.\n");
    }
}
