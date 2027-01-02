using W5Logic.Binding;

namespace W5Logic;

/// <summary>
/// The elements one real mode uses, from the program of its run (with its <c>#if</c> resolved and
/// its templates expanded). The roots are the characters and wins of the mode and its bases,
/// every phase, scene, event and faction of the group (the engine picks them, a mode doesn't list them),
/// the options of its option settings and the invariants. From there everything the code of a used element names is used too (typed
/// names, <c>spawn</c>, <c>notify</c> with a sequence), until nothing new is found. The code of
/// the mode has a class for each of these elements and no other (<see cref="Emitter"/>), the info
/// of the mode lists the same elements (<see cref="InfoBuilder.Usage"/>).
/// </summary>
internal sealed class ModeUsage
{
    private readonly HashSet<(SymbolKind Kind, string Name)> used = [];

    private ModeUsage()
    {
    }

    /// <summary>The names of the player notifications (<c>notify character X</c>) of the used code.</summary>
    public HashSet<string> Notifications { get; } = new(StringComparer.Ordinal);

    /// <summary>The names of the chat rooms (<c>spawn_chat</c>) of the used code.</summary>
    public HashSet<string> Chats { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The calls of <c>change_role</c> in the used code that name the new role directly
    /// (<c>character X</c>), with that name.
    /// </summary>
    public List<(BoundCall Call, BoundArgument Role, string Name)> RoleChanges { get; } = [];

    /// <summary>Whether the used code calls <c>unlock_win()</c>: then each game starts locked.</summary>
    public bool UnlocksWin { get; private set; }

    /// <summary>Whether the mode uses the concrete element <paramref name="name"/> of the kind <paramref name="kind"/>.</summary>
    public bool Uses(SymbolKind kind, string name) => used.Contains((kind, name));

    /// <inheritdoc cref="Uses(SymbolKind, string)"/>
    public bool Uses(Symbol symbol) => Uses(symbol.Kind, symbol.Name.Text);

    public static ModeUsage Of(BoundProgram program, ModeSymbol mode)
    {
        var usage = new ModeUsage();
        var pending = new Queue<IEnumerable<BoundBlock>>();
        void Use(SymbolKind kind, string name)
        {
            if (program.Table(kind).TryGetValue(name, out var symbol) && !symbol.IsAbstract && usage.used.Add((kind, name)))
                pending.Enqueue(Blocks(symbol.Merged()));
        }
        var resolved = mode.Merged();
        foreach (var character in resolved.Characters)
            Use(SymbolKind.Character, character.Text);
        foreach (var win in resolved.Wins)
            Use(SymbolKind.Win, win.Text);
        // `setting(name)` of an option setting creates any of its options
        foreach (var setting in resolved.ResolveSettings(program.Diagnostics))
            foreach (var option in setting.Declaration.Options)
                Use(SymbolKind.Option, option.Text);
        foreach (var kind in new[] { SymbolKind.Phase, SymbolKind.Scene, SymbolKind.Event, SymbolKind.Faction })
            foreach (var name in program.Table(kind).Keys)
                Use(kind, name);
        // the class Invariants is always written
        pending.Enqueue(program.Invariants.Values.Select(x => x.Body));
        while (pending.Count > 0)
        {
            foreach (var node in pending.Dequeue().SelectMany(x => x.GetAll(_ => true)))
            {
                switch (node)
                {
                    case BoundTypedName x when x.Type != NameType.Mode:
                        Use(Kind(x.Type), x.Name.Text);
                        break;
                    case BoundSpawnVoting x:
                        Use(SymbolKind.Voting, x.Name.Text);
                        break;
                    case BoundSpawnSequence x:
                        Use(SymbolKind.Sequence, x.Name.Text);
                        break;
                    case BoundNotify { Sequence: { } sequence }:
                        Use(SymbolKind.Sequence, sequence.Text);
                        break;
                    case BoundNotifyCharacters x:
                        _ = usage.Notifications.Add(x.Name.Text);
                        break;
                    case BoundCall { Function: Functions.AllFunctions.ChangeRole, Values: [_, { Value: BoundTypedName { Type: NameType.Character } name } role] } x:
                        usage.RoleChanges.Add((x, role, name.Name.Text));
                        break;
                    case BoundCall { Function: Functions.AllFunctions.UnlockWin }:
                        usage.UnlocksWin = true;
                        break;
                    case BoundCall x when Functions.AllFunctions.ChatArgs.SpawnedName(x) is string chat:
                        _ = usage.Chats.Add(chat);
                        break;
                }
            }
        }
        return usage;
    }

    private static IEnumerable<BoundBlock> Blocks(Symbol symbol) => symbol switch
    {
        EventSymbol x => x.Funcs.Select(y => y.Body).Concat(x.Targets.SelectMany(y => y.Steps.Select(z => z.Body))),
        CodeSymbol x => x.Funcs.Select(y => y.Body),
        SequenceSymbol x => x.Steps.Select(y => y.Body),
        _ => [],
    };

    private static SymbolKind Kind(NameType type) => type switch
    {
        NameType.Mode => SymbolKind.Mode,
        NameType.Character => SymbolKind.Character,
        NameType.Win => SymbolKind.Win,
        NameType.Phase => SymbolKind.Phase,
        NameType.Scene => SymbolKind.Scene,
        NameType.Voting => SymbolKind.Voting,
        NameType.Sequence => SymbolKind.Sequence,
        NameType.Event => SymbolKind.Event,
        NameType.Option => SymbolKind.Option,
        NameType.Label => SymbolKind.Label,
        NameType.Faction => SymbolKind.Faction,
        _ => throw new InvalidOperationException($"Unexpected type {type}"),
    };
}
