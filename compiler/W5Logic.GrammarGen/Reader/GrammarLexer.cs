using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace W5Logic.GrammarGen.Reader;

internal enum GKind
{
    EndOfFile,
    Identifier,
    /// <summary>'text' – the value has the escapes resolved.</summary>
    String,
    /// <summary>[...] – the value has the escapes resolved, as (from, to) ranges.</summary>
    CharClass,
    Equals,
    Semicolon,
    Colon,
    Pipe,
    Star,
    Plus,
    Question,
    StarQuestion,
    PlusQuestion,
    /// <summary><c>**</c>: separated list (syntax rules only)</summary>
    StarStar,
    /// <summary><c>++</c>: non-empty separated list (syntax rules only)</summary>
    PlusPlus,
    OpenParen,
    CloseParen,
    Tilde,
    Dot,
    Caret,
    At,
    /// <summary><c>&amp;</c>: lookahead item (syntax rules only)</summary>
    Ampersand,
}

internal sealed record GToken(GKind Kind, TextSpan Span, string Text)
{
    /// <summary>For <see cref="GKind.CharClass"/>: the characters of the class.</summary>
    public CharSet? Set { get; init; }
}

/// <summary>
/// Splits a grammar file into tokens. Whitespace and <c>//</c> comments are skipped. Errors are
/// reported and lexing goes on.
/// </summary>
internal sealed class GrammarLexer(string text, DiagnosticBag diagnostics)
{
    private int pos;

    public List<GToken> Tokenize()
    {
        var tokens = new List<GToken>();
        while (true)
        {
            var token = Next();
            if (token is not null)
                tokens.Add(token);
            if (token?.Kind == GKind.EndOfFile)
                return tokens;
        }
    }

    private char Peek(int offset = 0) => pos + offset < text.Length ? text[pos + offset] : '\0';

    private GToken? Next()
    {
        while (pos < text.Length)
        {
            if (char.IsWhiteSpace(text[pos]))
                pos++;
            else if (text[pos] == '/' && Peek(1) == '/')
            {
                while (pos < text.Length && text[pos] is not ('\n' or '\r'))
                    pos++;
            }
            else break;
        }
        int start = pos;
        if (pos >= text.Length)
            return new(GKind.EndOfFile, new(pos, 0), "");
        char c = text[pos];
        if (char.IsLetter(c) || c == '_')
        {
            while (pos < text.Length && (char.IsLetterOrDigit(text[pos]) || text[pos] == '_'))
                pos++;
            return Make(GKind.Identifier, start);
        }
        switch (c)
        {
            case '\'':
                return ReadString(start);
            case '[':
                return ReadClass(start);
            case '*':
                pos++;
                if (Peek() == '*')
                {
                    pos++;
                    return Make(GKind.StarStar, start);
                }
                if (Peek() == '?')
                {
                    pos++;
                    return Make(GKind.StarQuestion, start);
                }
                return Make(GKind.Star, start);
            case '+':
                pos++;
                if (Peek() == '+')
                {
                    pos++;
                    return Make(GKind.PlusPlus, start);
                }
                if (Peek() == '?')
                {
                    pos++;
                    return Make(GKind.PlusQuestion, start);
                }
                return Make(GKind.Plus, start);
        }
        GKind? kind = c switch
        {
            '=' => GKind.Equals,
            ';' => GKind.Semicolon,
            ':' => GKind.Colon,
            '|' => GKind.Pipe,
            '?' => GKind.Question,
            '(' => GKind.OpenParen,
            ')' => GKind.CloseParen,
            '~' => GKind.Tilde,
            '.' => GKind.Dot,
            '^' => GKind.Caret,
            '&' => GKind.Ampersand,
            '@' => GKind.At,
            _ => null,
        };
        pos++;
        if (kind is { } k)
            return Make(k, start);
        diagnostics.Error("GG0001", new(start, 1), $"unexpected character '{CharSet.Escape(c)}'");
        return null;
    }

    private GToken Make(GKind kind, int start)
        => new(kind, TextSpan.FromBounds(start, pos), text.Substring(start, pos - start));

    /// <summary>
    /// Reads one character of a string or class, resolving escapes; <c>null</c> at the end of the
    /// line or file (the caller reports the missing quote).
    /// </summary>
    private char? ReadChar(char quote)
    {
        if (pos >= text.Length || text[pos] is '\n' or '\r')
            return null;
        char c = text[pos++];
        if (c != '\\')
            return c;
        int escapeStart = pos - 1;
        if (pos >= text.Length)
            return null;
        char e = text[pos++];
        switch (e)
        {
            case 'n': return '\n';
            case 'r': return '\r';
            case 't': return '\t';
            case 'f': return '\f';
            case '0': return '\0';
            case '\\' or '\'' or '"' or ']' or '[' or '-' or '^':
                return e;
            case 'u':
                if (pos + 4 <= text.Length && text.Substring(pos, 4).All(Uri.IsHexDigit)
                    && int.TryParse(text.Substring(pos, 4), System.Globalization.NumberStyles.AllowHexSpecifier, null, out var code))
                {
                    pos += 4;
                    return (char)code;
                }
                break;
        }
        diagnostics.Error("GG0003", TextSpan.FromBounds(escapeStart, pos), $"invalid escape sequence '\\{e}' in {(quote == '\'' ? "string" : "character class")}");
        return e;
    }

    private GToken ReadString(int start)
    {
        pos++;
        var sb = new StringBuilder();
        while (true)
        {
            if (Peek() == '\'')
            {
                pos++;
                break;
            }
            if (ReadChar('\'') is not { } c)
            {
                diagnostics.Error("GG0002", TextSpan.FromBounds(start, pos), "unterminated string, expected '");
                break;
            }
            _ = sb.Append(c);
        }
        if (sb.Length == 0)
            diagnostics.Error("GG0005", TextSpan.FromBounds(start, pos), "empty string");
        return Make(GKind.String, start) with { Text = sb.ToString() };
    }

    private GToken ReadClass(int start)
    {
        pos++;
        var ranges = new List<(char, char)>();
        while (true)
        {
            if (Peek() == ']')
            {
                pos++;
                break;
            }
            int itemStart = pos;
            if (ReadChar(']') is not { } from)
            {
                diagnostics.Error("GG0002", TextSpan.FromBounds(start, pos), "unterminated character class, expected ]");
                break;
            }
            var to = from;
            if (Peek() == '-' && Peek(1) != ']' && Peek(1) != '\0')
            {
                pos++;
                if (ReadChar(']') is not { } end)
                {
                    diagnostics.Error("GG0002", TextSpan.FromBounds(start, pos), "unterminated character class, expected ]");
                    break;
                }
                to = end;
                if (to < from)
                {
                    diagnostics.Error("GG0005", TextSpan.FromBounds(itemStart, pos), $"invalid range {CharSet.Escape(from)}-{CharSet.Escape(to)} (start after end)");
                    to = from;
                }
            }
            ranges.Add((from, to));
        }
        var set = CharSet.FromRanges(ranges);
        if (set.IsEmpty)
            diagnostics.Error("GG0005", TextSpan.FromBounds(start, pos), "empty character class");
        return Make(GKind.CharClass, start) with { Set = set };
    }
}
