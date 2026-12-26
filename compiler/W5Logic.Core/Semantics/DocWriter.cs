using W5Logic.Binding;

namespace W5Logic;

/// <summary>
/// The doc comments of the elements: their checks and the elements page (<c>Elements.md</c>) of
/// <c>--write-docs</c>, one section per element with its doc and the docs of its members.
/// </summary>
internal static class DocWriter
{
    public const string FileName = "Elements.md";

    /// <summary>The doc comments of an element and of its members.</summary>
    private static IEnumerable<DocComment> Docs(Symbol symbol)
    {
        IEnumerable<DocComment?> docs = [symbol.Doc];
        if (symbol is CodeSymbol code)
            docs = docs.Concat(code.Funcs.Select(x => x.Doc));
        if (symbol is LabelSymbol label)
            docs = docs.Concat(label.Withs.Select(x => x.Doc));
        if (symbol is ModeSymbol mode)
            docs = docs.Concat(mode.Settings.Select(x => x.Doc));
        if (symbol is SequenceSymbol sequence)
            docs = docs.Concat(sequence.Steps.Select(x => x.Doc));
        if (symbol is EventSymbol @event)
            docs = docs.Concat(@event.Targets.SelectMany(x => x.Steps).Select(x => x.Doc));
        return docs.OfType<DocComment>();
    }

    /// <summary>Reports the links to unknown elements and the misplaced tags.</summary>
    public static void Check(BoundProgram program)
    {
        foreach (var symbol in program.All)
            foreach (var doc in Docs(symbol))
                doc.Check(program);
        foreach (var template in program.Templates.Values.Concat(program.All.SelectMany(x => x.Templates)))
            template.Doc?.Check(program, template);
    }

    /// <summary><c>template func name($a, $b)</c></summary>
    private static string Signature(BoundTemplate template)
        => $"template func {template.Name.Text}({string.Join(", ", template.Parameters.Select(x => x.Text))})";

    /// <summary><c>with option{A, B} name = option A</c>, <c>with name = 3</c></summary>
    private static string Signature(SettingSymbol setting)
    {
        var type = setting.KindName is { } kind ? kind.Text : null;
        if (type is not null && setting.Restriction is { } restriction)
            type += "{" + string.Join(", ", restriction.Select(x => x?.Display ?? "")) + "}";
        var value = setting.Default is { } constant ? $" = {constant.Display}" : "";
        return $"with {(type is null ? "" : type + " ")}{setting.Name.Text}{value}";
    }

    private static readonly (SymbolKind Kind, string Title)[] Sections =
    [
        (SymbolKind.Mode, "Modes"),
        (SymbolKind.Character, "Characters"),
        (SymbolKind.Win, "Win conditions"),
        (SymbolKind.Phase, "Phases"),
        (SymbolKind.Scene, "Scenes"),
        (SymbolKind.Label, "Labels"),
        (SymbolKind.Voting, "Votings"),
        (SymbolKind.Option, "Options"),
        (SymbolKind.Sequence, "Sequences"),
        (SymbolKind.Event, "Events"),
        (SymbolKind.Faction, "Factions"),
    ];

    /// <summary>
    /// The anchors of the sections of the elements (<c>kind Name</c> → anchor), as GitHub
    /// creates them from the headings: lower case, a repeated one with <c>-1</c>, <c>-2</c>, ...
    /// </summary>
    private static Dictionary<string, string> Anchors(IEnumerable<Symbol> symbols)
    {
        var result = new Dictionary<string, string>();
        var used = new HashSet<string>();
        foreach (var symbol in symbols)
        {
            var anchor = $"{symbol.KindName}-{symbol.Name.Text}".ToLowerInvariant();
            var unique = anchor;
            for (var i = 1; !used.Add(unique); i++)
                unique = $"{anchor}-{i}";
            result[$"{symbol.KindName} {symbol.Name.Text}"] = unique;
        }
        return result;
    }

    /// <summary>
    /// The elements page: every element by kind and name, with its docs. The members without a
    /// doc of their own show the doc of the nearest base (the inheritance must be resolved).
    /// </summary>
    public static string Write(BoundProgram program)
    {
        var ordered = Sections
            .Select(x => (x.Title, Symbols: program.Table(x.Kind).Values.OrderBy(x => x.Name.Text, StringComparer.Ordinal).ToList()))
            .Where(x => x.Symbols.Count > 0)
            .ToList();
        var anchors = Anchors(ordered.SelectMany(x => x.Symbols));
        string? anchor(string kind, string name) => anchors.TryGetValue($"{kind} {name}", out var value) ? value : null;
        var output = new Output();
        output.WriteLine("# Elements");
        output.WriteLine();
        output.WriteLine("Generated from the doc comments (`///`) of the logic.");
        foreach (var (title, symbols) in ordered)
        {
            output.WriteLine();
            output.WriteLine($"## {title}");
            output.WriteLine();
            output.WriteLine("| Name | Summary |");
            output.WriteLine("|-|-|");
            foreach (var symbol in symbols)
                output.WriteLine($"| [{symbol.Name.Text}](#{anchor(symbol.KindName, symbol.Name.Text)}) | {DocComment.WithLinks(symbol.Doc?.Summary ?? "", anchor).Replace("|", "\\|")} |");
            foreach (var symbol in symbols)
                WriteSymbol(output, symbol, anchor);
        }
        var templates = program.Templates.Values.OrderBy(x => x.Name.Text, StringComparer.Ordinal).ToList();
        if (templates.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("## Template functions");
            foreach (var template in templates)
            {
                output.WriteLine();
                output.WriteLine($"### `{Signature(template)}`");
                WriteDoc(output, template.Doc, anchor);
            }
        }
        return output.ToString();
    }

    private static void WriteSymbol(Output output, Symbol symbol, Func<string, string, string?> anchor)
    {
        output.WriteLine();
        output.WriteLine($"### {symbol.KindName} {symbol.Name.Text}");
        var facts = new List<string>();
        if (symbol.IsAbstract)
            facts.Add("abstract");
        if (symbol.Bases.Count > 0)
            facts.Add("bases: " + string.Join(", ", symbol.Bases.Select(x
                => DocComment.WithLinks($"[{symbol.KindName} {x.Text}]", anchor))));
        if (facts.Count > 0)
        {
            output.WriteLine();
            output.WriteLine($"*{string.Join("; ", facts)}*");
        }
        WriteDoc(output, symbol.Doc, anchor);
        var members = new List<(string Name, DocComment? Doc)>();
        if (symbol is LabelSymbol label)
            members.AddRange(label.Withs.Select(x => ($"with {x.Type.Text} {x.Name.Text}", x.Doc)));
        if (symbol is ModeSymbol mode)
            members.AddRange(mode.Settings.Select(x => (Signature(x), x.Doc)));
        if (symbol is CodeSymbol code)
            members.AddRange(code.Funcs.Select(x => ($"func {x.Name.Text}", x.Doc ?? code.Merged().Get(x.Name.Text)?.Doc)));
        if (symbol is SequenceSymbol sequence)
            members.AddRange(sequence.Steps.Select(x => ($"{(x.IsAuto ? "auto " : "")}step {x.Name.Text}",
                x.Doc ?? sequence.Merged().Steps.Find(y => y.Name.Text == x.Name.Text)?.Doc)));
        if (symbol is EventSymbol @event)
            foreach (var target in @event.Targets)
            {
                var scope = target.TargetSpecifier is { } specifier ? specifier.ToString().ToLowerInvariant() + " " : "";
                members.AddRange(target.Steps.Select(x => ($"target {scope}{target.Target.Text}: {(x.IsAuto ? "auto " : "")}step {x.Name.Text}", x.Doc)));
            }
        members.AddRange(symbol.Templates.Select(x => (Signature(x), x.Doc)));
        foreach (var (name, doc) in members.Where(x => x.Doc is not null))
        {
            output.WriteLine();
            output.WriteLine($"#### `{name}`");
            WriteDoc(output, doc, anchor);
        }
    }

    /// <summary>The text and the tags, each part after a blank line.</summary>
    private static void WriteDoc(Output output, DocComment? doc, Func<string, string, string?> anchor)
    {
        if (doc is null)
            return;
        if (doc.Text.Length > 0)
        {
            output.WriteLine();
            output.WriteLine(DocComment.WithLinks(doc.Text, anchor));
        }
        if (doc.Tags.Count > 0)
            output.WriteLine();
        foreach (var tag in doc.Tags)
        {
            var text = tag.Name == "see" ? DocComment.SeeText(tag.Text, anchor) : DocComment.WithLinks(tag.Text, anchor);
            output.WriteLine(tag.Name switch
            {
                "param" => $"- **Argument** {text}",
                "see" => $"- **See** {text}",
                "since" => $"- **Since** {text}",
                _ => $"- **{tag.Name}** {text}",
            });
        }
    }
}
