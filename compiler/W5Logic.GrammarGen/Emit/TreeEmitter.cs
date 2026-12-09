using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using W5Logic.GrammarGen.Analysis;
using W5Logic.GrammarGen.Resolve;

namespace W5Logic.GrammarGen.Emit;

/// <summary>
/// Writes the typed view of the syntax tree: a class per node kind with a property per field,
/// an interface per rule without a node of its own (unions, <c>^</c> rules; their nodes implement
/// it), <c>SyntaxNodes.Wrap</c>, a visitor and a walker.
/// </summary>
internal sealed class TreeEmitter(ResolvedGrammar grammar, string @namespace)
{
    private static string Pascal(string label) => char.ToUpperInvariant(label[0]) + label.Substring(1);

    private bool HasOwnNode(RuleDef rule)
        => !rule.NoNode && rule.Declaration.Alternatives.All(x => x.Node is null);

    private string TypeOf(string rule)
    {
        var def = grammar.Rule(rule)!;
        return HasOwnNode(def) ? $"{rule}Syntax" : $"I{rule}Syntax";
    }

    /// <summary>The node kinds a reference to the rule can produce as one child.</summary>
    private HashSet<string> Produces(RuleDef rule, HashSet<string> visited)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (!visited.Add(rule.Name))
            return result;
        if (HasOwnNode(rule))
        {
            _ = result.Add(rule.Name);
            return result;
        }
        foreach (var alternative in rule.Declaration.Alternatives)
        {
            if (alternative.Node is { } node)
                _ = result.Add(node.Text);
            else if (alternative.Body is SyntaxReference reference && grammar.Symbols.TryGetValue(reference, out var symbol) && symbol is RuleSymbol { Rule: var inner })
                result.UnionWith(Produces(inner, visited));
        }
        return result;
    }

    public string Emit()
    {
        var w = new CodeWriter();
        _ = w.Line(CodeWriter.Header).Line().Line("using W5Logic.Syntax;").Line().Line($"namespace {@namespace};").Line();
        var unions = grammar.Rules.Where(x => !HasOwnNode(x)).ToList();
        var interfaces = grammar.Nodes.ToDictionary(x => x.Name, _ => new List<string>(), StringComparer.Ordinal);
        foreach (var union in unions)
        {
            _ = w.Line($"/// <summary>A node of rule <c>{union.Name}</c>.</summary>");
            _ = w.Line($"public interface I{union.Name}Syntax : ITypedSyntax {{ }}").Line();
            foreach (var node in Produces(union, []))
                if (interfaces.TryGetValue(node, out var list))
                    list.Add($"I{union.Name}Syntax");
        }

        foreach (var node in grammar.Nodes)
        {
            var bases = string.Join(", ", interfaces[node.Name].Prepend("ITypedSyntax"));
            _ = w.Line($"/// <summary>Node <c>{node.Name}</c> (rule <c>{node.Rule.Name}</c>).</summary>");
            _ = w.Open($"public sealed partial class {node.Name}Syntax : {bases}");
            _ = w.Line($"internal {node.Name}Syntax(SyntaxNode node) => UnderlyingNode = node;").Line();
            _ = w.Line("public SyntaxNode UnderlyingNode { get; }");
            for (int i = 0; i < node.Fields.Count; i++)
            {
                var field = node.Fields[i];
                var name = Pascal(field.Label);
                _ = w.Line();
                _ = w.Line($"/// <summary>Field <c>{field.Label}</c>.</summary>");
                if (field.IsToken)
                {
                    _ = w.Line(field.IsList
                        ? $"public global::System.Collections.Generic.IEnumerable<SyntaxToken> {name} => UnderlyingNode.Tokens({i});"
                        : $"public SyntaxToken? {name} => UnderlyingNode.Token({i});");
                }
                else
                {
                    var type = TypeOf(field.Rule!);
                    _ = w.Line(field.IsList
                        ? $"public global::System.Collections.Generic.IEnumerable<{type}> {name} => global::System.Linq.Enumerable.OfType<{type}>(global::System.Linq.Enumerable.Select(UnderlyingNode.Nodes({i}), SyntaxNodes.Wrap));"
                        : $"public {type}? {name} => SyntaxNodes.Wrap(UnderlyingNode.Node({i})) as {type};");
                }
            }
            _ = w.Line().Line("public override string ToString() => UnderlyingNode.ToString();");
            _ = w.Close().Line();
        }

        _ = w.Line("/// <summary>The typed view of nodes.</summary>");
        _ = w.Open("public static class SyntaxNodes");
        _ = w.Line("/// <summary>The typed node for a node, <c>null</c> for error nodes.</summary>");
        _ = w.Open("public static ITypedSyntax? Wrap(SyntaxNode? node) => node?.Kind switch");
        foreach (var node in grammar.Nodes)
            _ = w.Line($"(int)SyntaxKind.{node.Name} => new {node.Name}Syntax(node),");
        _ = w.Line("_ => null,");
        _ = w.Close(";");
        _ = w.Close().Line();

        _ = w.Line("/// <summary>A visitor; every Visit method calls <see cref=\"DefaultVisit\"/> unless overridden.</summary>");
        _ = w.Open("public abstract class SyntaxVisitor<T>");
        _ = w.Open("public T Visit(SyntaxNode node) => node.Kind switch");
        foreach (var node in grammar.Nodes)
            _ = w.Line($"(int)SyntaxKind.{node.Name} => Visit{node.Name}(new {node.Name}Syntax(node)),");
        _ = w.Line("_ => DefaultVisit(node),");
        _ = w.Close(";").Line();
        _ = w.Line("protected virtual T DefaultVisit(SyntaxNode node) => default!;");
        foreach (var node in grammar.Nodes)
            _ = w.Line().Line($"public virtual T Visit{node.Name}({node.Name}Syntax node) => DefaultVisit(node.UnderlyingNode);");
        _ = w.Close().Line();

        _ = w.Line("/// <summary>Visits every node of a tree, depth first; override a method to look at a kind.</summary>");
        _ = w.Open("public abstract class SyntaxWalker");
        _ = w.Open("public void Visit(SyntaxNode node)");
        _ = w.Open("switch (node.Kind)");
        foreach (var node in grammar.Nodes)
            _ = w.Line($"case (int)SyntaxKind.{node.Name}: Visit{node.Name}(new {node.Name}Syntax(node)); break;");
        _ = w.Line("default: VisitChildren(node); break;");
        _ = w.Close();
        _ = w.Close().Line();
        _ = w.Open("protected virtual void VisitChildren(SyntaxNode node)");
        _ = w.Line("foreach (var child in node.ChildNodes())");
        _ = w.Line("    Visit(child);");
        _ = w.Close();
        foreach (var node in grammar.Nodes)
            _ = w.Line().Line($"public virtual void Visit{node.Name}({node.Name}Syntax node) => VisitChildren(node.UnderlyingNode);");
        _ = w.Close();
        return w.ToString();
    }
}

/// <summary>
/// Writes <c>GrammarDocs</c>: the shape of the tree (ungrammar style), the keyword and operator
/// lists (for editor highlighting) and a Markdown page of the grammar.
/// </summary>
internal sealed class DocsEmitter(ResolvedGrammar grammar, string @namespace)
{
    internal static string Print(Syntax syntax) => syntax switch
    {
        SyntaxLiteral literal => $"'{literal.Text}'",
        SyntaxReference reference => reference.Name.Text,
        SyntaxLabel label => $"{label.Label.Text}:{PrintAtom(label.Item)}",
        SyntaxSequence seq => string.Join(" ", seq.Items.Select(PrintAtom)),
        SyntaxChoice choice => string.Join(" | ", choice.Options.Select(Print)),
        SyntaxRepeat { Separator: { } separator } list => $"{PrintAtom(list.Item)} {(list.Kind == RepeatKind.ZeroOrMore ? "**" : "++")} {PrintAtom(separator)}",
        SyntaxRepeat repeat => PrintAtom(repeat.Item) + repeat.Kind switch { RepeatKind.Optional => "?", RepeatKind.ZeroOrMore => "*", _ => "+" },
        SyntaxLookahead lookahead => "&" + PrintAtom(lookahead.Item),
        _ => "",
    };

    private static string PrintAtom(Syntax syntax)
        => syntax is SyntaxSequence or SyntaxChoice ? $"({Print(syntax)})" : Print(syntax);

    private static string PrintAlternative(Alternative alternative)
    {
        var flags = new List<string>();
        if (alternative.Associativity == Associativity.Right)
            flags.Add("right");
        if (alternative.Associativity == Associativity.NonAssoc)
            flags.Add("nonassoc");
        if (alternative.Prefer)
            flags.Add("prefer");
        var annotation = alternative.Node is null && flags.Count == 0 ? "" : $" @{string.Join(" ", flags.Prepend(alternative.Node?.Text ?? "").Where(x => x.Length > 0))}";
        return Print(alternative.Body) + annotation;
    }

    public string Tree()
    {
        var sb = new StringBuilder();
        foreach (var node in grammar.Nodes)
        {
            var fields = node.Fields.Select(x => $"{x.Label}:{(x.IsToken ? "Token" : x.Rule)}{(x.IsList ? "*" : "")}");
            _ = sb.Append(node.Name).Append(" = ").Append(string.Join(" ", fields)).Append('\n');
        }
        return sb.ToString();
    }

    public string Markdown()
    {
        var sb = new StringBuilder("# Grammar\n\nGenerated from the grammar file. The first rule is the start rule.\n\n## Tokens\n\n| Token | Pattern |\n|-|-|\n");
        foreach (var token in grammar.Tokens.Where(x => !x.IsKeyword && x.Literal is null))
            _ = sb.Append("| `").Append(token.Name).Append("` | ").Append(token.Role switch { TokenRole.Trivia => "trivia", TokenRole.Doc => "doc comment", _ => "token" }).Append(" |\n");
        _ = sb.Append("\nKeywords: ").Append(string.Join(", ", grammar.Tokens.Where(x => x.IsKeyword).Select(x => $"`{x.Literal}`"))).Append('\n');
        if (grammar.Contextual.Count > 0)
            _ = sb.Append("\nContextual keywords (keywords only where a rule expects them): ").Append(string.Join(", ", grammar.Contextual.Select(x => $"`{x}`"))).Append('\n');
        _ = sb.Append("\n## Rules\n\n```\n");
        foreach (var rule in grammar.Rules)
        {
            _ = sb.Append(rule.Name).Append(rule.NoNode ? "^" : "").Append(" =");
            var alternatives = rule.Declaration.Alternatives.Select(PrintAlternative).ToList();
            _ = alternatives.Count == 1
                ? sb.Append(' ').Append(alternatives[0]).Append(";\n")
                : sb.Append("\n    ").Append(string.Join("\n  | ", alternatives)).Append(";\n");
        }
        _ = sb.Append("```\n\n## Tree\n\n```\n").Append(Tree()).Append("```\n");
        return sb.ToString();
    }

    public string Emit()
    {
        var w = new CodeWriter();
        _ = w.Line(CodeWriter.Header).Line().Line($"namespace {@namespace};").Line();
        _ = w.Line("/// <summary>Documentation of the grammar, written by the generator.</summary>");
        _ = w.Open("public static class GrammarDocs");
        _ = w.Line("/// <summary>The nodes and their fields, one line per node.</summary>");
        _ = w.Line($"public const string Tree = {CodeWriter.String(Tree())};").Line();
        _ = w.Line("/// <summary>A Markdown page of the grammar.</summary>");
        _ = w.Line($"public const string Markdown = {CodeWriter.String(Markdown())};").Line();
        _ = w.Line("/// <summary>The reserved keywords.</summary>");
        _ = w.Line($"public static readonly string[] Keywords = [{string.Join(", ", grammar.Tokens.Where(x => x.IsKeyword).Select(x => CodeWriter.String(x.Literal!)))}];").Line();
        _ = w.Line("/// <summary>The contextual keywords.</summary>");
        _ = w.Line($"public static readonly string[] ContextualKeywords = [{string.Join(", ", grammar.Contextual.Select(CodeWriter.String))}];").Line();
        _ = w.Line("/// <summary>The operators and punctuation, longest first.</summary>");
        var operators = grammar.Tokens.Where(x => !x.IsKeyword && x.Literal is { } l && !char.IsLetter(l[0]) && x.Role == TokenRole.Token)
            .Select(x => x.Literal!).Distinct().OrderByDescending(x => x.Length).ThenBy(x => x, StringComparer.Ordinal);
        _ = w.Line($"public static readonly string[] Operators = [{string.Join(", ", operators.Select(CodeWriter.String))}];");
        _ = w.Close();
        return w.ToString();
    }
}
