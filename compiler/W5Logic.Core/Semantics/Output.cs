namespace W5Logic;

/// <summary>Writes indented text into a string. Lines end with `\n` on every OS.</summary>
internal sealed class Output
{
    private readonly System.Text.StringBuilder writer = new();
    private int indent;
    private bool freshLine = true;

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
