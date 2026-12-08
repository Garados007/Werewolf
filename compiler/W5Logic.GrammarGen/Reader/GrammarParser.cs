using System;
using System.Collections.Generic;
using System.Linq;

namespace W5Logic.GrammarGen.Reader;

/// <summary>
/// Parses a grammar file:
/// <code>
/// file        = declaration*
/// declaration = ('fragment' | 'token' | 'trivia' | 'doc') Name '=' regex ';'
///             | ('keyword' | 'contextual') word+ ';'
///             | Name '^'? '=' alternative ('|' alternative)* ';'
/// alternative = item+ ('@' (Node | flag) flag*)?        flag = 'right' | 'nonassoc' | 'prefer'
/// item        = '&' atom | (label ':')? atom ('*' | '+' | '?' | '**' atom | '++' atom)*
/// atom        = 'literal' | Name | '(' item+ ('|' item+)* ')'
/// regex       = sequence ('|' sequence)*;  sequence = postfix+
/// postfix     = ratom ('*' | '+' | '?' | '*?' | '+?')*
/// ratom       = 'literal' | [class] | '~' [class] | '~' 'c' | '.' | Fragment | '(' regex ')'
/// </code>
/// A mistake is reported once; the parser then skips to the end of the declaration (<c>;</c>)
/// and goes on, so all declarations are checked.
/// </summary>
internal sealed class GrammarParser
{
    private readonly List<GToken> tokens;
    private readonly DiagnosticBag diagnostics;
    private int index;

    private sealed class SyntaxError : Exception;

    /// <summary>Groups nested deeper than this are an error (protects the compiler's stack).</summary>
    public const int MaxDepth = 100;

    private int depth;

    private void Enter()
    {
        if (++depth > MaxDepth)
        {
            diagnostics.Error("GG0006", Current.Span, $"groups are nested deeper than {MaxDepth} levels");
            throw new SyntaxError();
        }
    }

    public GrammarParser(string text, DiagnosticBag diagnostics)
    {
        this.diagnostics = diagnostics;
        tokens = new GrammarLexer(text, diagnostics).Tokenize();
    }

    public static GrammarFile Parse(string text, DiagnosticBag diagnostics)
        => new GrammarParser(text, diagnostics).ParseFile();

    private GToken Current => tokens[index];

    private GToken PeekToken(int offset) => tokens[Math.Min(index + offset, tokens.Count - 1)];

    private bool At(GKind kind) => Current.Kind == kind;

    private bool AtWord(string word) => Current.Kind == GKind.Identifier && Current.Text == word;

    private GToken Advance()
    {
        var token = Current;
        if (index < tokens.Count - 1)
            index++;
        return token;
    }

    private static string Describe(GToken token) => token.Kind switch
    {
        GKind.EndOfFile => "end of file",
        GKind.Identifier => $"'{token.Text}'",
        GKind.String => $"string '{token.Text}'",
        GKind.CharClass => "character class",
        _ => $"'{token.Text}'",
    };

    /// <summary>Offset where the current declaration starts.</summary>
    private int declarationStart;

    private SyntaxError Fail(string expected)
    {
        // a lexer error in this declaration already explains the problem
        if (!diagnostics.Items.Any(x => x.Span.Start >= declarationStart && x.Span.Start <= Current.Span.Start))
            diagnostics.Error("GG0004", Current.Span, $"expected {expected}, found {Describe(Current)}");
        return new SyntaxError();
    }

    private GToken Expect(GKind kind, string what)
        => At(kind) ? Advance() : throw Fail(what);

    private static readonly string[] tokenWords = ["fragment", "token", "trivia", "doc"];

    public GrammarFile ParseFile()
    {
        var declarations = new List<Declaration>();
        while (!At(GKind.EndOfFile))
        {
            int start = index;
            declarationStart = Current.Span.Start;
            depth = 0;
            try
            {
                declarations.Add(ParseDeclaration());
            }
            catch (SyntaxError)
            {
                // skip the rest of this declaration
                while (!At(GKind.EndOfFile) && !At(GKind.Semicolon) && (index == start || !AtDeclarationStart()))
                    _ = Advance();
                if (At(GKind.Semicolon))
                    _ = Advance();
                if (index == start)
                    _ = Advance();
            }
        }
        return new GrammarFile(declarations);
    }

    private Name ParseName(string what)
    {
        var token = Expect(GKind.Identifier, what);
        return new Name(token.Text, token.Span);
    }

    private Declaration ParseDeclaration()
    {
        var start = Current.Span;
        if (At(GKind.Identifier) && tokenWords.Contains(Current.Text) && PeekToken(1).Kind == GKind.Identifier)
        {
            var word = Advance().Text;
            var name = ParseName("a name");
            _ = Expect(GKind.Equals, "'='");
            var pattern = ParseRegex();
            var end = Expect(GKind.Semicolon, "';' or a pattern");
            var span = start.Cover(end.Span);
            if (word == "fragment")
                return new FragmentDeclaration(span, name, pattern);
            var role = word switch { "token" => TokenRole.Token, "trivia" => TokenRole.Trivia, _ => TokenRole.Doc };
            return new TokenDeclaration(span, role, name, pattern);
        }
        if ((AtWord("keyword") || AtWord("contextual")) && PeekToken(1).Kind == GKind.Identifier)
        {
            var contextual = Advance().Text == "contextual";
            var words = new List<Name>();
            while (At(GKind.Identifier))
                words.Add(ParseName("a word"));
            var end = Expect(GKind.Semicolon, "';' or a word");
            return new KeywordDeclaration(start.Cover(end.Span), contextual, words);
        }
        if (At(GKind.Identifier))
        {
            var name = ParseName("a rule name");
            var noNode = false;
            if (At(GKind.Caret))
            {
                _ = Advance();
                noNode = true;
            }
            _ = Expect(GKind.Equals, "'='");
            var alternatives = new List<Alternative> { ParseAlternative() };
            while (At(GKind.Pipe))
            {
                _ = Advance();
                alternatives.Add(ParseAlternative());
            }
            var end = Expect(GKind.Semicolon, "';', '|' or an item");
            return new RuleDeclaration(start.Cover(end.Span), name, noNode, alternatives);
        }
        throw Fail("a declaration (fragment, token, trivia, doc, keyword, contextual or a rule)");
    }

    // ------------------------------------------------------------ syntax rules

    /// <summary>
    /// The start of the next rule (<c>Name =</c> or <c>Name^ =</c>); seen inside a rule, the
    /// <c>;</c> of the current rule is missing.
    /// </summary>
    private bool AtRuleStart()
        => At(GKind.Identifier)
            && (PeekToken(1).Kind == GKind.Equals
                || (PeekToken(1).Kind == GKind.Caret && PeekToken(2).Kind == GKind.Equals));

    /// <summary>
    /// The start of a declaration: a rule (<c>Name =</c>) or a declaration word followed by a
    /// name. Seen inside a declaration, its <c>;</c> is missing.
    /// </summary>
    private bool AtDeclarationStart()
        => AtRuleStart()
            || (At(GKind.Identifier) && PeekToken(1).Kind == GKind.Identifier
                && (tokenWords.Contains(Current.Text) || Current.Text is "keyword" or "contextual"));

    private bool AtItemStart()
        => (At(GKind.Identifier) && !AtDeclarationStart()) || At(GKind.String) || At(GKind.OpenParen) || At(GKind.Ampersand);

    private Alternative ParseAlternative()
    {
        var body = ParseSequence();
        Name? node = null;
        var associativity = Associativity.Left;
        var prefer = false;
        if (At(GKind.At))
        {
            _ = Advance();
            if (!AtFlag())
                node = ParseName("a node name or a flag (right, nonassoc, prefer) after '@'");
            while (AtFlag())
            {
                switch (Advance().Text)
                {
                    case "prefer":
                        prefer = true;
                        break;
                    case var word:
                        associativity = word == "right" ? Associativity.Right : Associativity.NonAssoc;
                        break;
                }
            }
        }
        return new Alternative(body.Span, body, node, associativity, prefer);
    }

    private bool AtFlag() => AtWord("right") || AtWord("nonassoc") || AtWord("prefer");

    private Syntax ParseSequence()
    {
        if (!AtItemStart())
            throw Fail("an item (a 'literal', a name or '(')");
        var items = new List<Syntax>();
        while (AtItemStart())
            items.Add(ParseItem());
        return items.Count == 1 ? items[0] : new SyntaxSequence(items[0].Span.Cover(items[^1].Span), items);
    }

    private Syntax ParseItem()
    {
        if (At(GKind.Ampersand))
        {
            var amp = Advance();
            var target = ParseAtom("a 'literal', a token or '(' after '&'");
            return new SyntaxLookahead(amp.Span.Cover(target.Span), target);
        }
        Name? label = null;
        if (At(GKind.Identifier) && PeekToken(1).Kind == GKind.Colon)
        {
            label = ParseName("a label");
            _ = Advance();
        }
        var item = ParseAtom("a 'literal', a name or '('");
        while (true)
        {
            if (At(GKind.StarStar) || At(GKind.PlusPlus))
            {
                var separated = Advance().Kind == GKind.StarStar ? RepeatKind.ZeroOrMore : RepeatKind.OneOrMore;
                var separator = ParseAtom("a separator after '**' or '++'");
                item = new SyntaxRepeat(item.Span.Cover(separator.Span), item, separated, separator);
                continue;
            }
            RepeatKind? kind = Current.Kind switch
            {
                GKind.Question => RepeatKind.Optional,
                GKind.Star => RepeatKind.ZeroOrMore,
                GKind.Plus => RepeatKind.OneOrMore,
                _ => null,
            };
            if (kind is null)
                break;
            var op = Advance();
            item = new SyntaxRepeat(item.Span.Cover(op.Span), item, kind.Value);
        }
        return label is null ? item : new SyntaxLabel(label.Span.Cover(item.Span), label, item);
    }

    /// <summary>A literal, a name, or a group.</summary>
    private Syntax ParseAtom(string expected)
    {
        if (At(GKind.String))
        {
            var token = Advance();
            return new SyntaxLiteral(token.Span, token.Text);
        }
        if (At(GKind.Identifier) && !AtDeclarationStart())
        {
            var name = ParseName("a name");
            return new SyntaxReference(name.Span, name);
        }
        if (!At(GKind.OpenParen))
            throw Fail(expected);
        Enter();
        var open = Advance();
        var options = new List<Syntax> { ParseSequence() };
        while (At(GKind.Pipe))
        {
            _ = Advance();
            options.Add(ParseSequence());
        }
        var close = Expect(GKind.CloseParen, "')' or '|'");
        depth--;
        var span = open.Span.Cover(close.Span);
        return options.Count == 1 ? options[0] with { Span = span } : new SyntaxChoice(span, options);
    }

    // ------------------------------------------------------------ token patterns

    private bool AtRegexStart()
        => At(GKind.String) || At(GKind.CharClass) || At(GKind.Tilde) || At(GKind.Dot)
            || (At(GKind.Identifier) && !AtDeclarationStart()) || At(GKind.OpenParen);

    private Regex ParseRegex()
    {
        var options = new List<Regex> { ParseRegexSequence() };
        while (At(GKind.Pipe))
        {
            _ = Advance();
            options.Add(ParseRegexSequence());
        }
        return options.Count == 1 ? options[0] : new RegexChoice(options[0].Span.Cover(options[^1].Span), options);
    }

    private Regex ParseRegexSequence()
    {
        if (!AtRegexStart())
            throw Fail("a pattern ('literal', [class], ~[class], '.', a fragment or '(')");
        var items = new List<Regex>();
        while (AtRegexStart())
            items.Add(ParseRegexPostfix());
        return items.Count == 1 ? items[0] : new RegexSequence(items[0].Span.Cover(items[^1].Span), items);
    }

    private Regex ParseRegexPostfix()
    {
        var item = ParseRegexAtom();
        while (true)
        {
            (int min, bool unbounded, bool greedy)? repeat = Current.Kind switch
            {
                GKind.Star => (0, true, true),
                GKind.Plus => (1, true, true),
                GKind.Question => (0, false, true),
                GKind.StarQuestion => (0, true, false),
                GKind.PlusQuestion => (1, true, false),
                _ => null,
            };
            if (repeat is not { } r)
                return item;
            var op = Advance();
            item = new RegexRepeat(item.Span.Cover(op.Span), item, r.min, r.unbounded, r.greedy);
        }
    }

    private Regex ParseRegexAtom()
    {
        var token = Current;
        switch (token.Kind)
        {
            case GKind.String:
                _ = Advance();
                return new RegexLiteral(token.Span, token.Text);
            case GKind.CharClass:
                _ = Advance();
                return new RegexClass(token.Span, token.Set!);
            case GKind.Dot:
                _ = Advance();
                return new RegexClass(token.Span, CharSet.All);
            case GKind.Tilde:
                {
                    _ = Advance();
                    var operand = Current;
                    if (operand.Kind == GKind.CharClass)
                    {
                        _ = Advance();
                        return new RegexClass(token.Span.Cover(operand.Span), operand.Set!.Complement());
                    }
                    if (operand.Kind == GKind.String && operand.Text.Length == 1)
                    {
                        _ = Advance();
                        return new RegexClass(token.Span.Cover(operand.Span), CharSet.Single(operand.Text[0]).Complement());
                    }
                    throw Fail("a [class] or a one-character 'literal' after '~'");
                }
            case GKind.Identifier:
                {
                    var name = ParseName("a fragment name");
                    return new RegexReference(name.Span, name);
                }
            case GKind.OpenParen:
                {
                    Enter();
                    _ = Advance();
                    var inner = ParseRegex();
                    var close = Expect(GKind.CloseParen, "')' or '|'");
                    depth--;
                    return inner with { Span = token.Span.Cover(close.Span) };
                }
            default:
                throw Fail("a pattern ('literal', [class], ~[class], '.', a fragment or '(')");
        }
    }
}
