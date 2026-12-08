using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace W5Logic.GrammarGen.Resolve;

/// <summary>
/// A token of the language: a declared token, trivia or doc comment, a reserved keyword, or
/// punctuation written as a literal in the syntax rules.
/// </summary>
/// <param name="Name">the name in the grammar (keywords: <c>LetKeyword</c>, punctuation:
/// <c>EqualsEqualsToken</c>)</param>
/// <param name="Literal">the fixed text of a keyword or punctuation token, otherwise
/// <c>null</c></param>
/// <param name="Priority">lower wins when two tokens match the same longest text: keywords
/// first, then the tokens in file order</param>
internal sealed record TokenDef(string Name, TokenRole Role, Regex Pattern, TextSpan Span, bool IsKeyword, string? Literal, int Priority);

internal sealed record RuleDef(string Name, RuleDeclaration Declaration)
{
    public bool NoNode => Declaration.NoNode;
}

/// <summary>What a name or literal in a syntax rule stands for.</summary>
internal abstract record Symbol;

internal sealed record TokenSymbol(TokenDef Token) : Symbol;

internal sealed record RuleSymbol(RuleDef Rule) : Symbol;

/// <summary>A contextual keyword: an identifier-like token with this text.</summary>
internal sealed record ContextualSymbol(string Word) : Symbol;

/// <summary>The type of a labeled field of a node.</summary>
internal sealed record FieldType(string Label, bool IsList, bool IsToken, string? Rule);

/// <summary>A node kind and its fields in declaration order.</summary>
internal sealed record NodeDef(string Name, RuleDef Rule, IReadOnlyList<FieldType> Fields);

internal sealed class ReferenceComparer<T> : IEqualityComparer<T>
    where T : class
{
    public static ReferenceComparer<T> Instance { get; } = new();

    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);

    public int GetHashCode(T obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
}

/// <summary>
/// The grammar with every name bound. Built by <see cref="Resolver"/>.
/// </summary>
internal sealed class ResolvedGrammar
{
    /// <summary>All tokens, by priority (keywords, then declared tokens in file order, then
    /// punctuation in order of first use).</summary>
    public List<TokenDef> Tokens { get; } = [];

    public Dictionary<string, FragmentDeclaration> Fragments { get; } = new(StringComparer.Ordinal);

    /// <summary>The rules in file order; the first one is the start rule.</summary>
    public List<RuleDef> Rules { get; } = [];

    public SortedSet<string> Contextual { get; } = new(StringComparer.Ordinal);

    /// <summary>Where each contextual keyword is declared.</summary>
    public Dictionary<string, TextSpan> ContextualSpans { get; } = new(StringComparer.Ordinal);

    /// <summary>The symbol of every <see cref="SyntaxReference"/> and
    /// <see cref="SyntaxLiteral"/> in the rules.</summary>
    public Dictionary<Syntax, Symbol> Symbols { get; } = new(ReferenceComparer<Syntax>.Instance);

    /// <summary>The node kinds with their fields, in file order.</summary>
    public List<NodeDef> Nodes { get; } = [];

    public RuleDef Start => Rules[0];

    public RuleDef? Rule(string name) => Rules.FirstOrDefault(x => x.Name == name);
}

/// <summary>
/// Binds the names of a <see cref="GrammarFile"/> and checks the declarations.
/// </summary>
internal sealed class Resolver(GrammarFile file, DiagnosticBag diagnostics)
{
    private readonly ResolvedGrammar grammar = new();
    private readonly Dictionary<string, TextSpan> declared = new(StringComparer.Ordinal);
    private readonly HashSet<string> used = new(StringComparer.Ordinal);

    public static ResolvedGrammar Resolve(GrammarFile file, DiagnosticBag diagnostics)
        => new Resolver(file, diagnostics).Run();

    /// <summary>Names the generated code uses itself.</summary>
    private static readonly HashSet<string> reservedNames = new(StringComparer.Ordinal) { "None", "EndOfFile", "BadToken" };

    private static readonly HashSet<string> csharpKeywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const",
        "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern",
        "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface",
        "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override",
        "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof",
        "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    };

    /// <returns>false if the name is already declared or can't be used (reported)</returns>
    private bool Declare(Name name, string what)
    {
        if (reservedNames.Contains(name.Text) || csharpKeywords.Contains(name.Text))
        {
            diagnostics.Error("GG0113", name.Span, $"'{name.Text}' can't be the name of a {what}: the generated code uses it ({(reservedNames.Contains(name.Text) ? "a fixed token kind" : "a C# keyword")})");
            return false;
        }
        if (declared.ContainsKey(name.Text))
        {
            diagnostics.Error("GG0101", name.Span, $"{what} '{name.Text}' is declared twice");
            return false;
        }
        declared[name.Text] = name.Span;
        return true;
    }

    private ResolvedGrammar Run()
    {
        var keywords = new List<TokenDef>();
        var tokens = new List<TokenDef>();
        var keywordWords = new HashSet<string>(StringComparer.Ordinal);
        foreach (var declaration in file.Declarations)
        {
            switch (declaration)
            {
                case FragmentDeclaration fragment:
                    if (Declare(fragment.Name, "fragment"))
                        grammar.Fragments[fragment.Name.Text] = fragment;
                    break;
                case TokenDeclaration token:
                    if (Declare(token.Name, "token"))
                        tokens.Add(new TokenDef(token.Name.Text, token.Role, token.Pattern, token.Name.Span, false, LiteralOf(token.Pattern), 0));
                    break;
                case KeywordDeclaration keyword:
                    foreach (var word in keyword.Words)
                    {
                        if (!keywordWords.Add(word.Text))
                        {
                            diagnostics.Error("GG0101", word.Span, $"keyword '{word.Text}' is declared twice");
                            continue;
                        }
                        if (keyword.Contextual)
                        {
                            _ = grammar.Contextual.Add(word.Text);
                            grammar.ContextualSpans[word.Text] = word.Span;
                        }
                        else
                        {
                            var name = new Name(KeywordName(word.Text), word.Span);
                            if (Declare(name, "keyword"))
                                keywords.Add(new TokenDef(name.Text, TokenRole.Token, new RegexLiteral(word.Span, word.Text), word.Span, true, word.Text, 0));
                        }
                    }
                    break;
                case RuleDeclaration rule:
                    if (Declare(rule.Name, "rule"))
                        grammar.Rules.Add(new RuleDef(rule.Name.Text, rule));
                    break;
            }
        }
        grammar.Tokens.AddRange(keywords);
        grammar.Tokens.AddRange(tokens);
        if (grammar.Rules.Count == 0)
            diagnostics.Error("GG0109", new(0, 0), "the grammar has no syntax rules");

        CheckFragments();
        foreach (var token in grammar.Tokens)
            CheckPattern(token.Pattern);
        foreach (var rule in grammar.Rules)
            foreach (var alternative in rule.Declaration.Alternatives)
                BindSyntax(alternative.Body);
        var withPriority = grammar.Tokens.Select((x, i) => x with { Priority = i }).ToList();
        grammar.Tokens.Clear();
        grammar.Tokens.AddRange(withPriority);
        RebindTokens();

        if (grammar.Rules.Count > 0)
            _ = used.Add(grammar.Start.Name);
        foreach (var rule in grammar.Rules.Where(x => !used.Contains(x.Name)))
            diagnostics.Warning("GG0102", rule.Declaration.Name.Span, $"rule '{rule.Name}' is never used");
        foreach (var token in grammar.Tokens.Where(x => x.Role == TokenRole.Token && !used.Contains(x.Name)))
            diagnostics.Warning("GG0103", token.Span, token.IsKeyword
                ? $"keyword '{token.Literal}' is never used in a rule"
                : $"token '{token.Name}' is never used in a rule");
        foreach (var fragment in grammar.Fragments.Values.Where(x => !used.Contains(x.Name.Text)))
            diagnostics.Warning("GG0103", fragment.Name.Span, $"fragment '{fragment.Name.Text}' is never used");

        BuildNodes();
        return grammar;
    }

    private static string? LiteralOf(Regex pattern) => pattern is RegexLiteral literal ? literal.Text : null;

    // ------------------------------------------------------------ names

    public static string KeywordName(string word)
        => Pascal(word) + "Keyword";

    private static string Pascal(string word)
    {
        var sb = new StringBuilder();
        var upper = true;
        foreach (var c in word)
        {
            if (c is '_' or '-')
            {
                upper = true;
                continue;
            }
            _ = sb.Append(upper ? char.ToUpperInvariant(c) : c);
            upper = false;
        }
        return sb.ToString();
    }

    private static readonly Dictionary<char, string> punctuationNames = new()
    {
        ['('] = "OpenParen", [')'] = "CloseParen", ['{'] = "OpenBrace", ['}'] = "CloseBrace",
        ['['] = "OpenBracket", [']'] = "CloseBracket", [','] = "Comma", [';'] = "Semicolon",
        [':'] = "Colon", ['.'] = "Dot", ['='] = "Equals", ['!'] = "Exclamation", ['<'] = "LessThan",
        ['>'] = "GreaterThan", ['+'] = "Plus", ['-'] = "Minus", ['*'] = "Asterisk", ['/'] = "Slash",
        ['%'] = "Percent", ['|'] = "Bar", ['&'] = "Ampersand", ['#'] = "Hash", ['@'] = "At",
        ['$'] = "Dollar", ['?'] = "Question", ['^'] = "Caret", ['~'] = "Tilde", ['\\'] = "Backslash",
        ['"'] = "DoubleQuote", ['\''] = "Quote",
    };

    /// <summary>
    /// The token name of a punctuation literal: <c>==</c> → <c>EqualsEqualsToken</c>; a literal
    /// that starts with a letter after punctuation (<c>#if</c>) → <c>HashIfToken</c>.
    /// </summary>
    public static string? PunctuationName(string literal)
    {
        var sb = new StringBuilder();
        int i = 0;
        while (i < literal.Length && punctuationNames.TryGetValue(literal[i], out var name))
        {
            _ = sb.Append(name);
            i++;
        }
        if (i == 0)
            return null;
        if (i < literal.Length)
        {
            var rest = literal[i..];
            if (!rest.All(c => char.IsLetterOrDigit(c) || c == '_'))
                return null;
            _ = sb.Append(Pascal(rest));
        }
        return sb.Append("Token").ToString();
    }

    private static bool IsWord(string text)
        => text.Length > 0 && (char.IsLetter(text[0]) || text[0] == '_') && text.All(c => char.IsLetterOrDigit(c) || c == '_');

    // ------------------------------------------------------------ token patterns

    private void CheckFragments()
    {
        // cycles between fragments make the pattern infinite
        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var name in grammar.Fragments.Keys.ToList())
            Visit(name, []);

        void Visit(string name, List<string> path)
        {
            if (state.TryGetValue(name, out var s))
            {
                if (s == 1)
                {
                    var cycle = path.SkipWhile(x => x != name).Append(name);
                    diagnostics.Error("GG0108", grammar.Fragments[name].Name.Span, $"fragments refer to each other in a cycle: {string.Join(" -> ", cycle)}");
                }
                return;
            }
            state[name] = 1;
            path.Add(name);
            foreach (var reference in Refs(grammar.Fragments[name].Pattern))
                if (grammar.Fragments.ContainsKey(reference.Name.Text))
                    Visit(reference.Name.Text, path);
            path.RemoveAt(path.Count - 1);
            state[name] = 2;
        }
    }

    private static IEnumerable<RegexReference> Refs(Regex regex) => regex switch
    {
        RegexReference r => [r],
        RegexSequence s => s.Items.SelectMany(Refs),
        RegexChoice c => c.Options.SelectMany(Refs),
        RegexRepeat r => Refs(r.Item),
        _ => [],
    };

    private void CheckPattern(Regex pattern)
    {
        foreach (var reference in Refs(pattern))
        {
            if (grammar.Fragments.TryGetValue(reference.Name.Text, out var fragment))
            {
                // a used fragment uses the fragments it refers to
                if (used.Add(reference.Name.Text))
                    CheckPattern(fragment.Pattern);
            }
            else if (declared.ContainsKey(reference.Name.Text))
                diagnostics.Error("GG0110", reference.Span, $"'{reference.Name.Text}' is not a fragment; token patterns can only use fragments");
            else diagnostics.Error("GG0100", reference.Span, $"fragment '{reference.Name.Text}' is not declared");
        }
    }

    // ------------------------------------------------------------ syntax rules

    private readonly Dictionary<string, TokenDef> punctuation = new(StringComparer.Ordinal);

    private void BindSyntax(Syntax syntax)
    {
        foreach (var node in syntax.Descendants())
        {
            switch (node)
            {
                case SyntaxReference reference:
                    BindReference(reference);
                    break;
                case SyntaxLiteral literal:
                    BindLiteral(literal);
                    break;
            }
        }
    }

    private void BindReference(SyntaxReference reference)
    {
        var name = reference.Name.Text;
        if (grammar.Rule(name) is { } rule)
        {
            grammar.Symbols[reference] = new RuleSymbol(rule);
            _ = used.Add(name);
        }
        else if (grammar.Tokens.FirstOrDefault(x => x.Name == name) is { } token)
        {
            if (token.Role != TokenRole.Token)
                diagnostics.Error("GG0111", reference.Span, $"'{name}' is {(token.Role == TokenRole.Trivia ? "trivia" : "a doc comment")}; the parser never sees it");
            grammar.Symbols[reference] = new TokenSymbol(token);
            _ = used.Add(name);
        }
        else if (grammar.Fragments.ContainsKey(name))
            diagnostics.Error("GG0110", reference.Span, $"'{name}' is a fragment; syntax rules can only use tokens and rules");
        else diagnostics.Error("GG0100", reference.Span, $"'{name}' is not declared");
    }

    private void BindLiteral(SyntaxLiteral literal)
    {
        var text = literal.Text;
        if (grammar.Tokens.FirstOrDefault(x => x.Literal == text && x.Role == TokenRole.Token) is { } token)
        {
            grammar.Symbols[literal] = new TokenSymbol(token);
            _ = used.Add(token.Name);
            return;
        }
        if (grammar.Contextual.Contains(text))
        {
            grammar.Symbols[literal] = new ContextualSymbol(text);
            return;
        }
        if (IsWord(text))
        {
            diagnostics.Error("GG0107", literal.Span, $"'{text}' is not declared; add it to a keyword or contextual declaration");
            return;
        }
        if (!punctuation.TryGetValue(text, out var made))
        {
            if (PunctuationName(text) is not { } name)
            {
                diagnostics.Error("GG0107", literal.Span, $"'{text}' has no generated name; declare a token for it (token Name = '{text}';)");
                return;
            }
            if (declared.ContainsKey(name))
            {
                diagnostics.Error("GG0101", literal.Span, $"the name {name} of '{text}' is already declared");
                return;
            }
            made = new TokenDef(name, TokenRole.Token, new RegexLiteral(literal.Span, text), literal.Span, false, text, 0);
            punctuation[text] = made;
            grammar.Tokens.Add(made);
            _ = used.Add(name);
        }
        grammar.Symbols[literal] = new TokenSymbol(made);
    }

    /// <summary>
    /// The symbols were bound before the priorities were set; bind them to the final records.
    /// </summary>
    private void RebindTokens()
    {
        var byName = grammar.Tokens.ToDictionary(x => x.Name, StringComparer.Ordinal);
        foreach (var key in grammar.Symbols.Keys.ToList())
            if (grammar.Symbols[key] is TokenSymbol { Token: var token })
                grammar.Symbols[key] = new TokenSymbol(byName[token.Name]);
    }

    // ------------------------------------------------------------ nodes and fields

    private void BuildNodes()
    {
        foreach (var rule in grammar.Rules)
        {
            var alternatives = rule.Declaration.Alternatives;
            var labels = alternatives.SelectMany(x => x.Body.Descendants()).OfType<SyntaxLabel>().ToList();
            if (rule.NoNode)
            {
                foreach (var label in labels)
                    diagnostics.Error("GG0105", label.Label.Span, $"rule '{rule.Name}^' creates no node, so it can't have labels");
                foreach (var alternative in alternatives.Where(x => x.Node is not null))
                    diagnostics.Error("GG0105", alternative.Node!.Span, $"rule '{rule.Name}^' creates no node, so its alternatives can't name one");
                continue;
            }
            if (alternatives.Any(x => x.Node is not null))
            {
                // a union: every alternative names its node or passes another rule through; several
                // alternatives may name the same node (e.g. one Binary node for all operator levels)
                foreach (var alternative in alternatives)
                {
                    if (alternative.Node is { } node)
                    {
                        var fields = Fields(rule, [alternative.Body]);
                        var existing = grammar.Nodes.FindIndex(x => x.Name == node.Text);
                        if (existing >= 0 && grammar.Nodes[existing].Rule == rule)
                            grammar.Nodes[existing] = grammar.Nodes[existing] with { Fields = Merge(grammar.Nodes[existing], fields, node) };
                        else if (Declare(node, "node"))
                            grammar.Nodes.Add(new NodeDef(node.Text, rule, fields));
                    }
                    else if (!(alternative.Body is SyntaxReference reference && grammar.Symbols.TryGetValue(reference, out var symbol) && symbol is RuleSymbol))
                        diagnostics.Error("GG0112", alternative.Span, $"this alternative of '{rule.Name}' needs a node name (@Name), or must be a single rule");
                }
            }
            else
            {
                foreach (var alternative in alternatives.Where(x => x.Associativity != Associativity.Left))
                    diagnostics.Error("GG0112", alternative.Span, "right and nonassoc need an alternative with a node name (@Name)");
                grammar.Nodes.Add(new NodeDef(rule.Name, rule, Fields(rule, alternatives.Select(x => x.Body))));
            }
        }
    }

    /// <summary>The fields of a node named by several alternatives: each label keeps one type.</summary>
    private List<FieldType> Merge(NodeDef node, List<FieldType> more, Name place)
    {
        var result = node.Fields.ToList();
        foreach (var field in more)
        {
            var existing = result.FirstOrDefault(x => x.Label == field.Label);
            if (existing is null)
                result.Add(field);
            else if (existing != field)
                diagnostics.Error("GG0106", place.Span, $"label '{field.Label}' of node '{node.Name}' has two different types in its alternatives");
        }
        return result;
    }

    private List<FieldType> Fields(RuleDef rule, IEnumerable<Syntax> bodies)
    {
        var fields = new List<FieldType>();
        foreach (var body in bodies)
            Collect(body, false);
        return fields;

        void Collect(Syntax syntax, bool inList)
        {
            switch (syntax)
            {
                case SyntaxLabel label:
                    Add(label, inList);
                    Collect(label.Item, inList);
                    break;
                case SyntaxSequence seq:
                    foreach (var item in seq.Items)
                        Collect(item, inList);
                    break;
                case SyntaxChoice choice:
                    foreach (var option in choice.Options)
                        Collect(option, inList);
                    break;
                case SyntaxRepeat repeat:
                    Collect(repeat.Item, inList || repeat.Kind != RepeatKind.Optional);
                    if (repeat.Separator is { } separator)
                        Collect(separator, true);
                    break;
            }
        }

        void Add(SyntaxLabel label, bool inList)
        {
            var item = label.Item;
            var isList = inList;
            while (item is SyntaxRepeat repeat)
            {
                isList |= repeat.Kind != RepeatKind.Optional;
                item = repeat.Item;
            }
            if (Targets(item) is not { } targets)
            {
                diagnostics.Error("GG0106", label.Label.Span, $"label '{label.Label.Text}' must stand for a token, a rule, or a choice of tokens; label the items of a group one by one");
                return;
            }
            var isToken = targets.All(x => x is TokenSymbol or ContextualSymbol);
            var rules = targets.OfType<RuleSymbol>().Select(x => x.Rule.Name).Distinct().ToList();
            if (!isToken && (rules.Count != 1 || targets.Count != rules.Count))
            {
                diagnostics.Error("GG0106", label.Label.Span, $"label '{label.Label.Text}' must stand for tokens or for one rule");
                return;
            }
            var field = new FieldType(label.Label.Text, isList, isToken, isToken ? null : rules[0]);
            var existing = fields.FirstOrDefault(x => x.Label == field.Label);
            if (existing is null)
                fields.Add(field);
            else if (existing != field)
                diagnostics.Error("GG0106", label.Label.Span, $"label '{field.Label}' of '{rule.Name}' has two different types ({Describe(existing)} and {Describe(field)})");
        }

        // the symbols a label stands for; null for a group of several items (no single type)
        List<Symbol>? Targets(Syntax syntax) => syntax switch
        {
            SyntaxLiteral or SyntaxReference => grammar.Symbols.TryGetValue(syntax, out var s) ? [s] : [],
            SyntaxChoice choice when choice.Options.All(x => x is SyntaxLiteral or SyntaxReference)
                => [.. choice.Options.SelectMany(x => Targets(x)!)],
            _ => null,
        };

        static string Describe(FieldType field)
            => (field.IsToken ? "token" : field.Rule!) + (field.IsList ? " list" : "");
    }
}
