using System.Collections.Generic;
using System.Linq;
using W5Logic.Syntax;

namespace W5Logic;

/// <summary>A source file of a compilation: its path (as given by the caller) and its text.</summary>
public sealed class SourceFile(string path, string text)
{
    public string Path { get; } = path;

    public string Text { get; } = text;

    public LineMap Lines { get; } = new(text);
}

/// <summary>A place in a source file.</summary>
public sealed record Location(SourceFile File, TextSpan Span)
{
    /// <summary>1-based line and column of the start.</summary>
    public (int Line, int Column) Position => File.Lines.Position(Span.Start);

    /// <summary>
    /// For a place in the body of a template function: the call that inlined it (the innermost
    /// call first); <c>null</c> for code that is not inlined.
    /// </summary>
    internal TemplateTrace? Trace { get; init; }

    /// <summary>The place with the call trace of <paramref name="trace"/>.</summary>
    internal Location WithTrace(TemplateTrace? trace) => trace is null && Trace is null ? this : this with { Trace = trace };
}

/// <summary>
/// The call of a template function that inlined a piece of code: the template and the place of
/// the call (with the trace of the call itself if it is inlined too).
/// </summary>
internal sealed record TemplateTrace(string Template, Location Call)
{
    /// <summary><c>(in template `a` called at path(line,column), in template `b` called at ...)</c></summary>
    public override string ToString()
    {
        var parts = new List<string>();
        for (var trace = this; trace is not null; trace = trace.Call.Trace)
        {
            var (line, column) = trace.Call.Position;
            parts.Add($"in template `#{trace.Template}` called at {trace.Call.File.Path}({line},{column})");
        }
        return "(" + string.Join(", ", parts) + ")";
    }
}

/// <summary>
/// A diagnostic of a compilation: a syntax error of the parser (<c>W5L0xxx</c>) or a semantic
/// error or warning (<c>W5L1xxx</c>, see <see cref="DiagnosticCodes"/>).
/// </summary>
/// <param name="Path">the source file or <c>null</c> if the diagnostic belongs to no file</param>
/// <param name="Line">1-based; 0 if the diagnostic has no position</param>
/// <param name="Column">1-based; 0 if the diagnostic has no position</param>
public sealed record LogicDiagnostic(
    string Code,
    DiagnosticSeverity Severity,
    string? Path,
    TextSpan Span,
    int Line,
    int Column,
    string Message)
{
    public bool IsError => Severity == DiagnosticSeverity.Error;

    /// <summary><c>path(line,column): error CODE: message</c>, the format of MSBuild.</summary>
    public override string ToString()
    {
        var level = Severity == DiagnosticSeverity.Error ? "error" : "warning";
        return Path is null ? $"{level} {Code}: {Message}"
            : Line == 0 ? $"{Path}: {level} {Code}: {Message}"
            : $"{Path}({Line},{Column}): {level} {Code}: {Message}";
    }

    public static LogicDiagnostic Create(string code, DiagnosticSeverity severity, Location? location, string message)
    {
        if (location is null)
            return new(code, severity, null, default, 0, 0, message);
        var (line, column) = location.Position;
        if (location.Trace is { } trace)
            message += " " + trace;
        return new(code, severity, location.File.Path, location.Span, line, column, message);
    }

    /// <summary>
    /// Sorts by file (with <c>/</c> separators, so the order is the same on every OS), line,
    /// column and message.
    /// </summary>
    public static IEnumerable<LogicDiagnostic> Sort(IEnumerable<LogicDiagnostic> diagnostics)
        => diagnostics
            .OrderBy(x => x.Path?.Replace('\\', '/') ?? "", System.StringComparer.Ordinal)
            .ThenBy(x => x.Line)
            .ThenBy(x => x.Column)
            .ThenBy(x => x.Message, System.StringComparer.Ordinal);
}

/// <summary>
/// The codes of the semantic diagnostics. The parser uses <c>W5L0001</c> to <c>W5L0999</c>.
/// </summary>
public static class DiagnosticCodes
{
    /// <summary>The syntax is valid, but the compiler can't translate it yet.</summary>
    public const string NotSupported = "W5L1001";

    /// <summary>A construct has a form the compiler does not accept (e.g. two targets of a voting).</summary>
    public const string InvalidForm = "W5L1002";

    /// <summary>An element is declared twice.</summary>
    public const string Redefinition = "W5L1101";

    /// <summary>A base element is missing or the inheritance has a loop.</summary>
    public const string Inheritance = "W5L1102";

    /// <summary>A func, step or event target with a name that is not allowed or a required func is missing.</summary>
    public const string Member = "W5L1103";

    /// <summary>The scene order: missing phase, cycles, links between phases.</summary>
    public const string SceneFlow = "W5L1104";

    /// <summary>A referenced element (character, voting, name, ...) is not defined.</summary>
    public const string UnknownReference = "W5L1105";

    /// <summary>An <c>#if</c> condition that is no fact of a real mode (see <c>Binding.ModeFacts</c>).</summary>
    public const string ModeCondition = "W5L1106";

    /// <summary>A real mode with a name the generated C# can't use as its namespace.</summary>
    public const string ModeName = "W5L1107";

    /// <summary>
    /// A wrong use of factions: a character of a mode without a faction, a faction feature in a
    /// mode group without factions, or a win shorthand with its own check.
    /// </summary>
    public const string Faction = "W5L1108";

    /// <summary>
    /// A wrong mode setting: a default that doesn't fit its type or restriction, a setting
    /// declared twice, a new default of an unknown setting, an invalid pattern, or
    /// <c>setting(name)</c> with a name the real mode doesn't have.
    /// </summary>
    public const string Setting = "W5L1109";

    /// <summary>A type error.</summary>
    public const string Type = "W5L1201";

    /// <summary>An error with a variable (unknown, reserved, redefined).</summary>
    public const string Variable = "W5L1202";

    /// <summary>A wrong use of a function, a spawn or a notify.</summary>
    public const string Call = "W5L1301";

    /// <summary>A statement without effect or an unused variable.</summary>
    public const string Unused = "W5L1901";

    /// <summary>A doc comment at a place it doesn't document, or a link to an unknown element.</summary>
    public const string DocComment = "W5L1902";

    /// <summary>An internal error of the compiler.</summary>
    public const string Internal = "W5L1999";
}

/// <summary>
/// Collects the diagnostics of one compilation. A diagnostic that is already in the bag (same
/// code, place and message) is added once: the type passes visit some nodes twice.
/// </summary>
internal sealed class DiagnosticBag
{
    private readonly List<LogicDiagnostic> list = [];

    private readonly HashSet<LogicDiagnostic> seen = [];

    public bool HasErrors { get; private set; }

    public IReadOnlyList<LogicDiagnostic> Items => list;

    public bool Contains(LogicDiagnostic diagnostic) => seen.Contains(diagnostic);

    public void Add(LogicDiagnostic diagnostic)
    {
        if (!seen.Add(diagnostic))
            return;
        if (diagnostic.IsError)
            HasErrors = true;
        list.Add(diagnostic);
    }

    public void Error(string code, Location? location, string message)
        => Add(LogicDiagnostic.Create(code, DiagnosticSeverity.Error, location, message));

    public void Error(string code, Binding.ISourceNode source, string message)
        => Error(code, source.Location, message);

    /// <summary>
    /// A warning; in an inlined template it is reported once at the template, without the call
    /// trace (an error keeps the trace: it can depend on the call).
    /// </summary>
    public void Warning(string code, Location? location, string message)
        => Add(LogicDiagnostic.Create(code, DiagnosticSeverity.Warning, location?.WithTrace(null), message));

    public void Warning(string code, Binding.ISourceNode source, string message)
        => Warning(code, source.Location, message);
}
