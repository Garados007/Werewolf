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

/// <summary>The order in which the members of an element and of its bases run.</summary>
internal static class Inheritance
{
    /// <summary>
    /// Declaration order: the members of the bases in the order the bases are listed (each base
    /// with its own bases first, depth first), then the own members. With
    /// <c>D : B, C</c>, <c>B : A</c> and <c>C : A</c> the code of a func runs A, B, C, D (a base
    /// reached twice runs once, at its first place: see <see cref="BoundBlock.Combine"/>).
    /// <paramref name="bases"/> are the members of the resolved bases, so they are already in
    /// this order.
    /// </summary>
    public static IEnumerable<T> Order<T>(IEnumerable<T> own, IEnumerable<IEnumerable<T>> bases)
        => bases.SelectMany(x => x).Concat(own);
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
    Faction,
}

/// <summary>
/// A declared element: a mode, phase, scene, label, character, voting, option, win, sequence,
/// event or faction. It holds its own members; <see cref="Resolved"/> is the element with the members of its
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

    /// <summary>
    /// The template functions declared in the element (not the ones of its bases; they are found
    /// by <see cref="TemplateExpander"/>).
    /// </summary>
    public List<BoundTemplate> Templates { get; } = [];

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
        => result.Funcs.AddRange(BoundFunc.Combine(Inheritance.Order(Funcs, bases.Cast<CodeSymbol>().Select(x => x.Funcs))));
}

internal sealed class ModeSymbol(Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : Symbol(SymbolKind.Mode, name, isAbstract, location, declaration)
{
    public List<Identifier> Characters { get; } = [];

    public List<Identifier> Wins { get; } = [];

    /// <summary>The flags the mode sets (<c>flag { A, B }</c>); <c>#if</c> tests them.</summary>
    public List<Identifier> Flags { get; } = [];

    /// <summary>The settings the mode declares and the defaults it changes, as written.</summary>
    public List<SettingSymbol> Settings { get; } = [];

    private List<EffectiveSetting>? effectiveSettings;

    /// <summary>
    /// The settings of the mode with those of its bases (<see cref="ResolveSettings"/>); set on
    /// the resolved mode.
    /// </summary>
    public List<EffectiveSetting> EffectiveSettings
        => effectiveSettings ?? throw new InvalidOperationException($"The settings of mode {Name.Text} are not resolved");

    /// <summary>The settings of a mode without bases; a merged mode gets them in <see cref="Merge"/>.</summary>
    internal List<EffectiveSetting> ResolveSettings(DiagnosticBag diagnostics)
        => effectiveSettings ??= EffectiveSetting.Merge(this, [], diagnostics);

    public new ModeSymbol Resolved => (ModeSymbol)base.Resolved;

    internal override Symbol Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics)
    {
        var result = new ModeSymbol(Name, IsAbstract, Location!, Declaration);
        var all = bases.Cast<ModeSymbol>().ToList();
        result.Characters.AddRange(Distinct(Characters.Concat(all.SelectMany(x => x.Characters))));
        result.Wins.AddRange(Distinct(Wins.Concat(all.SelectMany(x => x.Wins))));
        result.Flags.AddRange(Distinct(Flags.Concat(all.SelectMany(x => x.Flags))));
        result.Settings.AddRange(Settings);
        foreach (var @base in all)
            _ = @base.ResolveSettings(diagnostics);
        result.effectiveSettings = EffectiveSetting.Merge(this, all, diagnostics);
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

    /// <summary>The label stays with the role when the player changes it (<c>role_bound;</c>).</summary>
    public bool RoleBound { get; set; }

    public List<BoundWith> Withs { get; } = [];

    public BoundWith? GetWith(string name) => Withs.FirstOrDefault(x => x.Name.Text == name);

    public new LabelSymbol Resolved => (LabelSymbol)base.Resolved;

    internal override Symbol Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics)
    {
        var all = bases.Cast<LabelSymbol>().ToList();
        var result = new LabelSymbol(Name, IsAbstract, Location!, Declaration)
        {
            Target = all.Aggregate(Target, (target, x) => target | x.Target),
            RoleBound = RoleBound || all.Any(x => x.RoleBound),
        };
        MergeFuncs(result, bases);
        result.Withs.AddRange(BoundWith.Combine(Withs.Concat(all.SelectMany(x => x.Withs)), diagnostics));
        return result;
    }
}

internal sealed class CharacterSymbol(Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : CodeSymbol(SymbolKind.Character, name, isAbstract, location, declaration)
{
    /// <summary>
    /// The default faction of the character (<c>faction Name;</c>); a character without one
    /// takes the one of its first base that has one.
    /// </summary>
    public Identifier? Faction { get; set; }

    /// <summary>
    /// The number of spare cards of the role (<c>spare N;</c>); a character without one takes the
    /// one of its first base that has one.
    /// </summary>
    public int? Spare { get; set; }

    public new CharacterSymbol Resolved => (CharacterSymbol)base.Resolved;

    internal override Symbol Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics)
    {
        var result = new CharacterSymbol(Name, IsAbstract, Location!, Declaration)
        {
            Faction = Faction ?? bases.Cast<CharacterSymbol>().Select(x => x.Faction).FirstOrDefault(x => x is not null),
            Spare = Spare ?? bases.Cast<CharacterSymbol>().Select(x => x.Spare).FirstOrDefault(x => x is not null),
        };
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

/// <summary>Who may vote in a voting at all (<c>voters</c>); the names match <c>Werewolf.Theme.VoterScope</c>.</summary>
internal enum VotingVoters
{
    Enabled,
    Disabled,
    All,
}

internal sealed class VotingSymbol(Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : CodeSymbol(SymbolKind.Voting, name, isAbstract, location, declaration)
{
    public VotingTarget? Target { get; set; }

    /// <summary>The declared voters; <c>null</c> = not declared here (inherited, default enabled).</summary>
    public VotingVoters? Voters { get; set; }

    public new VotingSymbol Resolved => (VotingSymbol)base.Resolved;

    internal override Symbol Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics)
    {
        var result = new VotingSymbol(Name, IsAbstract, Location!, Declaration)
        {
            Target = Target ?? bases.Cast<VotingSymbol>().Select(x => x.Target).FirstOrDefault(x => x is not null),
            Voters = Voters ?? bases.Cast<VotingSymbol>().Select(x => x.Voters).FirstOrDefault(x => x is not null),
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

/// <summary><c>faction Name;</c>: a side of the game. Each character belongs to one at a time.</summary>
internal sealed class FactionSymbol(Identifier name, Location location, ITypedSyntax declaration)
    : Symbol(SymbolKind.Faction, name, false, location, declaration)
{
    internal override Symbol? Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics) => null;
}

internal sealed class WinSymbol(Identifier name, bool isAbstract, Location location, ITypedSyntax declaration)
    : CodeSymbol(SymbolKind.Win, name, isAbstract, location, declaration)
{
    /// <summary>
    /// The faction of a win shorthand (<c>faction Name;</c>): the win ends the game when every
    /// living character is in the faction, and its members win. Inherited from the first base
    /// that has one.
    /// </summary>
    public Identifier? Faction { get; set; }

    public new WinSymbol Resolved => (WinSymbol)base.Resolved;

    internal override Symbol Merge(IReadOnlyList<Symbol> bases, DiagnosticBag diagnostics)
    {
        var result = new WinSymbol(Name, IsAbstract, Location!, Declaration)
        {
            Faction = Faction ?? bases.Cast<WinSymbol>().Select(x => x.Faction).FirstOrDefault(x => x is not null),
        };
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
        // one target per scope and name
        var targets = Inheritance.Order(Targets, all.Select(x => x.Targets))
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
            "faction" => ValueType.Faction,
            _ => throw new InvalidOperationException($"Cannot convert type {Type.Text}"),
        };
    }
}

/// <summary>
/// <c>template func name($a, $b) { ... }</c> at the root (<see cref="Owner"/> is <c>null</c>) or
/// in an element. A call <c>#name(...)</c> is replaced by the body before the types are checked
/// (<see cref="TemplateExpander"/>).
/// </summary>
internal sealed class BoundTemplate(Identifier name, IReadOnlyList<Identifier> parameters, BoundBlock body, Location location, TemplateSyntax syntax, Symbol? owner)
    : ISourceNode
{
    public Identifier Name { get; } = name;

    /// <summary>The parameters with their <c>$</c>.</summary>
    public IReadOnlyList<Identifier> Parameters { get; } = parameters;

    public BoundBlock Body { get; } = body;

    public Location? Location { get; } = location;

    public TemplateSyntax Syntax { get; } = syntax;

    /// <summary>The element that declares the template; <c>null</c> at the root.</summary>
    public Symbol? Owner { get; } = owner;

    public DocComment? Doc { get; init; }

    /// <summary><c>#name</c> for the messages.</summary>
    public string Display => "#" + Name.Text;
}

/// <summary>
/// <c>invariant name { ... }</c> at the root: a rule that holds at every stable point of a game.
/// Its body only reads the game (<see cref="Validator"/>) and reports with <c>assert</c>; the
/// tests run it, the server never does.
/// </summary>
internal sealed class BoundInvariant(Identifier name, BoundBlock body, Location location, InvariantSyntax syntax) : ISourceNode
{
    public Identifier Name { get; } = name;

    public BoundBlock Body { get; } = body;

    public Location? Location { get; } = location;

    public InvariantSyntax Syntax { get; } = syntax;

    public DocComment? Doc { get; init; }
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
    /// One func per name (<paramref name="funcs"/> in the order of <see cref="Inheritance.Order"/>);
    /// a name with several funcs gets a merged body (<see cref="BoundBlock.Combine"/>) and the
    /// doc of the nearest func that has one.
    /// </summary>
    public static IEnumerable<BoundFunc> Combine(IEnumerable<BoundFunc> funcs)
    {
        return funcs.Distinct().GroupBy(x => x.Name.Text)
            .Select(x => x.Count() == 1 ? x.First()
                : new BoundFunc(new Identifier(x.Key), BoundBlock.Combine(x.Select(x => x.Body)), null, null)
                {
                    Doc = x.Reverse().Select(x => x.Doc).FirstOrDefault(x => x is not null),
                });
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
    /// One step per name, in the order of <see cref="Inheritance.Order"/> (a step keeps the place
    /// of its first part). A name with several steps gets a merged body
    /// (<see cref="BoundBlock.Combine"/>); it is an auto step only if every part is one, otherwise
    /// it would hide a step that needs the players.
    /// </summary>
    public static IEnumerable<BoundStep> Combine(IEnumerable<BoundStep> own, IEnumerable<IEnumerable<BoundStep>> bases)
    {
        foreach (var group in Inheritance.Order(own, bases).Distinct().GroupBy(x => x.Name.Text))
        {
            var steps = group.ToList();
            var last = steps[^1];
            yield return steps.Count == 1 ? last
                : new BoundStep(last.Name, steps.All(x => x.IsAuto), BoundBlock.Combine(steps.Select(x => x.Body)), last.Location!, last.Syntax)
                {
                    Doc = steps.AsEnumerable().Reverse().Select(x => x.Doc).FirstOrDefault(x => x is not null),
                };
        }
    }
}
