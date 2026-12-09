using System;
using System.Collections.Generic;
using System.Linq;

namespace W5Logic.GrammarGen;

/// <summary>
/// A range of characters in the grammar file (UTF-16 offsets).
/// </summary>
internal readonly record struct TextSpan(int Start, int Length)
{
    public int End => Start + Length;

    public static TextSpan FromBounds(int start, int end) => new(start, end - start);

    public TextSpan Cover(TextSpan other)
        => FromBounds(Math.Min(Start, other.Start), Math.Max(End, other.End));

    public override string ToString() => $"[{Start}..{End})";
}

/// <summary>
/// 1-based line and column (in UTF-16 code units) for offsets of a text.
/// </summary>
internal sealed class LineMap
{
    private readonly int[] lineStarts;

    public LineMap(string text)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                i++;
            // the line breaks Roslyn knows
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

internal enum Severity
{
    Warning,
    Error,
}

/// <summary>
/// A problem found in a grammar file. <see cref="Id"/> is <c>GG####</c>.
/// </summary>
internal sealed record GrammarDiagnostic(string Id, Severity Severity, TextSpan Span, string Message)
{
    public string Format(LineMap lines)
    {
        var (line, column) = lines.Position(Span.Start);
        var level = Severity == Severity.Error ? "error" : "warning";
        return $"({line},{column}): {level} {Id}: {Message}";
    }
}

/// <summary>
/// Collects the diagnostics of one generator run.
/// </summary>
internal sealed class DiagnosticBag
{
    private readonly List<GrammarDiagnostic> items = [];

    public IReadOnlyList<GrammarDiagnostic> Items => items;

    public bool HasErrors => items.Any(x => x.Severity == Severity.Error);

    public void Error(string id, TextSpan span, string message)
        => items.Add(new(id, Severity.Error, span, message));

    public void Warning(string id, TextSpan span, string message)
        => items.Add(new(id, Severity.Warning, span, message));

    /// <summary>
    /// The diagnostics in file order (then by id and message), so the output is stable.
    /// </summary>
    public IEnumerable<GrammarDiagnostic> Sorted()
        => items
            .OrderBy(x => x.Span.Start)
            .ThenBy(x => x.Id, StringComparer.Ordinal)
            .ThenBy(x => x.Message, StringComparer.Ordinal);
}
