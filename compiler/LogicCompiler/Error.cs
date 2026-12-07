namespace LogicCompiler;

/// <summary>
/// Collects the diagnostics of a compiler run. They are written to stderr by <see cref="Flush"/>,
/// sorted by file, line, column and message, so the output doesn't depend on the order in which
/// the (parallel) steps report them.
/// </summary>
internal static class Error
{
    private enum Level
    {
        info = 0,
        warn = 1,
        error = 2,
        fatal = 3,
    }

    private sealed record Entry(string? File, int Line, int Column, Level Level, string Message)
    {
        /// <summary>
        /// The file path with `/` separators, so the order is the same on every OS.
        /// </summary>
        public string SortKey => File?.Replace(Path.DirectorySeparatorChar, '/') ?? "";

        public override string ToString()
            => File is null ? $"{Level}: {Message}"
                : Line == 0 ? $"{File}: {Level}: {Message}"
                : $"{File}({Line},{Column}): {Level}: {Message}";
    }

    private static readonly Lock mutex = new();
    private static readonly List<Entry> entries = [];

    public static bool HasError { get; private set; }

    public static void WriteWarning(Ast.ISourceNode source, string msg)
    => Write(Level.warn, source.SourceFile, source.SourceToken, msg);

    public static void WriteWarning(FileInfo? source, Antlr4.Runtime.IToken? start, string msg)
    => Write(Level.warn, source, start, msg);

    public static void WriteError(Ast.ISourceNode source, string msg)
    => Write(Level.error, source.SourceFile, source.SourceToken, msg);

    public static void WriteError(FileInfo? source, Antlr4.Runtime.IToken? start, string msg)
    => Write(Level.error, source, start, msg);

    /// <summary>
    /// Report an error at a 1-based line and column.
    /// </summary>
    public static void WriteError(FileInfo? source, int line, int column, string msg)
    => Add(new Entry(source?.FullName, line, column, Level.error, msg));

    public static AbortException WriteFatal(FileInfo? source, Antlr4.Runtime.IToken? start, string msg)
    {
        Write(Level.fatal, source, start, msg);
        return new AbortException();
    }

    public static AbortException WriteFatal(Ast.ISourceNode source, string msg)
    {
        Write(Level.fatal, source.SourceFile, source.SourceToken, msg);
        return new AbortException();
    }

    private static void Write(Level level, FileInfo? source, Antlr4.Runtime.IToken? start, string msg)
    => Add(new Entry(
        source?.FullName,
        start?.Line ?? 0,
        start is null ? 0 : start.Column + 1,
        level,
        msg));

    private static void Add(Entry entry)
    {
        lock (mutex)
        {
            if (entry.Level >= Level.error)
                HasError = true;
            entries.Add(entry);
        }
    }

    /// <summary>
    /// Write all collected diagnostics to stderr in a stable order and clear the buffer.
    /// </summary>
    public static void Flush()
    {
        lock (mutex)
        {
            foreach (var entry in entries
                .OrderBy(x => x.SortKey, StringComparer.Ordinal)
                .ThenBy(x => x.Line)
                .ThenBy(x => x.Column)
                .ThenBy(x => x.Message, StringComparer.Ordinal))
                Console.Error.WriteLine(entry);
            entries.Clear();
        }
    }
}
