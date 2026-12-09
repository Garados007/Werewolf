namespace W5Logic;

/// <summary>
/// Writes indented text into a string. Lines end with `\n` on every OS. With line directives the
/// statements of the code blocks are mapped to their place in the w5logic sources.
/// </summary>
internal sealed class Output(bool lineDirectives = false)
{
    private readonly System.Text.StringBuilder writer = new();
    private int indent;
    private bool freshLine = true;
    // the depth of the mapped code blocks and whether a #line directive is active
    private int mappingDepth;
    private bool mapped;

    /// <summary>Write <c>#line</c> directives that point to the w5logic sources.</summary>
    public bool LineDirectives { get; } = lineDirectives;

    /// <summary>Starts a code block whose statements can be mapped to the sources.</summary>
    public void BeginMapping()
    {
        mappingDepth++;
    }

    /// <summary>
    /// Ends a code block. After the outermost block the following code is mapped to the generated
    /// file again (<c>#line default</c>).
    /// </summary>
    public void EndMapping()
    {
        mappingDepth = Math.Max(0, mappingDepth - 1);
        if (mappingDepth > 0 || !mapped)
            return;
        if (!freshLine)
            WriteLine();
        writer.Append("#line default\n");
        mapped = false;
    }

    /// <summary>
    /// Maps the next line to the place of <paramref name="node"/> in its source with a
    /// <c>#line (line,column)-(line,column) offset "path"</c> directive. Only at the start of a
    /// line; the path is the one the caller gave the compiler (absolute for the debugger and the
    /// coverage tools).
    /// </summary>
    public void MapLine(Ast.ISourceNode node)
    {
        if (!LineDirectives || !freshLine || node.Location is not { } location)
            return;
        var path = location.File.Path;
        if (path.Length == 0 || path.IndexOfAny(['"', '\n', '\r']) >= 0)
            return;
        var (startLine, startColumn) = location.Position;
        var (endLine, endColumn) = location.File.Lines.Position(location.Span.End);
        var offset = indent * 4 + 1;
        writer.Append(FormattableString.Invariant(
            $"#line ({startLine},{startColumn})-({endLine},{endColumn}) {offset} \"{path}\"\n"));
        mapped = true;
    }

    public void Push()
    {
        indent++;
    }

    public void Pop()
    {
        indent = Math.Max(0, indent - 1);
    }

    public void Write(string piece)
    {
        if (piece.Length == 0)
            return;
        if (freshLine)
        {
            for (int i = 0; i < indent; i++)
            {
                writer.Append("    ");
            }
            freshLine = false;
        }
        writer.Append(piece);
    }

    public void WriteLine()
    {
        writer.Append('\n');
        freshLine = true;
    }

    public void WriteLine(string piece)
    {
        Write(piece);
        WriteLine();
    }

    public void WriteBlockBegin()
    {
        if (!freshLine)
            WriteLine();
        WriteLine("{");
        Push();
    }
    public void WriteBlockEnd()
    {
        if (!freshLine)
            WriteLine();
        Pop();
        WriteLine("}");
    }

    public void WriteCommaSeparatedList(string left, IEnumerable<string> list, string right)
    {
        Write(left);
        if (WriteCommaSeparatedList(list, true))
            Write(" ");
        Write(right);
    }

    public bool WriteCommaSeparatedList(IEnumerable<string> list, bool spaceFirst = false)
    {
        bool first = true;
        foreach (var item in list)
        {
            if (first)
            {
                first = false;
                if (spaceFirst)
                    Write(" ");
            }
            else Write(", ");
            Write(item);
        }
        return !first;
    }

    public override string ToString() => writer.ToString();
}
