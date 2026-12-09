using W5Logic.Parsing;
using W5Logic.Syntax;

namespace W5Logic.Binding;

/// <summary>A node with a place in the sources (for the diagnostics and the <c>#line</c> mapping).</summary>
internal interface ISourceNode
{
    /// <summary>The place in the source; <c>null</c> for nodes that the compiler creates.</summary>
    Location? Location { get; }
}

/// <summary>A name in the source: of an element, a member, a variable, a function, ...</summary>
internal sealed class Identifier(string text, Location? location = null, SyntaxToken? token = null) : ISourceNode
{
    public string Text { get; } = text;

    public Location? Location { get; } = location;

    /// <summary>The token of the name; <c>null</c> for a name that the compiler creates.</summary>
    public SyntaxToken? Token { get; } = token;

    public override string ToString() => Text;
}

internal static class SymbolExtensions
{
    /// <summary>
    /// The element with the members of its bases if the inheritance is resolved (it is unless it
    /// has errors or the element is abstract and no base), otherwise the element itself.
    /// </summary>
    public static T Merged<T>(this T symbol)
        where T : Symbol
        => symbol.IsResolved ? (T)symbol.Resolved : symbol;
}

internal enum SymbolKind
{
    Mode,
    Phase,
    Scene,
    Label,
    Character,
    Voting,
    Option,
    Win,
    Sequence,
    Event,
}

/// <summary>
/// A declared element: a mode, phase, scene, label, character, voting, option, win, sequence or
/// event. It holds its own members; <see cref="Resolved"/> is the element with the members of its
/// bases (see <see cref="Binder.ResolveInheritance"/>).
/// </summary>
internal abstract class Symbol(SymbolKind kind, Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : ISourceNode
{
    private Symbol? resolved;

    public SymbolKind Kind { get; } = kind;

    public Identifier Name { get; } = name;

    public bool IsAbstract { get; } = isAbstract;

    /// <summary>The declaration, with the <c>abstract</c> before it.</summary>
    public Location? Location { get; } = location;

    /// <summary>The syntax of the declaration (<see cref="AbstractSyntax"/> for an abstract element).</summary>
    public ITypedSyntax Declaration { get; } = declaration;

    public List<Identifier> Bases { get; } = [];

    /// <summary>The doc comment of the declaration.</summary>
    public DocComment? Doc { get; set; }

    /// <summary>The keyword of the kind (<c>character</c>, <c>phase</c>, ...).</summary>
    public string KindName => Kind.ToString().ToLowerInvariant();

    /// <summary>The element with the members of its bases; <c>this</c> without bases.</summary>
    public Symbol Resolved => resolved ?? throw new InvalidOperationException($"The inheritance of {KindName} {Name.Text} is not resolved");

    public bool IsResolved => resolved is not null;

    internal void SetResolved(Symbol value) => resolved = value;

    /// <summary>
    /// Creates the element with the members of the resolved <paramref name="bases"/> (the own
    /// members first); <c>null</c> if the members of this kind are not inherited.
    /// </summary>
    internal abstract Symbol? Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics);

    /// <summary>Removes the later ones of names that are listed twice.</summary>
    protected static List<Identifier> Distinct(IEnumerable<Identifier> names)
    {
        var seen = new HashSet<string>();
        return [.. names.Where(x => seen.Add(x.Text))];
    }
}

/// <summary>An element with funcs (<c>func name { ... }</c>).</summary>
internal abstract class CodeSymbol(SymbolKind kind, Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : Symbol(kind, name, isAbstract, location, declaration)
{
    public List<BoundFunc> Funcs { get; } = [];

    public BoundFunc? Get(string name) => Funcs.Find(x => x.Name.Text == name);

    protected void MergeFuncs(CodeSymbol result, IReadOnlyList<Symbol> bases)
        => result.Funcs.AddRange(BoundFunc.Combine(Funcs.Concat(bases.Cast<CodeSymbol>().SelectMany(x => x.Funcs))));
}

internal sealed class ModeSymbol(Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : Symbol(SymbolKind.Mode, name, isAbstract, location, declaration)
{
    public List<Identifier> Characters { get; } = [];

    public List<Identifier> Wins { get; } = [];

    public new ModeSymbol Resolved => (ModeSymbol)base.Resolved;

    internal override Symbol Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics)
    {
        var result = new ModeSymbol(Name, IsAbstract, Location!, Declaration);
        var all = bases.Cast<ModeSymbol>().ToList();
        result.Characters.AddRange(Distinct(Characters.Concat(all.SelectMany(x => x.Characters))));
        result.Wins.AddRange(Distinct(Wins.Concat(all.SelectMany(x => x.Wins))));
        return result;
    }
}

internal sealed class PhaseSymbol(Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : CodeSymbol(SymbolKind.Phase, name, isAbstract, location, declaration)
{
    public new PhaseSymbol Resolved => (PhaseSymbol)base.Resolved;

    internal override Symbol Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics)
    {
        var result = new PhaseSymbol(Name, IsAbstract, Location!, Declaration);
        MergeFuncs(result, bases);
        return result;
    }
}

internal sealed class SceneSymbol(Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : CodeSymbol(SymbolKind.Scene, name, isAbstract, location, declaration)
{
    /// <summary>The phase of the scene (<c>phase Name;</c>).</summary>
    public Identifier? Phase { get; set; }

    /// <summary>The scenes that run after this one (<c>before { ... }</c>).</summary>
    public List<Identifier> Before { get; } = [];

    /// <summary>The scenes that run before this one (<c>after { ... }</c>).</summary>
    public List<Identifier> After { get; } = [];

    public new SceneSymbol Resolved => (SceneSymbol)base.Resolved;

    internal override Symbol Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics)
    {
        var all = bases.Cast<SceneSymbol>().ToList();
        var result = new SceneSymbol(Name, IsAbstract, Location!, Declaration)
        {
            Phase = Phase ?? all.Select(x => x.Phase).FirstOrDefault(x => x is not null),
        };
        result.Before.AddRange(Distinct(Before.Concat(all.SelectMany(x => x.Before))));
        result.After.AddRange(Distinct(After.Concat(all.SelectMany(x => x.After))));
        MergeFuncs(result, bases);
        return result;
    }
}

internal sealed class LabelSymbol(Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : CodeSymbol(SymbolKind.Label, name, isAbstract, location, declaration)
{
    public LogicTools.LabelTarget Target { get; set; }

    public List<BoundWith> Withs { get; } = [];

    public BoundWith? GetWith(string name) => Withs.FirstOrDefault(x => x.Name.Text == name);

    public new LabelSymbol Resolved => (LabelSymbol)base.Resolved;

    internal override Symbol Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics)
    {
        var all = bases.Cast<LabelSymbol>().ToList();
        var result = new LabelSymbol(Name, IsAbstract, Location!, Declaration)
        {
            Target = all.Aggregate(Target, (target, x) => target | x.Target),
        };
        MergeFuncs(result, bases);
        result.Withs.AddRange(BoundWith.Combine(Withs.Concat(all.SelectMany(x => x.Withs)), diagnostics));
        return result;
    }
}

internal sealed class CharacterSymbol(Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : CodeSymbol(SymbolKind.Character, name, isAbstract, location, declaration)
{
    public new CharacterSymbol Resolved => (CharacterSymbol)base.Resolved;

    internal override Symbol Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics)
    {
        var result = new CharacterSymbol(Name, IsAbstract, Location!, Declaration);
        MergeFuncs(result, bases);
        return result;
    }
}

internal enum VotingTarget
{
    All,
    Each,
    MultiEach,
}

internal sealed class VotingSymbol(Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : CodeSymbol(SymbolKind.Voting, name, isAbstract, location, declaration)
{
    public VotingTarget? Target { get; set; }

    public new VotingSymbol Resolved => (VotingSymbol)base.Resolved;

    internal override Symbol Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics)
    {
        var result = new VotingSymbol(Name, IsAbstract, Location!, Declaration)
        {
            Target = Target ?? bases.Cast<VotingSymbol>().Select(x => x.Target).FirstOrDefault(x => x is not null),
        };
        MergeFuncs(result, bases);
        return result;
    }
}

internal sealed class OptionSymbol(Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : Symbol(SymbolKind.Option, name, isAbstract, location, declaration)
{
    internal override Symbol? Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics) => null;
}

internal sealed class WinSymbol(Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : CodeSymbol(SymbolKind.Win, name, isAbstract, location, declaration)
{
    public new WinSymbol Resolved => (WinSymbol)base.Resolved;

    internal override Symbol Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics)
    {
        var result = new WinSymbol(Name, IsAbstract, Location!, Declaration);
        MergeFuncs(result, bases);
        return result;
    }
}

/// <summary>A sequence: its steps run in order, the steps of the bases first.</summary>
internal sealed class SequenceSymbol(Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : Symbol(SymbolKind.Sequence, name, isAbstract, location, declaration)
{
    public List<BoundStep> Steps { get; } = [];

    public new SequenceSymbol Resolved => (SequenceSymbol)base.Resolved;

    internal override Symbol Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics)
    {
        var result = new SequenceSymbol(Name, IsAbstract, Location!, Declaration);
        result.Steps.AddRange(BoundStep.Combine(Steps, bases.Cast<SequenceSymbol>().Select(x => x.Steps)));
        return result;
    }
}

internal enum TypeSpecifier
{
    Phase,
    Scene,
}

/// <summary>An event. Its targets merge with the ones of the bases like the steps of a sequence.</summary>
internal sealed class EventSymbol(Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : CodeSymbol(SymbolKind.Event, name, isAbstract, location, declaration)
{
    public List<BoundEventTarget> Targets { get; } = [];

    public new EventSymbol Resolved => (EventSymbol)base.Resolved;

    internal override Symbol Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics)
    {
        var result = new EventSymbol(Name, IsAbstract, Location!, Declaration);
        MergeFuncs(result, bases);
        var all = bases.Cast<EventSymbol>().ToList();
        // one target per scope and name, the ones of the bases first
        var targets = all.SelectMany(x => x.Targets).Concat(Targets)
            .GroupBy(x => (x.TargetSpecifier, x.Target.Text));
        foreach (var group in targets)
        {
            var own = Targets.Where(x => x.TargetSpecifier == group.Key.TargetSpecifier && x.Target.Text == group.Key.Text).ToList();
            var first = own.FirstOrDefault() ?? group.First();
            var target = new BoundEventTarget(first.Target, first.TargetSpecifier, first.Location!, first.Syntax);
            target.Steps.AddRange(BoundStep.Combine(
                own.SelectMany(x => x.Steps),
                all.Select(x => x.Targets
                    .Where(y => y.TargetSpecifier == group.Key.TargetSpecifier && y.Target.Text == group.Key.Text)
                    .SelectMany(y => y.Steps))));
            result.Targets.Add(target);
        }
        return result;
    }
}

/// <summary><c>target [phase | scene] Name { steps }</c> of an event.</summary>
internal sealed class BoundEventTarget(Identifier target, TypeSpecifier? scope, Location location, EventTargetSyntax syntax) : ISourceNode
{
    public Identifier Target { get; } = target;

    public TypeSpecifier? TargetSpecifier { get; } = scope;

    public List<BoundStep> Steps { get; } = [];

    public Location? Location { get; } = location;

    public EventTargetSyntax Syntax { get; } = syntax;
}

/// <summary><c>with type name;</c> of a label.</summary>
internal sealed class BoundWith(Identifier type, Identifier name, Location location, WithSyntax syntax) : ISourceNode
{
    public Identifier Type { get; } = type;

    public Identifier Name { get; } = name;

    public Location? Location { get; } = location;

    public WithSyntax Syntax { get; } = syntax;

    public DocComment? Doc { get; init; }

    /// <summary>The members by name; a name with two types is an error.</summary>
    public static IEnumerable<BoundWith> Combine(IEnumerable<BoundWith> withs, DiagnosticBag diagnostics)
    {
        var dict = new Dictionary<string, BoundWith>();
        foreach (var with in withs)
            if (!dict.TryAdd(with.Name.Text, with))
            {
                var other = dict[with.Name.Text];
                if (with.Type.Text == other.Type.Text)
                    continue;
                diagnostics.Error(DiagnosticCodes.Redefinition, with, $"Cannot redefine member {with.Name.Text} with type {with.Type.Text} ...");
                diagnostics.Warning(DiagnosticCodes.Redefinition, other, $"... when it was defined with type {other.Type.Text} here.");
            }
        return dict.Values;
    }

    public Type GetValueType()
    {
        return Type.Text switch
        {
            "character" => ValueType.Character,
            "string" => ValueType.String,
            "int" => ValueType.Int,
            "bool" => ValueType.Bool,
            _ => throw new InvalidOperationException($"Cannot convert type {Type.Text}"),
        };
    }
}

/// <summary><c>func name { ... }</c></summary>
internal sealed class BoundFunc(Identifier name, BoundBlock body, Location? location, FuncSyntax? syntax) : ISourceNode
{
    public Identifier Name { get; } = name;

    public BoundBlock Body { get; } = body;

    public Location? Location { get; } = location;

    /// <summary><c>null</c> for a func that merges the funcs of the same name of the bases.</summary>
    public FuncSyntax? Syntax { get; } = syntax;

    public DocComment? Doc { get; init; }

    /// <summary>
    /// One func per name (in the order of the first one, the own funcs first); a name with
    /// several funcs gets a merged body (<see cref="BoundBlock.Combine"/>).
    /// </summary>
    public static IEnumerable<BoundFunc> Combine(IEnumerable<BoundFunc> funcs)
    {
        return funcs.GroupBy(x => x.Name.Text)
            .Select(x => x.Count() == 1 ? x.First()
                : new BoundFunc(new Identifier(x.Key), BoundBlock.Combine(x.Select(x => x.Body)), null, null) { Doc = x.First().Doc });
    }
}

/// <summary><c>[auto] step name { ... }</c> of a sequence or an event target.</summary>
internal sealed class BoundStep(Identifier name, bool isAuto, BoundBlock body, Location location, StepSyntax syntax) : ISourceNode
{
    public Identifier Name { get; } = name;

    /// <summary>
    /// An auto step (`auto step name { ... }`) does only bookkeeping: it runs without waiting for
    /// the game master or the auto continue delay and is not shown to the players.
    /// </summary>
    public bool IsAuto { get; } = isAuto;

    public BoundBlock Body { get; } = body;

    public Location? Location { get; } = location;

    public StepSyntax Syntax { get; } = syntax;

    public DocComment? Doc { get; init; }

    /// <summary>
    /// One step per name, the steps of the bases first (<paramref name="steps"/>: the own ones
    /// first, then the bases'). A name with several steps gets a merged body
    /// (<see cref="BoundBlock.Combine"/>); it is an auto step only if every part is one, otherwise
    /// it would hide a step that needs the players.
    /// </summary>
    public static IEnumerable<BoundStep> Combine(IEnumerable<BoundStep> own, IEnumerable<IEnumerable<BoundStep>> bases)
    {
        var all = own.ToList();
        var order = bases.SelectMany(x => x).Concat(all).Select(x => x.Name.Text).Distinct().ToList();
        var byName = all.Concat(bases.SelectMany(x => x)).GroupBy(x => x.Name.Text).ToDictionary(x => x.Key, x => x.ToList());
        foreach (var name in order)
        {
            var steps = byName[name];
            yield return steps.Count == 1 ? steps[0]
                : new BoundStep(steps[0].Name, steps.All(x => x.IsAuto), BoundBlock.Combine(steps.Select(x => x.Body)), steps[0].Location!, steps[0].Syntax) { Doc = steps[0].Doc };
        }
    }
}
