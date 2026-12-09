using System;
using System.Collections.Generic;

namespace W5Logic.Syntax;

/// <summary>
/// A range of characters in a source text (UTF-16 offsets).
/// </summary>
public readonly record struct TextSpan(int Start, int Length)
{
    public int End => Start + Length;

    public static TextSpan FromBounds(int start, int end) => new(start, end - start);

    public override string ToString() => $"[{Start}..{End})";
}

/// <summary>
/// 1-based line and column (in UTF-16 code units) of offsets in a text. The line breaks are the
/// ones Roslyn knows: <c>\r\n</c>, <c>\r</c>, <c>\n</c>, U+0085, U+2028, U+2029.
/// </summary>
public sealed class LineMap
{
    private readonly int[] lineStarts;

    public LineMap(string text)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                i++;
            if (text[i] is '\n' or '\r' or '\u0085' or '\u2028' or '\u2029')
                starts.Add(i + 1);
        }
        lineStarts = [.. starts];
    }

    public (int Line, int Column) Position(int offset)
    {
        var index = Array.BinarySearch(lineStarts, offset);
        if (index < 0)
            index = ~index - 1;
        return (index + 1, offset - lineStarts[index] + 1);
    }
}

public enum DiagnosticSeverity
{
    Warning,
    Error,
}

/// <summary>
/// A problem in a source text, e.g. a syntax error.
/// </summary>
/// <param name="Code">a stable code, e.g. <c>W5L0001</c></param>
public sealed record Diagnostic(string Code, DiagnosticSeverity Severity, TextSpan Span, string Message)
{
    /// <summary><c>(line,column): error CODE: message</c> (1-based)</summary>
    public string Format(LineMap lines)
    {
        var (line, column) = lines.Position(Span.Start);
        return $"({line},{column}): {(Severity == DiagnosticSeverity.Error ? "error" : "warning")} {Code}: {Message}";
    }
}
