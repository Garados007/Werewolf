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
    // the source spans of the statements being written (null: not mapped), innermost on top
    private readonly Stack<SourceSpan?> spans = new();
    // whether the last written line has a #line span directive
    private bool mapped;

    private sealed record SourceSpan(string Range, string Path);

    /// <summary>Write <c>#line</c> directives that point to the w5logic sources.</summary>
    public bool LineDirectives { get; } = lineDirectives;

    /// <summary>
    /// The invariant whose body is written (for its <c>assert</c>s) and the folder its source
    /// paths are relative to (<see cref="Binding.BoundProgram.SourceRoot"/>); <c>null</c> outside
    /// of an invariant.
    /// </summary>
    public (string Name, string SourceRoot)? Invariant { get; set; }

    /// <summary>
    /// Starts a statement: every line written until <see cref="EndStatement"/> (except the lines
    /// of inner statements) is mapped to the place of <paramref name="node"/> in its source. A
    /// node without a place keeps the mapping of the outer statement.
    /// </summary>
    public void BeginStatement(Binding.ISourceNode node)
    {
        if (LineDirectives)
            spans.Push(Span(node) ?? (spans.Count > 0 ? spans.Peek() : null));
    }

    /// <summary>Ends the statement of the last <see cref="BeginStatement"/>.</summary>
    public void EndStatement()
    {
        if (LineDirectives && spans.Count > 0)
            _ = spans.Pop();
    }

    private static SourceSpan? Span(Binding.ISourceNode node)
    {
        if (node.Location is not { } location)
            return null;
        var path = location.File.Path;
        if (path.Length == 0 || path.IndexOfAny(['"', '\n', '\r']) >= 0)
            return null;
        var (startLine, startColumn) = location.Position;
        var (endLine, endColumn) = location.File.Lines.Position(location.Span.End);
        return new(FormattableString.Invariant($"({startLine},{startColumn})-({endLine},{endColumn})"), path);
    }

    /// <summary>
    /// Before a line of code: a <c>#line (line,column)-(line,column) offset "path"</c> directive
    /// for a line of a mapped statement, <c>#line default</c> for the first line after them. A
    /// span directive maps only the line after it to the span (the lines below would map to the
    /// following source lines), so every line of a statement gets its own directive. The path is
    /// the one the caller gave the compiler (absolute for the debugger and the coverage tools);
    /// the offset is the column of the code after the indentation.
    /// </summary>
    private void WriteLineMapping()
    {
        var span = spans.Count > 0 ? spans.Peek() : null;
        if (span is not null)
        {
            writer.Append(FormattableString.Invariant($"#line {span.Range} {indent * 4 + 1} \"{span.Path}\"\n"));
            mapped = true;
        }
        else if (mapped)
        {
            writer.Append("#line default\n");
            mapped = false;
        }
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
            if (LineDirectives)
                WriteLineMapping();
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
