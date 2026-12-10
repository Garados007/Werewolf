using System;
using System.Collections.Generic;

namespace W5Logic.Syntax;

/// <summary>
/// A set of token kinds (up to 256), as a value; the generated parsers use it for FIRST and
/// recovery sets.
/// </summary>
public readonly struct TokenSet(ulong a, ulong b, ulong c, ulong d)
{
    private readonly ulong a = a, b = b, c = c, d = d;

    public static TokenSet Of(params int[] kinds)
    {
        ulong a = 0, b = 0, c = 0, d = 0;
        foreach (var kind in kinds)
        {
            var bit = 1UL << (kind & 63);
            switch (kind >> 6)
            {
                case 0: a |= bit; break;
                case 1: b |= bit; break;
                case 2: c |= bit; break;
                case 3: d |= bit; break;
                default: throw new ArgumentOutOfRangeException(nameof(kinds), "token kinds must be below 256");
            }
        }
        return new TokenSet(a, b, c, d);
    }

    public bool Contains(int kind) => (kind >> 6) switch
    {
        0 => (a & (1UL << (kind & 63))) != 0,
        1 => (b & (1UL << (kind & 63))) != 0,
        2 => (c & (1UL << (kind & 63))) != 0,
        3 => (d & (1UL << (kind & 63))) != 0,
        _ => false,
    };

    public static TokenSet operator |(TokenSet x, TokenSet y) => new(x.a | y.a, x.b | y.b, x.c | y.c, x.d | y.d);
}

/// <summary>
/// The base of the generated parsers: the token stream, the tree builder and the error
/// recovery. Expected but missing input is handled in three steps: if the next token is the
/// expected one, the current one is deleted (one unexpected token); if the current token can
/// follow, the expected token is inserted (missing, width 0); otherwise the tokens up to the
/// recovery set are skipped into an error node. (Before a part that starts with several possible
/// tokens, the current token is only deleted if it can't start or follow the part.) After an error, the next one is only reported
/// once the parser consumed a real token, so one mistake gives one message. Unknown text from
/// the lexer is reported and kept as trivia. The parser never throws and always builds a
/// complete, lossless tree.
/// </summary>
public abstract class ParserBase
{
    private readonly string text;
    private readonly List<(int Kind, int Start, int Length, List<GreenTrivia> Leading)> tokens = [];
    private readonly List<Diagnostic> diagnostics = [];
    private readonly string prefix;
    private int position;
    private bool consumedSinceError = true;
    private readonly TokenSet closers;
    private readonly HashSet<string> contextualWords;
    private readonly Dictionary<int, int> brackets = [];

    /// <summary>The index of the current token (for progress checks).</summary>
    protected int Position => position;

    /// <summary>The current token can end a skip: it is in the set, the end of the file, or a
    /// contextual keyword.</summary>
    private bool Stops(TokenSet stop)
        => Current == FixedKinds.EndOfFile || stop.Contains(Current) || contextualWords.Contains(CurrentText);

    /// <summary>Deleting the current token as "unexpected" is allowed unless an enclosing rule
    /// waits for it as its closing token.</summary>
    private bool CanDelete(TokenSet recovery)
        => Current != FixedKinds.EndOfFile && !(recovery.Contains(Current) && closers.Contains(Current));

    /// <param name="text">the source text</param>
    /// <param name="lexed">all tokens of the lexer, trivia and bad tokens included</param>
    /// <param name="isTrivia">whether a kind is trivia</param>
    /// <param name="diagnosticPrefix">prefix of the diagnostic codes, e.g. <c>W5L</c></param>
    /// <param name="closers">tokens that start nothing (e.g. <c>}</c>, <c>)</c>, <c>;</c>); the
    /// recovery never deletes one of them that an enclosing rule waits for</param>
    /// <param name="contextual">the contextual keywords: skipping after an error stops at them,
    /// because they start members or statements</param>
    /// <param name="brackets">opening tokens and their closing tokens (e.g. <c>(</c> and
    /// <c>)</c>): text nested too deep is skipped up to its matching closing token</param>
    protected ParserBase(string text, IEnumerable<(int Kind, int Start, int Length)> lexed, Func<int, bool> isTrivia, string diagnosticPrefix,
        TokenSet closers = default, IEnumerable<string>? contextual = null, IEnumerable<(int Open, int Close)>? brackets = null)
    {
        this.text = text;
        prefix = diagnosticPrefix;
        this.closers = closers;
        foreach (var (open, close) in brackets ?? [])
            this.brackets[open] = close;
        contextualWords = new HashSet<string>(contextual ?? [], StringComparer.Ordinal);
        var leading = new List<GreenTrivia>();
        foreach (var (kind, start, length) in lexed)
        {
            if (kind == FixedKinds.BadToken)
            {
                diagnostics.Add(new Diagnostic(prefix + "0001", DiagnosticSeverity.Error, new TextSpan(start, length),
                    $"unexpected text '{Shorten(text.Substring(start, length))}'"));
                leading.Add(new GreenTrivia(kind, text.Substring(start, length)));
            }
            else if (isTrivia(kind))
                leading.Add(new GreenTrivia(kind, text.Substring(start, length)));
            else
            {
                tokens.Add((kind, start, length, leading));
                leading = [];
            }
        }
        if (tokens.Count == 0 || tokens[^1].Kind != FixedKinds.EndOfFile)
            tokens.Add((FixedKinds.EndOfFile, text.Length, 0, leading));
    }

    protected GreenBuilder Builder { get; } = new();

    /// <summary>Rules nested deeper than this are an error (protects the stack).</summary>
    public const int MaxDepth = 300;

    private int depth;
    private bool deepReported;

    /// <summary>
    /// Enters a rule. Too deep: reports it once, skips to the recovery set and returns false.
    /// </summary>
    protected bool Enter(TokenSet recovery)
    {
        var tooDeep = depth >= MaxDepth;
        if (!tooDeep)
        {
            try
            {
                System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            }
            catch (InsufficientExecutionStackException)
            {
                tooDeep = true;
            }
        }
        if (!tooDeep)
        {
            depth++;
            return true;
        }
        // one error per deeply nested part: the unwinding rules may nest again
        if (!deepReported)
            Report("0005", "the text is nested too deep");
        deepReported = true;
        SkipNested(recovery);
        return false;
    }

    /// <summary>
    /// Skips the text that is nested too deep, so the whole nested part becomes one error: up to
    /// a closing token an enclosing rule waits for (e.g. the <c>;</c> of the statement), with
    /// brackets skipped up to their matching closing token. Consumes at least one token, so a
    /// loop around the rule ends.
    /// </summary>
    private void SkipNested(TokenSet recovery)
    {
        if (Current == FixedKinds.EndOfFile)
            return;
        var open = new Stack<int>();
        Builder.StartNode(FixedKinds.Error, -1);
        do
        {
            if (brackets.TryGetValue(Current, out var close))
                open.Push(close);
            else if (open.Count > 0 && Current == open.Peek())
                _ = open.Pop();
            else if (open.Count > 0 && closers.Contains(Current) && recovery.Contains(Current) && !open.Contains(Current))
                break;
            Skip();
        }
        while (Current != FixedKinds.EndOfFile && (open.Count > 0 || !(closers.Contains(Current) && recovery.Contains(Current))));
        Builder.FinishNode();
    }

    /// <summary>
    /// Before an operator loop wraps the left operand in one more node: the loop has already
    /// wrapped it <paramref name="wrapped"/> times. A long chain like <c>1 + 1 + ...</c> grows the
    /// tree without nesting rules, so the rule depth and the wraps together are limited to
    /// <see cref="MaxDepth"/>. Too deep: reports it once per loop and returns false; the loop then keeps
    /// the operator and its right operand in an error node, so the tree stays lossless and
    /// its depth bounded.
    /// </summary>
    protected bool CanWrap(int wrapped)
    {
        if (depth + wrapped < MaxDepth)
            return true;
        // the loop calls this with one more wrap each time: it crosses the limit only once
        if (depth + wrapped == MaxDepth && !deepReported)
            Report("0005", "the text is nested too deep");
        return false;
    }

    protected void Exit()
    {
        if (--depth < MaxDepth / 2)
            deepReported = false;
    }

    private bool HasBadText(int index)
    {
        foreach (var trivia in tokens[index].Leading)
            if (trivia.Kind == FixedKinds.BadToken)
                return true;
        return false;
    }

    /// <summary>The kind of the current token.</summary>
    protected int Current => tokens[position].Kind;

    protected int Peek(int offset) => tokens[Math.Min(position + offset, tokens.Count - 1)].Kind;

    protected string CurrentText => Text(position);

    private string Text(int index) => text.Substring(tokens[index].Start, tokens[index].Length);

    /// <summary>The current token is the contextual keyword (a token of <paramref name="kind"/>
    /// with this text).</summary>
    protected bool AtContextual(int kind, string word) => Current == kind && CurrentText == word;

    /// <summary>How a token kind is named in messages, e.g. <c>';'</c> or <c>Name</c>.</summary>
    protected abstract string Describe(int kind);

    private static string Shorten(string value)
    {
        var line = value.Split('\n')[0].TrimEnd('\r');
        return line.Length > 20 ? line.Substring(0, 20) + "…" : line;
    }

    private string DescribeCurrent()
        => Current == FixedKinds.EndOfFile ? "the end of the file" : $"'{Shorten(CurrentText)}'";

    private void Report(string code, string message)
    {
        // the lexer reported unknown text right before this token: that is the mistake
        if (!consumedSinceError || HasBadText(position))
            return;
        var token = tokens[position];
        diagnostics.Add(new Diagnostic(prefix + code, DiagnosticSeverity.Error, new TextSpan(token.Start, token.Length), message));
        consumedSinceError = false;
    }

    /// <summary>Reports "expected X, found Y" at the current token.</summary>
    protected void Expected(string what) => Report("0002", $"expected {what}, found {DescribeCurrent()}");

    /// <summary>Reports an error at the current token.</summary>
    protected void ReportError(string code, string message) => Report(code, message);

    /// <summary>Consumes the current token into the current node.</summary>
    protected void Bump(int field)
    {
        var (kind, start, length, leading) = tokens[position];
        Builder.Add(field, new GreenToken(kind, text.Substring(start, length), leading));
        if (position < tokens.Count - 1)
            position++;
        consumedSinceError = true;
    }

    /// <summary>Adds a missing token (inserted by the recovery, no text).</summary>
    protected void Missing(int kind, int field)
        => Builder.Add(field, new GreenToken(kind, "", [], isMissing: true));

    private void Skip()
    {
        var (kind, start, length, leading) = tokens[position];
        Builder.Add(-1, new GreenToken(kind, text.Substring(start, length), leading));
        position++;
    }

    /// <summary>Skips the current token into an error node.</summary>
    protected void SkipOne()
    {
        if (Current == FixedKinds.EndOfFile)
            return;
        Builder.StartNode(FixedKinds.Error, -1);
        Skip();
        Builder.FinishNode();
    }

    /// <summary>
    /// Reports the current token as unexpected and skips it. An opening bracket is skipped with
    /// its content up to the matching closing bracket (e.g. the body of a member that is not
    /// allowed here), so the closing bracket doesn't end the enclosing rule. The skip stops
    /// before a closing bracket that matches none of the skipped opening brackets.
    /// </summary>
    protected void SkipUnexpected()
    {
        Report("0003", $"unexpected {DescribeCurrent()}");
        if (!brackets.ContainsKey(Current))
        {
            SkipOne();
            return;
        }
        var open = new Stack<int>();
        Builder.StartNode(FixedKinds.Error, -1);
        do
        {
            if (brackets.TryGetValue(Current, out var close))
                open.Push(close);
            else if (open.Contains(Current))
            {
                // closes the matching bracket and the unclosed ones inside it: `{ g(1 }`
                while (open.Pop() != Current)
                {
                }
            }
            else if (closers.Contains(Current) && brackets.ContainsValue(Current))
                break;
            Skip();
        }
        while (open.Count > 0 && Current != FixedKinds.EndOfFile);
        Builder.FinishNode();
        // a closed group ends the mistake: the next unexpected token is a new one
        if (open.Count == 0)
            consumedSinceError = true;
    }

    /// <summary>Skips tokens into an error node until one of <paramref name="stop"/> or the end.</summary>
    protected void SkipUntil(TokenSet stop)
    {
        if (Stops(stop))
            return;
        Builder.StartNode(FixedKinds.Error, -1);
        do
            Skip();
        while (!Stops(stop));
        Builder.FinishNode();
    }

    /// <summary>
    /// Consumes a token of <paramref name="kind"/>, or recovers (delete one token, insert the
    /// missing token, or skip to the recovery set).
    /// </summary>
    /// <returns>whether a real token was consumed</returns>
    protected bool Expect(int kind, int field, TokenSet recovery)
    {
        if (Current == kind)
        {
            Bump(field);
            return true;
        }
        if (Peek(1) == kind && CanDelete(recovery))
        {
            Report("0003", $"unexpected {DescribeCurrent()}");
            SkipOne();
            Bump(field);
            return true;
        }
        Expected(Describe(kind));
        SkipUntil(recovery | TokenSet.Of(kind));
        if (Current == kind)
        {
            Bump(field);
            return true;
        }
        Missing(kind, field);
        return false;
    }

    /// <summary>A lookahead: the current token must be one of <paramref name="kinds"/>; nothing is
    /// consumed. Otherwise reports it and skips like <see cref="Expect"/>.</summary>
    protected bool ExpectAhead(TokenSet kinds, string what, TokenSet recovery)
    {
        if (kinds.Contains(Current))
            return true;
        Expected(what);
        SkipUntil(recovery | kinds);
        return kinds.Contains(Current);
    }

    /// <summary>Like <see cref="Expect"/>, for one of several token kinds.</summary>
    protected bool ExpectOneOf(TokenSet kinds, string what, int field, TokenSet recovery)
    {
        if (RecoverTo(kinds, recovery, what))
        {
            Bump(field);
            return true;
        }
        return false;
    }

    /// <summary>A contextual keyword: like <see cref="Expect"/>, for a token of the base kind with
    /// this text.</summary>
    protected bool ExpectContextual(int kind, string word, int field, TokenSet recovery)
    {
        if (AtContextual(kind, word))
        {
            Bump(field);
            return true;
        }
        if (Peek(1) == kind && Text(Math.Min(position + 1, tokens.Count - 1)) == word && CanDelete(recovery))
        {
            Report("0003", $"unexpected {DescribeCurrent()}");
            SkipOne();
            Bump(field);
            return true;
        }
        Expected($"'{word}'");
        SkipUntil(recovery);
        if (AtContextual(kind, word))
        {
            Bump(field);
            return true;
        }
        Missing(kind, field);
        return false;
    }

    /// <summary>
    /// Before a part that must start with one of <paramref name="first"/>: recovers if the
    /// current token can't start it.
    /// </summary>
    /// <returns>whether the parser is now at a start token of the part</returns>
    protected bool RecoverTo(TokenSet first, TokenSet recovery, string what)
    {
        if (first.Contains(Current))
            return true;
        if (first.Contains(Peek(1)) && Current != FixedKinds.EndOfFile && !recovery.Contains(Current))
        {
            Report("0003", $"unexpected {DescribeCurrent()}");
            SkipOne();
            return true;
        }
        Expected(what);
        SkipUntil(recovery | first);
        return first.Contains(Current);
    }

    /// <summary>
    /// Ends the parse: what is left before the end of the file is an error; the end of the file
    /// keeps the trailing trivia.
    /// </summary>
    protected SyntaxTree Finish(int rootKind)
    {
        if (Current != FixedKinds.EndOfFile)
        {
            Report("0003", $"unexpected {DescribeCurrent()}");
            SkipUntil(default);
        }
        Bump(-1);
        var green = Builder.Finish(rootKind);
        diagnostics.Sort((x, y) => x.Span.Start.CompareTo(y.Span.Start));
        return new SyntaxTree(text, new SyntaxNode(green, null, 0, -1), diagnostics);
    }
}
