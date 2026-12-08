using System.Collections.Generic;
using System.Linq;

namespace W5Logic.GrammarGen;

// ---------------------------------------------------------------- declarations

/// <summary>
/// A parsed grammar file: the declarations in file order.
/// </summary>
internal sealed record GrammarFile(IReadOnlyList<Declaration> Declarations);

internal abstract record Declaration(TextSpan Span);

/// <summary>
/// A name with the place it was written.
/// </summary>
internal sealed record Name(string Text, TextSpan Span)
{
    public override string ToString() => Text;
}

/// <summary>
/// <c>fragment Name = regex;</c> – a reusable part of token patterns, not a token itself.
/// </summary>
internal sealed record FragmentDeclaration(TextSpan Span, Name Name, Regex Pattern) : Declaration(Span);

internal enum TokenRole
{
    /// <summary>A normal token, used by syntax rules.</summary>
    Token,
    /// <summary>Whitespace and comments: attached to the next token, never seen by the parser.</summary>
    Trivia,
    /// <summary>A doc comment: trivia that is kept for the syntax node it documents.</summary>
    Doc,
}

/// <summary>
/// <c>token|trivia|doc Name = regex;</c>
/// </summary>
internal sealed record TokenDeclaration(TextSpan Span, TokenRole Role, Name Name, Regex Pattern) : Declaration(Span);

/// <summary>
/// <c>keyword a b c;</c> (reserved, part of the lexer) or <c>contextual a b c;</c> (lexed as an
/// identifier, the parser checks the text).
/// </summary>
internal sealed record KeywordDeclaration(TextSpan Span, bool Contextual, IReadOnlyList<Name> Words) : Declaration(Span);

internal enum Associativity
{
    Left,
    Right,
    NonAssoc,
}

/// <summary>
/// <c>Name = alt | alt;</c>; <c>Name^ = …</c> creates no node of its own.
/// </summary>
internal sealed record RuleDeclaration(TextSpan Span, Name Name, bool NoNode, IReadOnlyList<Alternative> Alternatives) : Declaration(Span);

/// <param name="Span">the alternative without its annotations</param>
/// <param name="Body">the sequence of items</param>
/// <param name="Node">the <c>@Name</c> of the node this alternative creates, if any</param>
/// <param name="Associativity">for operator alternatives of a Pratt rule</param>
/// <param name="Prefer">this alternative wins over the later alternatives of the rule on the
/// tokens both can start with (<c>@prefer</c>): an explicit, documented resolution of a known
/// LL(1) conflict</param>
internal sealed record Alternative(TextSpan Span, Syntax Body, Name? Node, Associativity Associativity, bool Prefer = false);

// ---------------------------------------------------------------- token patterns

internal abstract record Regex(TextSpan Span);

/// <summary>A string literal, e.g. <c>'/*'</c>.</summary>
internal sealed record RegexLiteral(TextSpan Span, string Text) : Regex(Span);

/// <summary>A set of characters: <c>[a-z_]</c>, <c>~[\n]</c>, <c>.</c> (every character).</summary>
internal sealed record RegexClass(TextSpan Span, CharSet Set) : Regex(Span);

/// <summary>A reference to a fragment.</summary>
internal sealed record RegexReference(TextSpan Span, Name Name) : Regex(Span);

internal sealed record RegexSequence(TextSpan Span, IReadOnlyList<Regex> Items) : Regex(Span);

internal sealed record RegexChoice(TextSpan Span, IReadOnlyList<Regex> Options) : Regex(Span);

/// <summary>
/// <c>x*</c>, <c>x+</c>, <c>x?</c>; <c>x*?</c> and <c>x+?</c> are non-greedy: the token then
/// ends at its shortest match (used for block comments).
/// </summary>
internal sealed record RegexRepeat(TextSpan Span, Regex Item, int Min, bool Unbounded, bool Greedy) : Regex(Span);

// ---------------------------------------------------------------- syntax rules

internal abstract record Syntax(TextSpan Span);

/// <summary>A quoted literal: a keyword, a contextual keyword or punctuation.</summary>
internal sealed record SyntaxLiteral(TextSpan Span, string Text) : Syntax(Span);

/// <summary>A token or rule name.</summary>
internal sealed record SyntaxReference(TextSpan Span, Name Name) : Syntax(Span);

/// <summary><c>label:item</c> – the item becomes a property of the node.</summary>
internal sealed record SyntaxLabel(TextSpan Span, Name Label, Syntax Item) : Syntax(Span);

internal sealed record SyntaxSequence(TextSpan Span, IReadOnlyList<Syntax> Items) : Syntax(Span);

internal sealed record SyntaxChoice(TextSpan Span, IReadOnlyList<Syntax> Options) : Syntax(Span);

/// <summary><c>&amp;item</c>: matches when the current token is one the item starts with, and
/// consumes nothing. Only tokens, only at the end of a sequence (e.g. <c>(';' | &amp;'}')</c>).</summary>
internal sealed record SyntaxLookahead(TextSpan Span, Syntax Item) : Syntax(Span);

internal enum RepeatKind
{
    /// <summary><c>?</c></summary>
    Optional,
    /// <summary><c>*</c></summary>
    ZeroOrMore,
    /// <summary><c>+</c></summary>
    OneOrMore,
}

/// <param name="Separator">for <c>item ** sep</c> and <c>item ++ sep</c>: the items are separated
/// by <c>sep</c>, and a separator after the last item is allowed (trailing comma)</param>
internal sealed record SyntaxRepeat(TextSpan Span, Syntax Item, RepeatKind Kind, Syntax? Separator = null) : Syntax(Span);

internal static class SyntaxExtensions
{
    /// <summary>
    /// The items of a sequence, or the node itself as a one-item sequence.
    /// </summary>
    public static IReadOnlyList<Syntax> AsSequence(this Syntax syntax)
        => syntax is SyntaxSequence seq ? seq.Items : [syntax];

    /// <summary>
    /// All nodes below and including <paramref name="syntax"/>, depth first.
    /// </summary>
    public static IEnumerable<Syntax> Descendants(this Syntax syntax)
    {
        yield return syntax;
        IEnumerable<Syntax> children = syntax switch
        {
            SyntaxLabel label => [label.Item],
            SyntaxSequence seq => seq.Items,
            SyntaxChoice choice => choice.Options,
            SyntaxRepeat repeat => repeat.Separator is { } separator ? [repeat.Item, separator] : [repeat.Item],
            SyntaxLookahead lookahead => [lookahead.Item],
            _ => [],
        };
        foreach (var child in children.SelectMany(Descendants))
            yield return child;
    }
}
