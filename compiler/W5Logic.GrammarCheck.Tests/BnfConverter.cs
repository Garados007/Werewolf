using W5Logic.GrammarGen;
using W5Logic.GrammarGen.Analysis;
using W5Logic.GrammarGen.Automata;
using W5Logic.GrammarGen.Reader;
using W5Logic.GrammarGen.Resolve;
using GrammarName = W5Logic.GrammarGen.Name;
using GrammarSyntax = W5Logic.GrammarGen.Syntax;

namespace W5Logic.GrammarCheck.Tests;

/// <summary>
/// A shift-reduce conflict that a <c>prefer</c> on a Pratt operator resolves on purpose: the
/// operator continues the expression although its first token could also follow it.
/// </summary>
/// <param name="Level">the level of the operator (see <see cref="PrattLevel"/>)</param>
/// <param name="Operator">the operator items</param>
internal sealed record PreferredOperator(string Description, string Rule, int Level, IReadOnlyList<Symbol> Operator);

/// <summary>
/// Converts a grammar of the generator (its resolved model) into a <see cref="Bnf"/> grammar
/// for an LR builder. See <see cref="W5LogicGrammarCheckTest"/> for how each construct is mapped.
/// </summary>
internal sealed class BnfConverter
{
    private readonly ResolvedGrammar grammar;
    private readonly GrammarAnalysis analysis;
    private readonly bool contextualAsNames;
    private readonly Dictionary<string, List<string>> contextualByBase = new(StringComparer.Ordinal);
    private readonly Bnf bnf;
    private readonly List<(Production Production, Restriction? Restriction, IReadOnlyList<Production> Preferred)> pending = [];

    public List<PreferredOperator> PreferredOperators { get; } = [];

    private BnfConverter(ResolvedGrammar grammar, GrammarAnalysis analysis, LexerAutomaton automaton, bool contextualAsNames)
    {
        this.grammar = grammar;
        this.analysis = analysis;
        this.contextualAsNames = contextualAsNames;
        foreach (var (word, token) in automaton.ContextualBase)
        {
            if (!contextualByBase.TryGetValue(token.Name, out var words))
                contextualByBase[token.Name] = words = [];
            words.Add(word);
        }
        bnf = new Bnf { Start = grammar.Start.Name };
    }

    /// <summary>
    /// Reads, resolves and converts a grammar file. Diagnostics of the generator (e.g. LL(1)
    /// conflicts) are ignored: the LR check judges the grammar on its own.
    /// </summary>
    /// <param name="contextualAsNames">a contextual keyword is a terminal of its own; with
    /// <c>true</c> it can also stand everywhere its base token (e.g. <c>Name</c>) can</param>
    public static (Bnf Grammar, IReadOnlyList<PreferredOperator> PreferredOperators) Convert(string text, bool contextualAsNames)
    {
        var diagnostics = new DiagnosticBag();
        var file = GrammarParser.Parse(text, diagnostics);
        var grammar = Resolver.Resolve(file, diagnostics);
        var analysis = GrammarAnalysis.Analyze(grammar, diagnostics);
        var automaton = LexerAutomaton.Build(grammar, diagnostics);
        var converter = new BnfConverter(grammar, analysis, automaton, contextualAsNames);
        converter.Run();
        return (converter.bnf, converter.PreferredOperators);
    }

    private void Run()
    {
        foreach (var rule in grammar.Rules)
        {
            if (analysis.Pratt.TryGetValue(rule.Name, out var pratt))
                ConvertPratt(rule, pratt);
            else
                _ = bnf.Add(rule.Name);
        }
        foreach (var rule in grammar.Rules.Where(x => !analysis.Pratt.ContainsKey(x.Name)))
            ConvertAlternatives(bnf[rule.Name], rule.Declaration.Alternatives, null);
        if (contextualAsNames)
        {
            foreach (var (token, words) in contextualByBase)
            {
                if (!bnf.Contains(AnyName(token)))
                    continue;
                var any = bnf[AnyName(token)];
                any.Productions.Add(new Production(any.Name, [Symbol.T(token)]));
                foreach (var word in words)
                    any.Productions.Add(new Production(any.Name, [Symbol.T(Contextual(word))]) { ContextualName = true });
            }
        }
        // restrictions need FIRST of the whole grammar, and each one can change it: the
        // lookaheads first, then the prefer restrictions, which use the FIRST of the preferred
        // alternatives
        foreach (var (production, restriction, preferred) in pending.OrderBy(x => x.Restriction is null))
        {
            bnf.Analyze();
            var allowed = restriction ?? Restriction.Except(preferred.SelectMany(x => bnf.First(x.Members).First));
            var forms = bnf.Restrict(production.Members, allowed);
            var productions = bnf[production.Head].Productions;
            var at = productions.IndexOf(production);
            productions.RemoveAt(at);
            if (forms.Count == 0)
                continue;
            production.Members = forms[0];
            productions.Insert(at, production);
            productions.InsertRange(at + 1, forms.Skip(1).Select(x => new Production(production.Head, x) { Greedy = production.Greedy }));
        }
        bnf.EliminateLookahead();
    }

    // ------------------------------------------------------------ rules

    /// <summary>
    /// One production per alternative. An alternative after a <c>prefer</c> alternative is
    /// restricted to the tokens the preferred one can't start with.
    /// </summary>
    /// <param name="greedy">the enclosing prefer alternative, if any: its optional items are
    /// greedy</param>
    private void ConvertAlternatives(Nonterminal head, IEnumerable<Alternative> alternatives, Alternative? greedy)
    {
        var preferred = new List<Production>();
        foreach (var alternative in alternatives)
        {
            var (members, restriction) = ConvertSequence(head.Name, alternative.Body.AsSequence(), alternative.Prefer ? alternative : greedy);
            var production = new Production(head.Name, members);
            head.Productions.Add(production);
            if (restriction is not null)
                pending.Add((production, restriction, []));
            if (preferred.Count > 0)
                pending.Add((production, null, [.. preferred]));
            if (alternative.Prefer)
                preferred.Add(production);
        }
    }

    /// <summary>
    /// A Pratt rule as a stratified grammar: level 0 holds the operands, level k the operator
    /// alternative k (1 = binds tightest) and, as a chain, level k - 1. The rule's own name is
    /// the loosest level.
    /// </summary>
    private void ConvertPratt(RuleDef rule, IReadOnlyList<PrattAlternative> pratt)
    {
        var operators = pratt.Where(x => x.Shape != AlternativeShape.Primary).OrderBy(x => x.Precedence).ToList();
        var count = operators.Count;
        var prefixLevels = operators.Where(x => x.Shape == AlternativeShape.Prefix).Select(x => x.Precedence).ToList();
        var infixLevels = operators.Where(x => x.Shape == AlternativeShape.Infix).Select(x => x.Precedence).ToList();
        // a Pratt parser reads a prefix operator at every operand; the stratified grammar has it
        // only below its level, which is the same as long as it binds tighter than every infix
        if (prefixLevels.Count > 0 && infixLevels.Count > 0 && prefixLevels.Max() > infixLevels.Min())
            throw new NotSupportedException($"Pratt rule '{rule.Name}': a prefix operator binds looser than an infix operator");
        string Level(int k) => k == count ? rule.Name : $"{rule.Name}#{k}";
        var levels = Enumerable.Range(0, count + 1).Select(k => bnf.Add(Level(k), new PrattLevel(rule.Name, k))).ToList();
        ConvertAlternatives(levels[0], pratt.Where(x => x.Shape == AlternativeShape.Primary).Select(x => x.Alternative), null);
        foreach (var op in operators)
        {
            var k = op.Precedence;
            var alternative = op.Alternative;
            var (opMembers, restriction) = ConvertSequence(Level(k), op.Operator, alternative.Prefer ? alternative : null);
            if (restriction is not null)
                throw new NotSupportedException($"lookahead in an operator of '{rule.Name}'");
            var self = Symbol.N(Level(k));
            var lower = Symbol.N(Level(k - 1));
            List<Symbol> members = (op.Shape, alternative.Associativity) switch
            {
                (AlternativeShape.Infix, Associativity.Left) => [self, .. opMembers, lower],
                (AlternativeShape.Infix, Associativity.Right) => [lower, .. opMembers, self],
                (AlternativeShape.Infix, _) => [lower, .. opMembers, lower],
                (AlternativeShape.Prefix, _) => [.. opMembers, self],
                _ => [self, .. opMembers],
            };
            levels[k].Productions.Add(new Production(levels[k].Name, members));
            levels[k].Productions.Add(new Production(levels[k].Name, [lower]));
            if (alternative.Prefer)
                PreferredOperators.Add(new PreferredOperator($"prefer on {Describe(op.Operator)} in {rule.Name}", rule.Name, k, opMembers));
        }
    }

    // ------------------------------------------------------------ items

    /// <summary>
    /// The items of a sequence. A lookahead at the start with items after it restricts the
    /// sequence to its tokens; any other lookahead stays a zero-width symbol.
    /// </summary>
    /// <param name="prefer">the alternative if it is marked with prefer: its optional items are
    /// greedy</param>
    private (List<Symbol> Members, Restriction? Restriction) ConvertSequence(string owner, IReadOnlyList<GrammarSyntax> items, Alternative? prefer)
    {
        var members = new List<Symbol>();
        Restriction? restriction = null;
        for (int i = 0; i < items.Count; i++)
        {
            if (i == 0 && items.Count > 1 && items[0] is SyntaxLookahead lookahead)
            {
                restriction = Restriction.Only(LookaheadTerminals(lookahead.Item));
                continue;
            }
            Append(owner, items[i], prefer, members);
        }
        return (members, restriction);
    }

    private void Append(string owner, GrammarSyntax item, Alternative? prefer, List<Symbol> members)
    {
        switch (item)
        {
            case SyntaxLabel label:
                Append(owner, label.Item, prefer, members);
                break;
            case SyntaxSequence sequence:
                foreach (var x in sequence.Items)
                    Append(owner, x, prefer, members);
                break;
            case SyntaxLiteral or SyntaxReference:
                members.Add(SymbolOf(item));
                break;
            case SyntaxLookahead lookahead:
                var tokens = LookaheadTerminals(lookahead.Item).Distinct().ToList();
                if (tokens is [var single])
                {
                    members.Add(new Symbol(SymbolKind.Lookahead, single));
                    break;
                }
                var tokenChoice = bnf.Add(bnf.FreeName($"{owner}:{Describe(item)}"));
                foreach (var token in tokens)
                    tokenChoice.Productions.Add(new Production(tokenChoice.Name, [new Symbol(SymbolKind.Lookahead, token)]));
                members.Add(Symbol.N(tokenChoice.Name));
                break;
            case SyntaxChoice choice:
            {
                var helper = bnf.Add(bnf.FreeName($"{owner}:{Describe(item)}"));
                ConvertAlternatives(helper, choice.Options.Select(x => new Alternative(x.Span, x, null, Associativity.Left)), prefer);
                members.Add(Symbol.N(helper.Name));
                break;
            }
            case SyntaxRepeat repeat:
                members.Add(Repeat(owner, repeat, prefer));
                break;
            default:
                throw new NotSupportedException($"unknown item {item.GetType().Name}");
        }
    }

    /// <summary>
    /// <c>x?</c> → <c>H = ε | x</c>; <c>x*</c> → <c>H = ε | H x</c>; <c>x+</c> → <c>H = x | H x</c>;
    /// <c>x ++ s</c> → <c>L = x | L s x</c>, <c>H = L | L s</c>; <c>x ** s</c> → <c>H = ε | L | L s</c>.
    /// </summary>
    private Symbol Repeat(string owner, SyntaxRepeat repeat, Alternative? prefer)
    {
        var helper = bnf.Add(bnf.FreeName($"{owner}:{Describe(repeat)}"));
        var item = Group(owner, repeat.Item, prefer);
        var self = Symbol.N(helper.Name);
        if (repeat.Separator is { } separatorSyntax)
        {
            var separator = Group(owner, separatorSyntax, prefer);
            var list = bnf.Add(bnf.FreeName($"{helper.Name}:list"));
            list.Productions.Add(new Production(list.Name, [item]));
            list.Productions.Add(new Production(list.Name, [Symbol.N(list.Name), separator, item]));
            if (repeat.Kind == RepeatKind.ZeroOrMore)
                helper.Productions.Add(new Production(helper.Name, []));
            helper.Productions.Add(new Production(helper.Name, [Symbol.N(list.Name)]));
            helper.Productions.Add(new Production(helper.Name, [Symbol.N(list.Name), separator]));
            return self;
        }
        switch (repeat.Kind)
        {
            case RepeatKind.Optional:
                helper.Productions.Add(new Production(helper.Name, [])
                {
                    Greedy = prefer is null ? null : new GreedyOptional($"prefer: greedy '{Describe(repeat)}' in {owner}", item),
                });
                helper.Productions.Add(new Production(helper.Name, [item]));
                break;
            case RepeatKind.ZeroOrMore:
                helper.Productions.Add(new Production(helper.Name, []));
                helper.Productions.Add(new Production(helper.Name, [self, item]));
                break;
            default:
                helper.Productions.Add(new Production(helper.Name, [item]));
                helper.Productions.Add(new Production(helper.Name, [self, item]));
                break;
        }
        return self;
    }

    /// <summary>One symbol for an item: itself if it is a single symbol, else a helper.</summary>
    private Symbol Group(string owner, GrammarSyntax item, Alternative? prefer)
    {
        var members = new List<Symbol>();
        Append(owner, item, prefer, members);
        if (members is [var single] && single.Kind != SymbolKind.Lookahead)
            return single;
        var helper = bnf.Add(bnf.FreeName($"{owner}:({Describe(item)})"));
        helper.Productions.Add(new Production(helper.Name, members));
        return Symbol.N(helper.Name);
    }

    private IEnumerable<string> LookaheadTerminals(GrammarSyntax item)
        => item switch
        {
            SyntaxChoice choice => choice.Options.SelectMany(LookaheadTerminals),
            SyntaxLiteral or SyntaxReference => SymbolOf(item) is { Kind: SymbolKind.Terminal } symbol
                ? [symbol.Name]
                : throw new NotSupportedException($"lookahead on {Describe(item)}: only tokens"),
            _ => throw new NotSupportedException($"lookahead on {Describe(item)}: only tokens"),
        };

    // ------------------------------------------------------------ symbols

    private Symbol SymbolOf(GrammarSyntax item)
        => grammar.Symbols[item] switch
        {
            TokenSymbol { Token: var token } when contextualAsNames && contextualByBase.ContainsKey(token.Name) => AnyNameSymbol(token.Name),
            TokenSymbol { Token: var token } => Symbol.T(token.Literal is { } literal ? $"'{literal}'" : token.Name),
            ContextualSymbol contextual => Symbol.T(Contextual(contextual.Word)),
            RuleSymbol { Rule.Name: var rule } => Symbol.N(rule),
            var other => throw new NotSupportedException($"unknown symbol {other}"),
        };

    private static string Contextual(string word) => $"'{word}'";

    private static string AnyName(string token) => $"{token}|contextual";

    private Symbol AnyNameSymbol(string token)
    {
        if (!bnf.Contains(AnyName(token)))
            _ = bnf.Add(AnyName(token));
        return Symbol.N(AnyName(token));
    }

    private static string Describe(IEnumerable<GrammarSyntax> items) => string.Join(" ", items.Select(Describe));

    /// <summary>An item as the operand of <c>?</c>, <c>*</c>, …: a sequence in parentheses.</summary>
    private static string Atom(GrammarSyntax item)
        => item is SyntaxSequence or SyntaxLabel { Item: SyntaxSequence } ? $"({Describe(item)})" : Describe(item);

    private static string Describe(GrammarSyntax item)
        => item switch
        {
            SyntaxLiteral literal => $"'{literal.Text}'",
            SyntaxReference reference => reference.Name.Text,
            SyntaxLabel label => Describe(label.Item),
            SyntaxSequence sequence => Describe(sequence.Items),
            SyntaxChoice choice => "(" + string.Join(" | ", choice.Options.Select(Describe)) + ")",
            SyntaxLookahead lookahead => "&" + Describe(lookahead.Item),
            SyntaxRepeat { Separator: { } separator } repeat => $"{Atom(repeat.Item)} {(repeat.Kind == RepeatKind.ZeroOrMore ? "**" : "++")} {Describe(separator)}",
            SyntaxRepeat repeat => Atom(repeat.Item) + repeat.Kind switch
            {
                RepeatKind.Optional => "?",
                RepeatKind.ZeroOrMore => "*",
                _ => "+",
            },
            _ => item.ToString() ?? "",
        };
}
