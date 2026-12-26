using System.Text;
using System.Text.RegularExpressions;

namespace W5Logic.Binding;

/// <summary>
/// The doc comment (<c>///</c> lines) of a declaration, func, step or <c>with</c> field: Markdown
/// for the people who write or review the logic. The first paragraph is the summary. Links
/// <c>[kind Name]</c> name an element and are checked (<see cref="Check"/>). Lines that start
/// with a tag are not part of the text: <c>@param $name text</c> (an argument of a template
/// function), <c>@see target</c> and <c>@since version</c>; a tag ends at the next blank line or
/// tag. Other words with <c>@</c> at the start of a line are text (<c>@character</c>).
/// </summary>
internal sealed class DocComment
{
    /// <summary>A link <c>[kind Name]</c> in the text or a tag.</summary>
    public sealed record Link(string Kind, string Name, Location Location);

    /// <summary>A tag line: <c>@name text</c>.</summary>
    public sealed record Tag(string Name, string Text, Location Location);

    /// <summary>The tags a doc comment may have.</summary>
    public static readonly IReadOnlyList<string> TagNames = ["param", "see", "since"];

    /// <summary>The kinds of elements that a link can name.</summary>
    public static readonly IReadOnlyList<string> LinkKinds =
        ["mode", "character", "label", "phase", "scene", "voting", "option", "win", "sequence", "event", "faction"];

    private static readonly Regex LinkPattern = new(
        @"\[(mode|character|label|phase|scene|voting|option|win|sequence|event|faction) ([A-Za-z_][A-Za-z0-9_]*)\]",
        RegexOptions.CultureInvariant);

    /// <summary>Inline code: links in it are text.</summary>
    private static readonly Regex CodePattern = new("`[^`]*`", RegexOptions.CultureInvariant);

    private static readonly Regex SeePattern = new(
        @"^\[?(mode|character|label|phase|scene|voting|option|win|sequence|event) ([A-Za-z_][A-Za-z0-9_]*)\]?$",
        RegexOptions.CultureInvariant);

    /// <summary>The text without the tag lines (Markdown, lines joined with <c>\n</c>).</summary>
    public string Text { get; }

    /// <summary>The first paragraph of <see cref="Text"/> in one line.</summary>
    public string Summary { get; }

    public IReadOnlyList<Tag> Tags { get; }

    /// <summary>The links of the text and of the <c>@see</c> tags.</summary>
    public IReadOnlyList<Link> Links { get; }

    /// <summary>The place of the whole comment.</summary>
    public Location Location { get; }

    private DocComment(string text, IReadOnlyList<Tag> tags, IReadOnlyList<Link> links, Location location)
    {
        Text = text;
        Tags = tags;
        Links = links;
        Location = location;
        var summary = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            if (line.Trim().Length == 0)
            {
                if (summary.Count > 0)
                    break;
                continue;
            }
            summary.Add(line.Trim());
        }
        Summary = string.Join(" ", summary);
    }

    /// <summary>
    /// Parses the <c>///</c> lines of one comment (each with its place).
    /// </summary>
    public static DocComment Parse(IReadOnlyList<(string Text, Location Location)> lines)
    {
        var text = new List<string>();
        var tags = new List<Tag>();
        var links = new List<Link>();
        (string Name, StringBuilder Text, Location Location)? tag = null;
        void EndTag()
        {
            if (tag is { } current)
                tags.Add(new Tag(current.Name, current.Text.ToString().Trim(), current.Location));
            tag = null;
        }
        var fence = false;
        foreach (var (raw, location) in lines)
        {
            // `/// text`: one space after the slashes belongs to the comment syntax
            var offset = raw.StartsWith("/// ", StringComparison.Ordinal) ? 4 : 3;
            var line = raw.Substring(offset).TrimEnd();
            var trimmed = line.TrimStart();
            var column = location.Span.Start + offset + (line.Length - trimmed.Length);
            // a tag starts a line; other words with @ are text (the globals: `@character`)
            var end = trimmed.IndexOf(' ');
            var name = trimmed.StartsWith("@", StringComparison.Ordinal)
                ? (end < 0 ? trimmed.Substring(1) : trimmed.Substring(1, end - 1))
                : null;
            if (name is not null && TagNames.Contains(name))
            {
                EndTag();
                var tagLocation = new Location(location.File, new Syntax.TextSpan(column, trimmed.Length));
                tag = (name, new StringBuilder(end < 0 ? "" : trimmed.Substring(end + 1)), tagLocation);
                FindLinks(trimmed, column, location, links);
                continue;
            }
            if (tag is { } open)
            {
                if (trimmed.Length == 0)
                {
                    EndTag();
                    text.Add("");
                }
                else
                {
                    _ = open.Text.Append(' ').Append(trimmed);
                    FindLinks(trimmed, column, location, links);
                }
                continue;
            }
            text.Add(line);
            // a code block (```) has no links
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
                fence = !fence;
            else if (!fence)
                FindLinks(line, location.Span.Start + offset, location, links);
        }
        EndTag();
        foreach (var see in tags.Where(x => x.Name == "see"))
        {
            var match = SeePattern.Match(see.Text);
            if (match.Success && !see.Text.StartsWith("[", StringComparison.Ordinal))
                links.Add(new Link(match.Groups[1].Value, match.Groups[2].Value, see.Location));
        }
        // the blank lines at the start and the end are no part of the text
        while (text.Count > 0 && text[0].Trim().Length == 0)
            text.RemoveAt(0);
        while (text.Count > 0 && text[^1].Trim().Length == 0)
            text.RemoveAt(text.Count - 1);
        var first = lines[0].Location;
        var last = lines[^1].Location;
        return new DocComment(
            string.Join("\n", text),
            tags,
            links,
            new Location(first.File, Syntax.TextSpan.FromBounds(first.Span.Start, last.Span.End)));
    }

    /// <summary>The links of a line outside of inline code.</summary>
    private static IEnumerable<Match> LinkMatches(string line)
    {
        var code = CodePattern.Matches(line).Cast<Match>().ToList();
        return LinkPattern.Matches(line).Cast<Match>()
            .Where(x => !code.Any(y => x.Index >= y.Index && x.Index < y.Index + y.Length));
    }

    private static void FindLinks(string line, int start, Location location, List<Link> links)
    {
        foreach (var match in LinkMatches(line))
            links.Add(new Link(
                match.Groups[1].Value,
                match.Groups[2].Value,
                new Location(location.File, new Syntax.TextSpan(start + match.Index, match.Length))));
    }

    /// <summary>
    /// Reports the links to elements that don't exist and the tags at a place where they mean
    /// nothing: <c>@param</c> is only for the parameters of a template function
    /// (<paramref name="template"/>).
    /// </summary>
    public void Check(BoundProgram program, BoundTemplate? template = null)
    {
        foreach (var link in Links)
        {
            var kind = (SymbolKind)Enum.Parse(typeof(SymbolKind), link.Kind, ignoreCase: true);
            if (!program.Table(kind).ContainsKey(link.Name))
                program.Diagnostics.Warning(DiagnosticCodes.DocComment, link.Location,
                    $"The link names {link.Kind} `{link.Name}`, which is not defined.");
        }
        foreach (var tag in Tags.Where(x => x.Name == "param"))
        {
            if (template is null)
            {
                program.Diagnostics.Warning(DiagnosticCodes.DocComment, tag.Location,
                    "`@param` documents an argument of a template function; there is none here.");
                continue;
            }
            var name = ParamName(tag);
            if (!template.Parameters.Any(x => x.Text == name))
                program.Diagnostics.Warning(DiagnosticCodes.DocComment, tag.Location, name.Length == 0
                    ? $"`@param` needs the name of an argument of `{template.Display}`."
                    : $"`@param` documents `{name}`, which is no argument of `{template.Display}`.");
        }
    }

    /// <summary>The name of the argument of a <c>@param</c> tag: its first word.</summary>
    public static string ParamName(Tag tag)
    {
        var end = tag.Text.IndexOf(' ');
        return end < 0 ? tag.Text : tag.Text.Substring(0, end);
    }

    /// <summary>
    /// The Markdown of <paramref name="text"/> with the links <c>[kind Name]</c> as links to
    /// <c>#anchor</c>; a link without an anchor (<paramref name="anchor"/> gives <c>null</c>: the
    /// element doesn't exist) and a link in code stay as written.
    /// </summary>
    public static string WithLinks(string text, Func<string, string, string?> anchor)
    {
        var fence = false;
        return string.Join("\n", text.Split('\n').Select(line =>
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                fence = !fence;
                return line;
            }
            if (fence)
                return line;
            var result = new StringBuilder();
            var position = 0;
            foreach (var match in LinkMatches(line))
            {
                var (kind, name) = (match.Groups[1].Value, match.Groups[2].Value);
                _ = result.Append(line, position, match.Index - position);
                _ = anchor(kind, name) is { } target
                    ? result.Append($"[{kind} {name}](#{target})")
                    : result.Append(match.Value);
                position = match.Index + match.Length;
            }
            return result.Append(line, position, line.Length - position).ToString();
        }));
    }

    /// <summary>The text of <c>@see</c>: a link with or without brackets, or any text.</summary>
    public static string SeeText(string text, Func<string, string, string?> anchor)
        => WithLinks(SeePattern.IsMatch(text) && !text.StartsWith("[", StringComparison.Ordinal) ? $"[{text}]" : text, anchor);
}
