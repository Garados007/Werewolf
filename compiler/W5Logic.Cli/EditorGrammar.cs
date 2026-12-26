using System.Text;
using System.Text.RegularExpressions;
using W5Logic.Parsing;
using YamlDotNet.RepresentationModel;

namespace W5Logic.Cli;

/// <summary>
/// Writes the TextMate grammar of the VS Code extension (.vscode/extensions/werewolf-logic).
/// The YAML file is the source: the parts between <c># &lt;generated: name&gt;</c> and
/// <c># &lt;/generated: name&gt;</c> are rebuilt from the keyword and operator lists of the
/// w5logic grammar (<see cref="GrammarDocs"/>), everything else is kept. The JSON file that
/// VS Code loads is converted from the YAML.
/// </summary>
public static partial class EditorGrammar
{
    /// <summary>Path of the YAML source, relative to the repository root.</summary>
    public const string YamlPath = ".vscode/extensions/werewolf-logic/syntaxes/ww-logic.tmLanguage.yaml";

    /// <summary>Path of the JSON grammar that VS Code loads, relative to the repository root.</summary>
    public const string JsonPath = ".vscode/extensions/werewolf-logic/syntaxes/ww-logic.tmLanguage.json";

    [GeneratedRegex(@"^(?<indent>[ ]*)# <(?<end>/?)generated: (?<name>[a-z-]+)>[ ]*$")]
    private static partial Regex Marker();

    /// <summary>The keywords that start a declaration of a game element.</summary>
    private static readonly string[] ElementKinds =
        ["mode", "phase", "scene", "label", "character", "voting", "option", "win", "sequence", "event", "faction"];

    private static readonly string[] Constants = ["true", "false"];

    private static readonly string[] WordOperators = ["in"];

    private static readonly string[] Storage = ["let"];

    /// <summary>Keywords that are only valid before a declaration (no statement uses them).</summary>
    private static readonly string[] DeclarationKeywords = ["abstract", "template", "func", "invariant"];

    /// <summary>Contextual keywords that are used inside statements.</summary>
    private static readonly string[] StatementContextualKeywords = ["with"];

    /// <summary>Operators that are no operators for the highlighting: blocks and groups.</summary>
    private static readonly string[] Brackets = ["(", ")", "{", "}"];

    /// <summary>
    /// Rebuilds the YAML grammar below the repository root <paramref name="root"/> and writes the
    /// JSON grammar next to it.
    /// </summary>
    public static void Write(string root)
    {
        var yamlPath = Path.Combine(root, YamlPath);
        var yaml = UpdateYaml(File.ReadAllText(yamlPath));
        File.WriteAllText(yamlPath, yaml);
        File.WriteAllText(Path.Combine(root, JsonPath), ToJson(yaml));
    }

    /// <summary>Rebuilds the generated sections of <paramref name="yaml"/>.</summary>
    public static string UpdateYaml(string yaml)
    {
        var sections = Sections();
        var lines = yaml.ReplaceLineEndings("\n").Split('\n');
        var output = new StringBuilder();
        var found = new HashSet<string>();
        for (int i = 0; i < lines.Length; i++)
        {
            output.Append(lines[i]);
            if (i < lines.Length - 1)
                output.Append('\n');
            var start = Marker().Match(lines[i]);
            if (!start.Success)
                continue;
            var name = start.Groups["name"].Value;
            var indent = start.Groups["indent"].Value;
            if (start.Groups["end"].Value == "/")
                throw new FormatException($"{YamlPath}:{i + 1}: end marker of '{name}' without a start marker");
            if (!sections.TryGetValue(name, out var content))
                throw new FormatException($"{YamlPath}:{i + 1}: unknown generated section '{name}'");
            if (!found.Add(name))
                throw new FormatException($"{YamlPath}:{i + 1}: generated section '{name}' is used twice");
            var end = i + 1;
            for (; end < lines.Length; end++)
            {
                var m = Marker().Match(lines[end]);
                if (m.Success)
                {
                    if (m.Groups["end"].Value != "/" || m.Groups["name"].Value != name)
                        throw new FormatException($"{YamlPath}:{end + 1}: expected the end marker of '{name}'");
                    break;
                }
            }
            if (end >= lines.Length)
                throw new FormatException($"{YamlPath}:{i + 1}: generated section '{name}' is not closed");
            foreach (var line in content.Split('\n'))
                output.Append(indent).Append(line).Append('\n');
            output.Append(lines[end]);
            if (end < lines.Length - 1)
                output.Append('\n');
            i = end;
        }
        var missing = sections.Keys.Where(x => !found.Contains(x)).Order(StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
            throw new FormatException($"{YamlPath}: generated sections without markers: {string.Join(", ", missing)}");
        return output.ToString();
    }

    /// <summary>The content of each generated section, without the indentation of its marker.</summary>
    private static Dictionary<string, string> Sections()
    {
        var keywords = GrammarDocs.Keywords.ToHashSet(StringComparer.Ordinal);
        var contextual = GrammarDocs.ContextualKeywords.ToHashSet(StringComparer.Ordinal);
        string[] Known(string[] words, HashSet<string> set, string list)
        {
            var unknown = words.Where(x => !set.Contains(x)).ToList();
            if (unknown.Count > 0)
                throw new InvalidOperationException($"not in GrammarDocs.{list}: {string.Join(", ", unknown)}");
            return words;
        }
        var kinds = Known(ElementKinds, keywords, "Keywords");
        var constants = Known(Constants, keywords, "Keywords");
        var wordOperators = Known(WordOperators, keywords, "Keywords");
        var storage = Known(Storage, keywords, "Keywords");
        var declaration = Known(DeclarationKeywords, keywords, "Keywords");
        // Every other keyword is highlighted as control flow, so new keywords show up without a change here.
        var control = keywords
            .Except(kinds).Except(constants).Except(wordOperators).Except(storage).Except(declaration)
            .Concat(Known(StatementContextualKeywords, contextual, "ContextualKeywords"))
            .ToArray();
        var directives = GrammarDocs.Operators.Where(x => x.StartsWith('#')).ToArray();
        var operators = GrammarDocs.Operators.Except(directives).Except(Brackets).ToArray();

        return new()
        {
            ["first-level-begin"] = $"begin: {Quote($@"\b(?:({Words(Known(["abstract"], keywords, "Keywords"))})|({Words(kinds)}))\b")}",
            ["element-kinds"] = Rule($@"\b({Words(kinds)})\b", "storage.type"),
            ["contextual-keywords"] = Rule($@"\b({Words(GrammarDocs.ContextualKeywords)})\b", "keyword.other"),
            ["keywords"] = string.Join("\n",
                Rule($@"\b({Words(constants)})\b", "constant.language"),
                Rule($@"\b({Words(wordOperators)})\b", "keyword.operator.word"),
                Rule($@"\b({Words(storage)})\b", "storage.type"),
                Rule($@"\b({Words(control)})\b", "keyword.control")),
            ["operators"] = Rule($"({Alternation(operators)})", "keyword.operator"),
            ["directives"] = $"match: {Quote($@"({Alternation(directives)})(?!\w)")}\nname: keyword.control.directive",
            ["type-ref-begin"] = $"- begin: {Quote($@"\b({Words(kinds)})\b")}",
        };
    }

    private static string Rule(string match, string scope)
        => $"- match: {Quote(match)}\n  name: {scope}";

    /// <summary>Sorted alternation of words (no escaping needed: letters only).</summary>
    private static string Words(IEnumerable<string> words)
        => string.Join("|", words.Order(StringComparer.Ordinal));

    /// <summary>
    /// Alternation of literal operators for Oniguruma, longest first so that an operator wins
    /// over its prefixes (<c>&lt;=</c> before <c>&lt;</c>).
    /// </summary>
    private static string Alternation(IEnumerable<string> operators)
        => string.Join("|", operators
            .OrderByDescending(x => x.Length)
            .ThenBy(x => x, StringComparer.Ordinal)
            .Select(Escape));

    private static string Escape(string literal)
    {
        var result = new StringBuilder();
        foreach (var c in literal)
        {
            if (@"\^$.|?*+()[]{}".Contains(c))
                result.Append('\\');
            result.Append(c);
        }
        return result.ToString();
    }

    /// <summary>A single-quoted YAML scalar: no escapes except a doubled quote.</summary>
    private static string Quote(string value) => $"'{value.Replace("'", "''")}'";

    /// <summary>
    /// Converts the YAML grammar into the JSON file of the extension: 2-space indentation, keys in
    /// the order of the YAML file, every scalar a string, LF line endings and a final newline.
    /// </summary>
    public static string ToJson(string yaml)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        var output = new StringBuilder();
        WriteJson(output, stream.Documents.Single().RootNode, 0);
        output.Append('\n');
        return output.ToString();
    }

    private static void WriteJson(StringBuilder output, YamlNode node, int depth)
    {
        switch (node)
        {
            case YamlScalarNode scalar:
                WriteString(output, scalar.Value ?? "");
                break;
            case YamlSequenceNode sequence:
                if (sequence.Children.Count == 0)
                {
                    output.Append("[]");
                    break;
                }
                output.Append('[');
                for (int i = 0; i < sequence.Children.Count; i++)
                {
                    output.Append(i == 0 ? "\n" : ",\n").Append(' ', 2 * (depth + 1));
                    WriteJson(output, sequence.Children[i], depth + 1);
                }
                output.Append('\n').Append(' ', 2 * depth).Append(']');
                break;
            case YamlMappingNode mapping:
                if (mapping.Children.Count == 0)
                {
                    output.Append("{}");
                    break;
                }
                output.Append('{');
                var first = true;
                foreach (var (key, value) in mapping.Children)
                {
                    output.Append(first ? "\n" : ",\n").Append(' ', 2 * (depth + 1));
                    first = false;
                    WriteString(output, ((YamlScalarNode)key).Value ?? "");
                    output.Append(": ");
                    WriteJson(output, value, depth + 1);
                }
                output.Append('\n').Append(' ', 2 * depth).Append('}');
                break;
            default:
                throw new FormatException($"unsupported YAML node {node.NodeType} at {node.Start}");
        }
    }

    /// <summary>A JSON string escaped like <c>JSON.stringify</c> does it.</summary>
    private static void WriteString(StringBuilder output, string value)
    {
        output.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': output.Append("\\\""); break;
                case '\\': output.Append("\\\\"); break;
                case '\n': output.Append("\\n"); break;
                case '\r': output.Append("\\r"); break;
                case '\t': output.Append("\\t"); break;
                case '\b': output.Append("\\b"); break;
                case '\f': output.Append("\\f"); break;
                default:
                    if (c < 0x20)
                        output.Append($"\\u{(int)c:x4}");
                    else
                        output.Append(c);
                    break;
            }
        }
        output.Append('"');
    }
}
