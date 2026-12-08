using System.Collections.Generic;
using System.Linq;
using W5Logic.GrammarGen.Automata;
using W5Logic.GrammarGen.Resolve;

namespace W5Logic.GrammarGen.Emit;

/// <summary>
/// Writes the <c>SyntaxKind</c> enum and the direct-coded lexer: every state of the minimal
/// automaton is a label, every transition a <c>case</c> of a <c>switch</c> on the character
/// followed by a <c>goto</c> (no tables). The lexer agrees with <see cref="Dfa.Match"/>.
/// </summary>
internal sealed class LexerEmitter(LexerAutomaton automaton, string @namespace, IReadOnlyList<string> nodes)
{
    /// <summary>The fixed kinds before the tokens (the same numbers as <c>W5Logic.Syntax.FixedKinds</c>).</summary>
    public static readonly string[] FixedKinds = ["None", "EndOfFile", "BadToken", "Error"];

    public string EmitKinds()
    {
        var w = new CodeWriter();
        _ = w.Line(CodeWriter.Header).Line().Line($"namespace {@namespace};").Line();
        _ = w.Line("/// <summary>The kinds of tokens and syntax nodes.</summary>");
        _ = w.Open("public enum SyntaxKind");
        _ = w.Line("/// <summary>No kind (default value).</summary>").Line("None,");
        _ = w.Line("/// <summary>The end of the input; has no text.</summary>").Line("EndOfFile,");
        _ = w.Line("/// <summary>Text no token matches (an unknown character, an unterminated string or comment).</summary>").Line("BadToken,");
        _ = w.Line("/// <summary>A node with the tokens the parser skipped after a syntax error.</summary>").Line("Error,");
        foreach (var token in automaton.Tokens)
        {
            var what = token.Literal is { } literal
                ? $"<c>{Escape(CodeWriter.String(literal))}</c>"
                : $"{Role(token.Role)} {token.Name}";
            _ = w.Line($"/// <summary>{what}</summary>").Line($"{token.Name},");
        }
        foreach (var node in nodes)
            _ = w.Line($"/// <summary>node {node}</summary>").Line($"{node},");
        _ = w.Close();
        return w.ToString();
    }

    private static string Role(TokenRole role) => role switch
    {
        TokenRole.Trivia => "trivia",
        TokenRole.Doc => "doc comment",
        _ => "token",
    };

    private static string Escape(string text)
        => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    public string EmitLexer()
    {
        var dfa = automaton.Dfa;
        var w = new CodeWriter();
        _ = w.Line(CodeWriter.Header).Line().Line($"namespace {@namespace};").Line();
        _ = w.Line("/// <summary>A token: its kind and its place in the text.</summary>");
        _ = w.Line("public readonly record struct LexedToken(SyntaxKind Kind, int Start, int Length);").Line();
        _ = w.Line("/// <summary>");
        _ = w.Line("/// The lexer: longest match, ties go to the token declared first (keywords before the other");
        _ = w.Line("/// tokens). Text no token matches becomes a <see cref=\"SyntaxKind.BadToken\"/>.");
        _ = w.Line("/// </summary>");
        _ = w.Open("public static partial class Lexer");

        // whole input
        _ = w.Line("/// <summary>All tokens of a text, trivia included, ending with <see cref=\"SyntaxKind.EndOfFile\"/>.</summary>");
        _ = w.Open("public static global::System.Collections.Generic.List<LexedToken> Tokenize(string text)");
        _ = w.Line("var tokens = new global::System.Collections.Generic.List<LexedToken>();");
        _ = w.Line("var position = 0;");
        _ = w.Open("while (position < text.Length)");
        _ = w.Line("var (kind, length) = Next(text, position);");
        _ = w.Line("tokens.Add(new LexedToken(kind, position, length));");
        _ = w.Line("position += length;");
        _ = w.Close();
        _ = w.Line("tokens.Add(new LexedToken(SyntaxKind.EndOfFile, text.Length, 0));");
        _ = w.Line("return tokens;");
        _ = w.Close().Line();

        // facts about kinds
        EmitKindSwitch(w, "IsTrivia", "Trivia and doc comments: the parser skips them.",
            automaton.Tokens.Where(x => x.Role != TokenRole.Token));
        EmitKindSwitch(w, "IsDoc", "Doc comments.", automaton.Tokens.Where(x => x.Role == TokenRole.Doc));
        EmitKindSwitch(w, "IsKeyword", "Reserved keywords.", automaton.Tokens.Where(x => x.IsKeyword));
        _ = w.Line("/// <summary>The fixed text of a keyword or punctuation token, otherwise <c>null</c>.</summary>");
        _ = w.Open("public static string? FixedText(SyntaxKind kind) => kind switch");
        foreach (var token in automaton.Tokens.Where(x => x.Literal is not null))
            _ = w.Line($"SyntaxKind.{token.Name} => {CodeWriter.String(token.Literal!)},");
        _ = w.Line("_ => null,");
        _ = w.Close(";").Line();
        _ = w.Line("/// <summary>The contextual keywords: identifier-like tokens the parser checks by text.</summary>");
        _ = w.Open("public static readonly global::System.Collections.Generic.IReadOnlyDictionary<string, SyntaxKind> Contextual = new global::System.Collections.Generic.Dictionary<string, SyntaxKind>");
        foreach (var pair in automaton.ContextualBase.OrderBy(x => x.Key, System.StringComparer.Ordinal))
            _ = w.Line($"[{CodeWriter.String(pair.Key)}] = SyntaxKind.{pair.Value.Name},");
        _ = w.Close(";").Line();

        // the automaton
        _ = w.Line("/// <summary>The next token at <paramref name=\"position\"/> (which must be inside the text).</summary>");
        _ = w.Open("public static (SyntaxKind Kind, int Length) Next(string text, int position)");
        _ = w.Line("int i = position;");
        _ = w.Line("int end = text.Length;");
        _ = w.Line("SyntaxKind lastKind = SyntaxKind.None;");
        _ = w.Line("int lastEnd = position;");
        _ = w.Line("goto S0;");
        for (int s = 0; s < dfa.StateCount; s++)
        {
            _ = w.Label($"S{s}");
            if (dfa.Accept[s] >= 0)
            {
                _ = w.Line($"lastKind = SyntaxKind.{automaton.Tokens[dfa.Accept[s]].Name};");
                _ = w.Line("lastEnd = i;");
            }
            var targets = Transitions(dfa, s);
            if (targets.Count == 0)
            {
                _ = w.Line("goto Done;");
                continue;
            }
            if (dfa.Unterminated.Count > 0 && dfa.Unterminated[s])
                _ = w.Line("if (i >= end) goto Unterminated;");
            else _ = w.Line("if (i >= end) goto Done;");
            _ = w.Open("switch (text[i])");
            foreach (var (target, set) in targets)
            {
                // a set of all characters is the default case (a pattern would always match)
                _ = w.Line(set.Equals(CharSet.All)
                    ? $"default: i++; goto S{target};"
                    : $"case {CodeWriter.Pattern(set)}: i++; goto S{target};");
            }
            if (!targets.Aggregate(CharSet.Empty, (a, x) => a.Union(x.Set)).Equals(CharSet.All))
                _ = w.Line("default: goto Done;");
            _ = w.Close();
        }
        if (dfa.Unterminated.Any(x => x))
        {
            _ = w.Label("Unterminated");
            _ = w.Line("// the input ends inside a delimited token (e.g. a block comment)");
            _ = w.Line("if (i > lastEnd) return (SyntaxKind.BadToken, i - position);");
        }
        _ = w.Label("Done");
        _ = w.Line("if (lastKind != SyntaxKind.None) return (lastKind, lastEnd - position);");
        _ = w.Line("if (i > position) return (SyntaxKind.BadToken, i - position);");
        _ = w.Line("// unknown characters in a row form one bad token");
        _ = w.Line("i = position + 1;");
        _ = w.Line("while (i < end && !StartsToken(text[i])) i++;");
        _ = w.Line("return (SyntaxKind.BadToken, i - position);");
        _ = w.Close().Line();

        var startSet = Transitions(dfa, dfa.Start).Aggregate(CharSet.Empty, (a, x) => a.Union(x.Set));
        _ = w.Line("/// <summary>Whether a token can start with the character.</summary>");
        _ = w.Line(startSet.IsEmpty ? "public static bool StartsToken(char c) => false;"
            : startSet.Equals(CharSet.All) ? "public static bool StartsToken(char c) => true;"
            : $"public static bool StartsToken(char c) => c is {CodeWriter.Pattern(startSet)};");
        _ = w.Close();
        return w.ToString();
    }

    private static void EmitKindSwitch(CodeWriter w, string name, string summary, IEnumerable<TokenDef> tokens)
    {
        var list = tokens.ToList();
        _ = w.Line($"/// <summary>{summary}</summary>");
        _ = w.Line(list.Count == 0
            ? $"public static bool {name}(SyntaxKind kind) => false;"
            : $"public static bool {name}(SyntaxKind kind) => kind is {string.Join(" or ", list.Select(x => $"SyntaxKind.{x.Name}"))};");
        _ = w.Line();
    }

    /// <summary>The transitions of a state grouped by target, in target order.</summary>
    private static List<(int Target, CharSet Set)> Transitions(Dfa dfa, int state)
    {
        var byTarget = new SortedDictionary<int, CharSet>();
        for (int c = 0; c < dfa.Classes.Count; c++)
        {
            var target = dfa.Next[state][c];
            if (target < 0)
                continue;
            byTarget[target] = byTarget.TryGetValue(target, out var set) ? set.Union(dfa.Classes[c]) : dfa.Classes[c];
        }
        return [.. byTarget.Select(x => (x.Key, x.Value))];
    }
}
