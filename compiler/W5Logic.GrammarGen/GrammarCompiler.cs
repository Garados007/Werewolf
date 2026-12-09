using System.Collections.Generic;
using System.Linq;
using W5Logic.GrammarGen.Analysis;
using W5Logic.GrammarGen.Automata;
using W5Logic.GrammarGen.Emit;
using W5Logic.GrammarGen.Reader;
using W5Logic.GrammarGen.Resolve;

namespace W5Logic.GrammarGen;

/// <summary>
/// The result of compiling one grammar file: its diagnostics in file order and the generated
/// files (none if there is any error).
/// </summary>
internal sealed record GrammarResult(IReadOnlyList<GrammarDiagnostic> Diagnostics, IReadOnlyList<(string HintName, string Source)> Sources);

/// <summary>
/// Runs all steps on one grammar file: reader, resolver, analysis, lexer automaton and the
/// emitters. Every step runs even after errors, so all problems are reported; any error means
/// that nothing is generated.
/// </summary>
internal static class GrammarCompiler
{
    /// <param name="text">the grammar file</param>
    /// <param name="namespace">the namespace of the generated code</param>
    /// <param name="name">the grammar name, used for the file names of the generated code</param>
    /// <param name="diagnosticPrefix">the prefix of the syntax error codes of the generated parser</param>
    public static GrammarResult Compile(string text, string @namespace, string name, System.Threading.CancellationToken cancellation = default, string diagnosticPrefix = "SYN")
    {
        var diagnostics = new DiagnosticBag();
        var file = GrammarParser.Parse(text, diagnostics);
        var grammar = Resolver.Resolve(file, diagnostics);
        var analysis = GrammarAnalysis.Analyze(grammar, diagnostics, new LineMap(text));
        var automaton = LexerAutomaton.Build(grammar, diagnostics, cancellation);
        if (grammar.Rules.Count > 0 && ParserEmitter.RootNode(grammar) is null)
            diagnostics.Error("GG0114", grammar.Start.Declaration.Name.Span, $"the start rule '{grammar.Start.Name}' must create a node of its own (no ^, no @Node alternatives): it is the root of every tree");
        if (automaton.Tokens.Count + LexerEmitter.FixedKinds.Length > 256)
            diagnostics.Error("GG0115", default, "the grammar has more than 252 tokens; the parser's token sets hold 256 kinds");
        var sorted = diagnostics.Sorted().ToList();
        if (diagnostics.HasErrors)
            return new GrammarResult(sorted, []);
        var lexer = new LexerEmitter(automaton, @namespace, [.. grammar.Nodes.Select(x => x.Name)]);
        return new GrammarResult(sorted,
        [
            ($"{name}.SyntaxKind.g.cs", lexer.EmitKinds()),
            ($"{name}.Lexer.g.cs", lexer.EmitLexer()),
            ($"{name}.Parser.g.cs", new ParserEmitter(grammar, analysis, automaton, @namespace, diagnosticPrefix).Emit()),
            ($"{name}.Tree.g.cs", new TreeEmitter(grammar, @namespace).Emit()),
            ($"{name}.Docs.g.cs", new DocsEmitter(grammar, @namespace).Emit()),
        ]);
    }
}
