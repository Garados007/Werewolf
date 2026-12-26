namespace W5Logic.Binding;

/// <summary>
/// The elements of all sources by kind and name, in the order of the sources and declarations
/// (this order is the order of the generated code).
/// </summary>
internal sealed class BoundProgram
{
    public Dictionary<string, ModeSymbol> Modes { get; } = [];
    public Dictionary<string, PhaseSymbol> Phases { get; } = [];
    public Dictionary<string, SceneSymbol> Scenes { get; } = [];
    public Dictionary<string, LabelSymbol> Labels { get; } = [];
    public Dictionary<string, CharacterSymbol> Characters { get; } = [];
    public Dictionary<string, VotingSymbol> Votings { get; } = [];
    public Dictionary<string, OptionSymbol> Options { get; } = [];
    public Dictionary<string, WinSymbol> Wins { get; } = [];
    public Dictionary<string, SequenceSymbol> Sequences { get; } = [];
    public Dictionary<string, EventSymbol> Events { get; } = [];
    public Dictionary<string, FactionSymbol> Factions { get; } = [];

    /// <summary>The template functions at the root, by name.</summary>
    public Dictionary<string, BoundTemplate> Templates { get; } = [];

    /// <summary>The invariants, by name.</summary>
    public Dictionary<string, BoundInvariant> Invariants { get; } = [];

    /// <summary>
    /// The folder of the sources (with <c>/</c> and a final <c>/</c>; empty if they have none in
    /// common): the paths of the asserts in the generated code are relative to it, so they don't
    /// depend on the place of the checkout.
    /// </summary>
    public string SourceRoot { get; init; } = "";

    /// <summary>
    /// The real mode of this run (its <c>#if</c> are resolved for it); <c>null</c> for a group
    /// without real modes. <c>setting(name)</c> reads its settings.
    /// </summary>
    public string? RealMode { get; init; }

    /// <summary>The scene order; set by the <see cref="Validator"/>.</summary>
    public Flow? Flow { get; set; }

    public DiagnosticBag Diagnostics { get; }

    /// <summary>
    /// Declares the elements, the template functions at the root and the invariants; a second
    /// element of the same kind and name, a second template or invariant of the same name is an
    /// error.
    /// </summary>
    public BoundProgram(
        IEnumerable<Symbol> symbols,
        DiagnosticBag diagnostics,
        IEnumerable<BoundTemplate>? templates = null,
        IEnumerable<BoundInvariant>? invariants = null)
    {
        Diagnostics = diagnostics;
        foreach (var symbol in symbols)
        {
            var added = symbol switch
            {
                ModeSymbol x => Modes.TryAdd(x.Name.Text, x),
                PhaseSymbol x => Phases.TryAdd(x.Name.Text, x),
                SceneSymbol x => Scenes.TryAdd(x.Name.Text, x),
                LabelSymbol x => Labels.TryAdd(x.Name.Text, x),
                CharacterSymbol x => Characters.TryAdd(x.Name.Text, x),
                VotingSymbol x => Votings.TryAdd(x.Name.Text, x),
                OptionSymbol x => Options.TryAdd(x.Name.Text, x),
                WinSymbol x => Wins.TryAdd(x.Name.Text, x),
                SequenceSymbol x => Sequences.TryAdd(x.Name.Text, x),
                EventSymbol x => Events.TryAdd(x.Name.Text, x),
                FactionSymbol x => Factions.TryAdd(x.Name.Text, x),
                _ => throw new InvalidOperationException($"Unexpected symbol {symbol.GetType().Name}"),
            };
            if (!added)
                Diagnostics.Error(DiagnosticCodes.Redefinition, symbol, $"Redefinition of {symbol.KindName} `{symbol.Name.Text}`.");
        }
        foreach (var template in templates ?? [])
            if (!Templates.TryAdd(template.Name.Text, template))
                Diagnostics.Error(DiagnosticCodes.Redefinition, template.Name, $"Redefinition of template `{template.Display}`.");
        foreach (var invariant in invariants ?? [])
            if (!Invariants.TryAdd(invariant.Name.Text, invariant))
                Diagnostics.Error(DiagnosticCodes.Redefinition, invariant.Name, $"Redefinition of invariant `{invariant.Name.Text}`.");
    }

    /// <summary>The elements of one kind by name.</summary>
    public IReadOnlyDictionary<string, Symbol> Table(SymbolKind kind) => kind switch
    {
        SymbolKind.Mode => Cast(Modes),
        SymbolKind.Phase => Cast(Phases),
        SymbolKind.Scene => Cast(Scenes),
        SymbolKind.Label => Cast(Labels),
        SymbolKind.Character => Cast(Characters),
        SymbolKind.Voting => Cast(Votings),
        SymbolKind.Option => Cast(Options),
        SymbolKind.Win => Cast(Wins),
        SymbolKind.Sequence => Cast(Sequences),
        SymbolKind.Event => Cast(Events),
        SymbolKind.Faction => Cast(Factions),
        _ => throw new InvalidOperationException($"Unexpected kind {kind}"),
    };

    private static IReadOnlyDictionary<string, Symbol> Cast<T>(Dictionary<string, T> dict)
        where T : Symbol
        => new SymbolTable<T>(dict);

    /// <summary>All elements: kind by kind, each in declaration order.</summary>
    public IEnumerable<Symbol> All
        => Enum.GetValues(typeof(SymbolKind)).Cast<SymbolKind>().SelectMany(x => Table(x).Values);

    private sealed class SymbolTable<T>(Dictionary<string, T> dict) : IReadOnlyDictionary<string, Symbol>
        where T : Symbol
    {
        public Symbol this[string key] => dict[key];

        public IEnumerable<string> Keys => dict.Keys;

        public IEnumerable<Symbol> Values => dict.Values;

        public int Count => dict.Count;

        public bool ContainsKey(string key) => dict.ContainsKey(key);

        public bool TryGetValue(string key, out Symbol value)
        {
            var found = dict.TryGetValue(key, out var symbol);
            value = symbol!;
            return found;
        }

        public IEnumerator<KeyValuePair<string, Symbol>> GetEnumerator()
            => dict.Select(x => new KeyValuePair<string, Symbol>(x.Key, x.Value)).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
