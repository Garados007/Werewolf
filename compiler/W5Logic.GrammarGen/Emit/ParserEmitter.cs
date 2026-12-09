using System;
using System.Collections.Generic;
using System.Linq;
using W5Logic.GrammarGen.Analysis;
using W5Logic.GrammarGen.Automata;
using W5Logic.GrammarGen.Resolve;

namespace W5Logic.GrammarGen.Emit;

/// <summary>
/// Writes the parser: one method per rule (recursive descent, decisions by <c>switch</c> on
/// FIRST sets), a binding-power loop for Pratt rules, and the error recovery of
/// <c>W5Logic.Syntax.ParserBase</c>. Every method gets the recovery set of its callers; every
/// call adds what can follow the call in its rule.
/// </summary>
internal sealed class ParserEmitter
{
    private readonly ResolvedGrammar grammar;
    private readonly GrammarAnalysis analysis;
    private readonly LexerAutomaton automaton;
    private readonly string @namespace;
    private readonly string prefix;
    private readonly Dictionary<string, string> sets = new(StringComparer.Ordinal);
    private readonly List<string> setDeclarations = [];
    private CodeWriter w = new();

    public ParserEmitter(ResolvedGrammar grammar, GrammarAnalysis analysis, LexerAutomaton automaton, string @namespace, string diagnosticPrefix)
    {
        this.grammar = grammar;
        this.analysis = analysis;
        this.automaton = automaton;
        this.@namespace = @namespace;
        prefix = diagnosticPrefix;
    }

    /// <summary>The node kind of the start rule (the root of every tree).</summary>
    public static NodeDef? RootNode(ResolvedGrammar grammar)
        => grammar.Rules.Count == 0 || grammar.Start.NoNode ? null : grammar.Nodes.FirstOrDefault(x => x.Name == grammar.Start.Name);

    // ------------------------------------------------------------ helpers

    private static string Kind(string name) => $"(int)SyntaxKind.{name}";

    private Symbol? SymbolOf(Syntax syntax) => grammar.Symbols.TryGetValue(syntax, out var s) ? s : null;

    private static Syntax Unlabel(Syntax syntax) => syntax is SyntaxLabel label ? Unlabel(label.Item) : syntax;

    /// <summary>A static token set for the kinds of a terminal set (contextual keywords are
    /// checked by text, the end of the file is a kind).</summary>
    private string Set(IEnumerable<string> terminals)
    {
        var kinds = terminals.Where(x => !x.StartsWith("ctx:", StringComparison.Ordinal)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        var key = string.Join(",", kinds);
        if (sets.TryGetValue(key, out var name))
            return name;
        name = $"Set{sets.Count}";
        sets[key] = name;
        setDeclarations.Add(kinds.Count == 0
            ? $"private static readonly TokenSet {name} = default;"
            : $"private static readonly TokenSet {name} = TokenSet.Of({string.Join(", ", kinds.Select(Kind))});");
        return name;
    }

    private static IEnumerable<string> Contextual(IEnumerable<string> terminals)
        => terminals.Where(x => x.StartsWith("ctx:", StringComparison.Ordinal)).Select(x => x.Substring(4)).Distinct().OrderBy(x => x, StringComparer.Ordinal);

    private string AtContextual(string word)
        => $"AtContextual({Kind(automaton.ContextualBase[word].Name)}, {CodeWriter.String(word)})";

    /// <summary>A condition: the current token is in the terminal set.</summary>
    private string Condition(TerminalSet terminals)
    {
        var parts = new List<string>();
        if (terminals.Any(x => !x.StartsWith("ctx:", StringComparison.Ordinal)))
            parts.Add($"{Set(terminals)}.Contains(Current)");
        parts.AddRange(Contextual(terminals).Select(AtContextual));
        return parts.Count == 0 ? "false" : string.Join(" || ", parts);
    }

    private static string Recovery(string set) => $"recovery | {set}";

    private static string Field(NodeDef? node, string label, string fallback)
    {
        if (node is null)
            return fallback;
        var index = node.Fields.ToList().FindIndex(x => x.Label == label);
        return index < 0 ? fallback : index.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string Describe(string rule) => rule;

    private NodeDef? Node(string name) => grammar.Nodes.FirstOrDefault(x => x.Name == name);

    /// <summary>Closing tokens: closing brackets, terminators and separators. A token is one when
    /// it ends a sequence or separates list items, starts no rule and is no operator of a Pratt
    /// rule.</summary>
    private IEnumerable<string> Closers()
    {
        var ends = new HashSet<string>(StringComparer.Ordinal);
        var other = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in grammar.Rules)
            other.UnionWith(analysis.First(rule.Name));
        foreach (var op in analysis.Pratt.Values.SelectMany(x => x))
            foreach (var item in op.Operator.SelectMany(x => x.Descendants()))
                if (SymbolOf(item) is TokenSymbol symbol)
                    _ = other.Add(symbol.Token.Name);
        string? TokenOf(Syntax item)
        {
            while (item is SyntaxLabel label)
                item = label.Item;
            return SymbolOf(item) is TokenSymbol token ? token.Token.Name : null;
        }
        foreach (var rule in grammar.Rules)
            foreach (var syntax in rule.Declaration.Alternatives.SelectMany(x => x.Body.Descendants()))
            {
                if (syntax is SyntaxRepeat { Separator: { } separator } && TokenOf(separator) is { } sep)
                    _ = ends.Add(sep);
                if (syntax is not SyntaxSequence { Items.Count: > 1 } sequence)
                    continue;
                if (TokenOf(sequence.Items[^1]) is { } token)
                    _ = ends.Add(token);
            }
        return automaton.Tokens.Where(x => x.Role == TokenRole.Token && x.Literal is not null && ends.Contains(x.Name) && !other.Contains(x.Name))
            .Select(x => x.Name);
    }

    /// <summary>Pairs of brackets: a sequence that starts with a punctuation token and ends with a
    /// closing token (<see cref="Closers"/>), e.g. <c>'(' value:Expr ')'</c>.</summary>
    private IEnumerable<(string Open, string Close)> Brackets()
    {
        var closers = new HashSet<string>(Closers(), StringComparer.Ordinal);
        TokenDef? TokenOf(Syntax item)
        {
            while (item is SyntaxLabel label)
                item = label.Item;
            return SymbolOf(item) is TokenSymbol token ? token.Token : null;
        }
        var pairs = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var rule in grammar.Rules)
            foreach (var syntax in rule.Declaration.Alternatives.SelectMany(x => x.Body.Descendants()))
                if (syntax is SyntaxSequence { Items.Count: > 1 } sequence
                    && TokenOf(sequence.Items[0]) is { IsKeyword: false, Literal: not null } open
                    && TokenOf(sequence.Items[^1]) is { } close && closers.Contains(close.Name) && open.Name != close.Name)
                    if (!pairs.ContainsKey(open.Name)) pairs[open.Name] = close.Name;
        return pairs.Select(x => (x.Key, x.Value));
    }

    // ------------------------------------------------------------ whole parser

    public string Emit()
    {
        var root = RootNode(grammar)!;
        w = new CodeWriter();
        var body = new CodeWriter();
        var swap = w;
        w = body;
        foreach (var rule in grammar.Rules)
        {
            if (analysis.Pratt.TryGetValue(rule.Name, out var pratt))
                EmitPrattRule(rule, pratt);
            else EmitRule(rule);
        }
        w = swap;

        _ = w.Line(CodeWriter.Header).Line().Line("using W5Logic.Syntax;").Line().Line($"namespace {@namespace};").Line();
        _ = w.Line("/// <summary>");
        _ = w.Line("/// The parser: recursive descent with a Pratt loop for expressions. It never throws and always");
        _ = w.Line("/// builds a complete, lossless tree; syntax errors are in <see cref=\"SyntaxTree.Diagnostics\"/>.");
        _ = w.Line("/// </summary>");
        _ = w.Open("public sealed partial class Parser : ParserBase");
        _ = w.Line("private Parser(string text)");
        _ = w.Line($"    : base(text, global::System.Linq.Enumerable.Select(Lexer.Tokenize(text), x => ((int)x.Kind, x.Start, x.Length)), kind => Lexer.IsTrivia((SyntaxKind)kind), {CodeWriter.String(prefix)}, {Set(Closers())}, Lexer.Contextual.Keys, [{string.Join(", ", Brackets().Select(x => $"({Kind(x.Open)}, {Kind(x.Close)})"))}])");
        _ = w.Open().Close().Line();
        _ = w.Line("/// <summary>Parses a text.</summary>");
        _ = w.Open("public static SyntaxTree Parse(string text)");
        _ = w.Line("var parser = new Parser(text);");
        _ = w.Line($"parser.Parse{grammar.Start.Name}(-1, default);");
        _ = w.Line($"return parser.Finish({Kind(root.Name)});");
        _ = w.Close().Line();
        _ = w.Open("protected override string Describe(int kind) => kind switch");
        _ = w.Line($"{Kind("EndOfFile")} => \"the end of the file\",");
        foreach (var token in automaton.Tokens.Where(x => x.Role == TokenRole.Token))
            _ = w.Line($"{Kind(token.Name)} => {CodeWriter.String(token.Literal is { } l ? $"'{l}'" : token.Name)},");
        _ = w.Line("_ => kind.ToString(),");
        _ = w.Close(";").Line();
        foreach (var declaration in setDeclarations)
            _ = w.Line(declaration);
        _ = w.Line();
        var text = body.ToString();
        foreach (var line in text.Split('\n'))
            _ = w.Line(line);
        _ = w.Close();
        return w.ToString().Replace("\n\n\n", "\n\n");
    }

    // ------------------------------------------------------------ rules

    /// <summary>
    /// The method of a rule: it counts the nesting depth, so deeply nested input is an error
    /// instead of a stack overflow, and calls the method with the parsing code.
    /// </summary>
    private void EmitGuard(string name, string parameters, string arguments)
    {
        _ = w.Open($"private void {name}({parameters})");
        _ = w.Line("if (!Enter(recovery)) return;");
        _ = w.Line($"try {{ {name}Core({arguments}); }}");
        _ = w.Line("finally { Exit(); }");
        _ = w.Close().Line();
    }

    private void EmitRule(RuleDef rule)
    {
        var alternatives = rule.Declaration.Alternatives;
        var ownNode = !rule.NoNode && alternatives.All(x => x.Node is null) ? Node(rule.Name) : null;
        EmitGuard($"Parse{rule.Name}", "int field, TokenSet recovery", "field, recovery");
        _ = w.Open($"private void Parse{rule.Name}Core(int field, TokenSet recovery)");
        if (!analysis.IsNullable(rule.Name))
        {
            _ = w.Open($"if (!({ContextualFirst(analysis.First(rule.Name))}RecoverTo({Set(analysis.First(rule.Name))}, recovery, {CodeWriter.String(Describe(rule.Name))})))");
            if (ownNode is not null)
                _ = w.Line($"Builder.StartNode({Kind(ownNode.Name)}, field);").Line("Builder.FinishNode();");
            _ = w.Line("return;");
            _ = w.Close();
        }
        if (ownNode is not null)
            _ = w.Line($"Builder.StartNode({Kind(ownNode.Name)}, field);");
        var options = alternatives.Select(alternative => (alternative.Body, alternative.Prefer, (Action)(() =>
        {
            if (ownNode is not null)
                EmitItems(alternative.Body, ownNode, "-1", new TerminalSet());
            else if (alternative.Node is { } name)
            {
                var node = Node(name.Text)!;
                _ = w.Line($"Builder.StartNode({Kind(node.Name)}, field);");
                EmitItems(alternative.Body, node, "-1", new TerminalSet());
                _ = w.Line("Builder.FinishNode();");
            }
            // a pass-through alternative or an alternative of a rule without a node: the
            // elements go to the caller's node with the caller's field
            else EmitItems(alternative.Body, null, "field", new TerminalSet());
        }))).ToList();
        EmitDecision(options, new TerminalSet());
        if (ownNode is not null)
            _ = w.Line("Builder.FinishNode();");
        _ = w.Close().Line();
    }

    /// <summary>The contextual keywords of a FIRST set as checks before the recovery: they are
    /// tokens of their base kind, so only the text tells them apart.</summary>
    private string ContextualFirst(TerminalSet first)
        => string.Concat(Contextual(first).Select(word => $"{AtContextual(word)} || "));

    /// <summary>
    /// A decision between options: contextual keywords first (by text), then a switch on the
    /// token kind. An earlier option wins over a later one on the same token (that is what
    /// <c>@prefer</c> allows); an option that can be empty is the default.
    /// </summary>
    private void EmitDecision(IReadOnlyList<(Syntax Body, bool Prefer, Action Emit)> options, TerminalSet after)
    {
        if (options.Count == 1)
        {
            options[0].Emit();
            return;
        }
        var firsts = options.Select(x => analysis.FirstOf(x.Body)).ToList();
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var conditions = new List<(int Option, List<string> Contextual, List<string> Kinds)>();
        for (int i = 0; i < options.Count; i++)
        {
            var mine = firsts[i].First.Where(taken.Add).ToList();
            conditions.Add((i, [.. Contextual(mine)], [.. mine.Where(x => !x.StartsWith("ctx:", StringComparison.Ordinal))]));
        }
        var empty = Enumerable.Range(0, options.Count).Where(i => firsts[i].Nullable).DefaultIfEmpty(-1).First();
        var keyword = "if";
        foreach (var (option, contextual, _) in conditions.Where(x => x.Contextual.Count > 0))
        {
            _ = w.Open($"{keyword} ({string.Join(" || ", contextual.Select(AtContextual))})");
            options[option].Emit();
            _ = w.Close();
            keyword = "else if";
        }
        if (conditions.All(x => x.Kinds.Count == 0))
        {
            if (keyword != "if" && empty >= 0)
            {
                _ = w.Open("else");
                options[empty].Emit();
                _ = w.Close();
            }
            return;
        }
        if (keyword != "if")
            _ = w.Open("else");
        _ = w.Open("switch (Current)");
        foreach (var (option, _, kinds) in conditions.Where(x => x.Kinds.Count > 0))
        {
            foreach (var kind in kinds)
                _ = w.Line($"case {Kind(kind)}:");
            _ = w.Open();
            options[option].Emit();
            _ = w.Line("break;");
            _ = w.Close();
        }
        _ = w.Line("default:");
        _ = w.Open();
        if (empty >= 0)
            options[empty].Emit();
        _ = w.Line("break;");
        _ = w.Close();
        _ = w.Close();
        if (keyword != "if")
            _ = w.Close();
    }

    // ------------------------------------------------------------ items

    /// <summary>
    /// The items of a sequence. <paramref name="after"/> is what follows the sequence inside its
    /// rule (the rest of the recovery set comes from the callers at run time).
    /// </summary>
    private void EmitItems(Syntax syntax, NodeDef? node, string field, TerminalSet after)
    {
        var items = syntax.AsSequence();
        for (int i = 0; i < items.Count; i++)
        {
            var (restFirst, restNullable) = analysis.FirstOfSequence(items.Skip(i + 1));
            var follow = new TerminalSet(restFirst);
            if (restNullable)
                follow.UnionWith(after);
            EmitItem(items[i], node, field, follow);
        }
    }

    private void EmitItem(Syntax syntax, NodeDef? node, string field, TerminalSet follow)
    {
        switch (syntax)
        {
            case SyntaxLabel label:
                EmitItem(label.Item, node, Field(node, label.Label.Text, field), follow);
                break;
            case SyntaxSequence:
                EmitItems(syntax, node, field, follow);
                break;
            case SyntaxChoice choice when choice.Options.All(x => SymbolOf(x) is TokenSymbol):
                {
                    // one of several tokens
                    var first = analysis.FirstOf(choice).First;
                    _ = w.Line($"ExpectOneOf({Set(first)}, {CodeWriter.String(DescribeFirst(first))}, {field}, {Recovery(Set(follow))});");
                    break;
                }
            case SyntaxChoice choice:
                {
                    var (first, nullable) = analysis.FirstOf(choice);
                    var options = choice.Options.Select(x => (x, false, (Action)(() => EmitItems(x, node, field, follow)))).ToList();
                    if (nullable)
                        EmitDecision(options, follow);
                    else
                    {
                        // a lookahead option is not named in the message: "expected ';'", not "expected ';' or '}'"
                        var consuming = new TerminalSet(choice.Options.Where(x => x is not SyntaxLookahead).SelectMany(x => analysis.FirstOf(x).First));
                        var what = DescribeFirst(consuming.Count > 0 ? consuming : first);
                        _ = w.Open($"if ({ContextualFirst(first)}RecoverTo({Set(first)}, {Recovery(Set(follow))}, {CodeWriter.String(what)}))");
                        EmitDecision(options, follow);
                        _ = w.Close();
                    }
                    break;
                }
            case SyntaxRepeat { Separator: { } separator } list:
                EmitSeparated(list, separator, node, field, follow);
                break;
            case SyntaxRepeat repeat:
                EmitRepeat(repeat, node, field, follow);
                break;
            case SyntaxLookahead lookahead:
                {
                    var first = analysis.FirstOf(lookahead).First;
                    _ = w.Line($"ExpectAhead({Set(first)}, {CodeWriter.String(DescribeFirst(first))}, {Recovery(Set(follow))});");
                    break;
                }
            default:
                EmitLeaf(syntax, field, follow);
                break;
        }
    }

    private string ContextualOr(TerminalSet first)
        => string.Concat(Contextual(first).Select(word => $" || {AtContextual(word)}"));

    private string DescribeFirst(TerminalSet first)
    {
        var names = first.Take(4).Select(x => x.StartsWith("ctx:", StringComparison.Ordinal)
            ? $"'{x.Substring(4)}'"
            : grammar.Tokens.FirstOrDefault(t => t.Name == x)?.Literal is { } literal ? $"'{literal}'" : x).ToList();
        return names.Count == 1 ? names[0] : $"one of {string.Join(", ", names)}{(first.Count > 4 ? ", …" : "")}";
    }

    private void EmitLeaf(Syntax syntax, string field, TerminalSet follow)
    {
        var set = Recovery(Set(follow));
        switch (SymbolOf(syntax))
        {
            case TokenSymbol token:
                _ = w.Line($"Expect({Kind(token.Token.Name)}, {field}, {set});");
                break;
            case ContextualSymbol contextual:
                _ = w.Line($"ExpectContextual({Kind(automaton.ContextualBase[contextual.Word].Name)}, {CodeWriter.String(contextual.Word)}, {field}, {set});");
                break;
            case RuleSymbol rule:
                _ = w.Line($"Parse{rule.Rule.Name}({field}, {set});");
                break;
        }
    }

    private void EmitRepeat(SyntaxRepeat repeat, NodeDef? node, string field, TerminalSet follow)
    {
        var first = analysis.FirstOf(repeat.Item).First;
        var loopFollow = new TerminalSet(follow);
        loopFollow.UnionWith(first);
        if (repeat.Kind == RepeatKind.Optional)
        {
            _ = w.Open($"if ({Condition(first)})");
            EmitItem(repeat.Item, node, field, follow);
            _ = w.Close();
            return;
        }
        if (repeat.Kind == RepeatKind.OneOrMore)
            EmitItem(repeat.Item, node, field, loopFollow);
        // every turn consumes a token or ends the loop: a token that neither starts an item nor
        // can follow the loop is skipped
        _ = w.Open("while (true)");
        _ = w.Open($"if ({Condition(first)})");
        _ = w.Line("var start = Position;");
        EmitItem(repeat.Item, node, field, loopFollow);
        _ = w.Line("if (Position == start) SkipUnexpected();");
        _ = w.Line("continue;");
        _ = w.Close();
        _ = w.Line($"if (Current == {Kind("EndOfFile")} || ({Recovery(Set(follow))}).Contains(Current){ContextualOr(follow)}) break;");
        _ = w.Line("SkipUnexpected();");
        _ = w.Close();
    }

    private void EmitSeparated(SyntaxRepeat list, Syntax separator, NodeDef? node, string field, TerminalSet follow)
    {
        var itemFirst = analysis.FirstOf(list.Item).First;
        var separatorFirst = analysis.FirstOf(separator).First;
        var afterItem = new TerminalSet(follow);
        afterItem.UnionWith(separatorFirst);
        var afterSeparator = new TerminalSet(follow);
        afterSeparator.UnionWith(itemFirst);
        if (list.Kind == RepeatKind.ZeroOrMore)
            _ = w.Open($"if ({Condition(itemFirst)})");
        else _ = w.Open();
        EmitItem(list.Item, node, field, afterItem);
        _ = w.Open($"while ({Condition(separatorFirst)})");
        // the separators belong to no field: a list field holds only the items
        EmitItem(separator, node, "-1", afterSeparator);
        // a separator after the last item is allowed
        _ = w.Line($"if (!({Condition(itemFirst)})) break;");
        EmitItem(list.Item, node, field, afterItem);
        _ = w.Close();
        _ = w.Close();
    }

    // ------------------------------------------------------------ Pratt rules

    private void EmitPrattRule(RuleDef rule, IReadOnlyList<PrattAlternative> pratt)
    {
        var levels = pratt.Count(x => x.Shape != AlternativeShape.Primary);
        int Power(int precedence) => (levels - precedence + 1) * 2;
        var operandFirst = analysis.First(rule.Name);

        _ = w.Line($"private void Parse{rule.Name}(int field, TokenSet recovery) => Parse{rule.Name}(field, recovery, 0);").Line();
        EmitGuard($"Parse{rule.Name}", "int field, TokenSet recovery, int minPower", "field, recovery, minPower");
        _ = w.Open($"private void Parse{rule.Name}Core(int field, TokenSet recovery, int minPower)");
        _ = w.Open($"if (!({ContextualFirst(operandFirst)}RecoverTo({Set(operandFirst)}, recovery, {CodeWriter.String(Describe(rule.Name))})))");
        _ = w.Line("return;");
        _ = w.Close();
        _ = w.Line("var checkpoint = Builder.Checkpoint();");
        _ = w.Line("var wrapped = 0;");
        var operatorFirst = analysis.OperatorFirst(pratt);
        var afterOperand = new TerminalSet(operatorFirst);

        // the operand
        var operands = pratt.Where(x => x.Shape is AlternativeShape.Primary or AlternativeShape.Prefix).ToList();
        EmitDecision(operands.Select(alternative => (alternative.Alternative.Body, alternative.Alternative.Prefer, (Action)(() =>
        {
            var items = alternative.Alternative.Body.AsSequence();
            if (alternative.Alternative.Node is not { } name)
            {
                // a single rule: its node is the operand
                EmitItems(alternative.Alternative.Body, null, "field", afterOperand);
                return;
            }
            var node = Node(name.Text)!;
            _ = w.Line($"Builder.StartNode({Kind(node.Name)}, field);");
            if (alternative.Shape == AlternativeShape.Prefix)
            {
                var operandField = items[^1] is SyntaxLabel label ? Field(node, label.Label.Text, "-1") : "-1";
                EmitItems(new SyntaxSequence(alternative.Alternative.Span, alternative.Operator), node, "-1", operandFirst);
                _ = w.Line($"Parse{rule.Name}({operandField}, {Recovery(Set(afterOperand))}, {Power(alternative.Precedence)});");
            }
            else EmitItems(alternative.Alternative.Body, node, "-1", afterOperand);
            _ = w.Line("Builder.FinishNode();");
        }))).ToList(), afterOperand);

        // the operators
        var operators = pratt.Where(x => x.Shape is AlternativeShape.Infix or AlternativeShape.Postfix).ToList();
        if (operators.Any(x => x.Alternative.Associativity == Associativity.NonAssoc))
            _ = w.Line("var chained = -1;");
        _ = w.Open("while (true)");
        var options = new List<(TerminalSet First, PrattAlternative Alternative)>();
        foreach (var op in operators)
            options.Add((analysis.FirstOfSequence(op.Operator).First, op));
        foreach (var (first, op) in options.Where(x => Contextual(x.First).Any()))
        {
            _ = w.Open($"if ({string.Join(" || ", Contextual(first).Select(AtContextual))})");
            EmitOperator(rule, op, Power, afterOperand);
            _ = w.Line("continue;");
            _ = w.Close();
        }
        _ = w.Open("switch (Current)");
        foreach (var (first, op) in options)
        {
            var kinds = first.Where(x => !x.StartsWith("ctx:", StringComparison.Ordinal)).ToList();
            if (kinds.Count == 0)
                continue;
            foreach (var kind in kinds)
                _ = w.Line($"case {Kind(kind)}:");
            _ = w.Open();
            EmitOperator(rule, op, Power, afterOperand);
            _ = w.Line("continue;");
            _ = w.Close();
        }
        _ = w.Line("default:");
        _ = w.Line("    return;");
        _ = w.Close();
        _ = w.Close();
        _ = w.Close().Line();
    }

    private void EmitOperator(RuleDef rule, PrattAlternative op, Func<int, int> power, TerminalSet afterOperand)
    {
        var node = op.Alternative.Node is { } name ? Node(name.Text) : null;
        var items = op.Alternative.Body.AsSequence();
        var leftPower = power(op.Precedence);
        var rightPower = op.Alternative.Associativity == Associativity.Right ? leftPower : leftPower + 1;
        _ = w.Line($"if ({leftPower} < minPower) return;");
        var anyNonAssoc = analysis.Pratt[rule.Name].Any(x => x.Alternative.Associativity == Associativity.NonAssoc);
        if (op.Alternative.Associativity == Associativity.NonAssoc)
        {
            _ = w.Line($"if (chained == {op.Precedence}) ReportError(\"0004\", \"these operators can't be chained; use parentheses\");");
            _ = w.Line($"chained = {op.Precedence};");
        }
        else if (anyNonAssoc)
            _ = w.Line("chained = -1;");
        var leftField = items[0] is SyntaxLabel left ? Field(node, left.Label.Text, "-1") : "-1";
        // a long chain wraps the left operand again and again; beyond the depth limit the
        // operator and its right operand go into an error node beside it
        _ = w.Line("if (CanWrap(wrapped++))");
        _ = w.Line(node is null
            ? $"    Builder.StartNodeAt(checkpoint, {Kind("Error")}, field, -1);"
            : $"    Builder.StartNodeAt(checkpoint, {Kind(node.Name)}, field, {leftField});");
        _ = w.Line("else");
        _ = w.Line($"    Builder.StartNode({Kind("Error")}, -1);");
        var operandFirst = analysis.First(rule.Name);
        if (op.Shape == AlternativeShape.Infix)
        {
            EmitItems(new SyntaxSequence(op.Alternative.Span, op.Operator), node, "-1", operandFirst);
            var rightField = items[^1] is SyntaxLabel right ? Field(node, right.Label.Text, "-1") : "-1";
            _ = w.Line($"Parse{rule.Name}({rightField}, {Recovery(Set(afterOperand))}, {rightPower});");
        }
        else EmitItems(new SyntaxSequence(op.Alternative.Span, op.Operator), node, "-1", afterOperand);
        _ = w.Line("Builder.FinishNode();");
    }
}
