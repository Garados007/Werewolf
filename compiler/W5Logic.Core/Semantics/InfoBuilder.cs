using LogicTools;
using W5Logic.Binding;

namespace W5Logic;

/// <summary>
/// The info of the sources: the names of the elements, the used options, ... (sorted). Only the
/// elements with code: abstract elements are no part of a game, they need no texts.
/// </summary>
internal static class InfoBuilder
{
    private static IEnumerable<KeyValuePair<string, T>> Concrete<T>(Dictionary<string, T> dict)
        where T : Symbol
        => dict.Where(x => !x.Value.IsAbstract).Select(x => new KeyValuePair<string, T>(x.Key, x.Value.Merged()));

    private static IEnumerable<string> Names<T>(Dictionary<string, T> dict)
        where T : Symbol
        => Concrete(dict).Select(x => x.Key).Order(StringComparer.Ordinal);

    public static Info Build(BoundProgram program)
    {
        static IEnumerable<string> SearchForUsedOptions(BoundBlock block)
        {
            return block
                .GetAll(x => x is BoundTypedName)
                .Cast<BoundTypedName>()
                .Where(x => x.Type == NameType.Option)
                .Select(x => x.Name.Text)
                .Distinct();
        }
        return new Info
        {
            Modes = { Names(program.Modes) },
            Phases = { Names(program.Phases) },
            Scenes = { Names(program.Scenes) },
            Labels =
            {
                Concrete(program.Labels)
                    .Select(x => (x.Key, new LogicTools.LabelInfo { Target = x.Value.Target }))
                    .OrderBy(x => x.Key, StringComparer.Ordinal)
            },
            Characters = { Names(program.Characters) },
            Votings =
            {
                Concrete(program.Votings).Select(x =>
                    (x.Key, new VotingInfo
                    {
                        UsedOptions =
                        {
                            x.Value.Funcs.Select(x => x.Body)
                            .SelectMany(x => SearchForUsedOptions(x))
                            .Distinct()
                            .Order(StringComparer.Ordinal)
                        }
                    })
                ).OrderBy(x => x.Key, StringComparer.Ordinal)
            },
            Options = { Names(program.Options) },
            Sequences =
            {
                // auto steps and sequences with only auto steps are never shown, they need no texts
                Concrete(program.Sequences)
                .Where(x => x.Value.Steps.Count == 0 || x.Value.Steps.Any(y => !y.IsAuto))
                .Select(x =>
                    (x.Key, new SequenceInfo
                    {
                        Steps = { x.Value.Steps.Where(y => !y.IsAuto).Select(y => y.Name.Text).Order(StringComparer.Ordinal) }
                    })
                )
                .OrderBy(x => x.Key, StringComparer.Ordinal)
            },
            Events = { Names(program.Events) },
            PlayerNotification =
            {
                new List<BoundBlock>
                {
                    program.Phases.SelectMany(x => x.Value.Funcs.Select(y => y.Body)),
                    program.Scenes.SelectMany(x => x.Value.Funcs.Select(y => y.Body)),
                    program.Labels.SelectMany(x => x.Value.Funcs.Select(y => y.Body)),
                    program.Characters.SelectMany(x => x.Value.Funcs.Select(y => y.Body)),
                    program.Votings.SelectMany(x => x.Value.Funcs.Select(y => y.Body)),
                    program.Wins.SelectMany(x => x.Value.Funcs.Select(y => y.Body)),
                    program.Sequences.SelectMany(x => x.Value.Steps.Select(y => y.Body)),
                    program.Events.SelectMany(x => x.Value.Funcs.Select(y => y.Body)),
                    program.Events.SelectMany(x => x.Value.Targets.SelectMany(y => y.Steps.Select(z => z.Body))),
                }
                .SelectMany(x => x.GetAll(y => y is BoundNotifyCharacters))
                .Cast<BoundNotifyCharacters>()
                .Select(x => x.Name.Text)
                .Distinct()
                .Order(StringComparer.Ordinal)
            }
        };
    }

    /// <summary>
    /// The info of all real modes together: the names of every list, the used options of a
    /// voting and the notifications of all modes (their programs differ only in the code that an
    /// <c>#if</c> chose).
    /// </summary>
    public static Info Union(IReadOnlyList<Info> infos)
    {
        static List<string> Names(IEnumerable<string> names)
            => [.. names.Distinct().Order(StringComparer.Ordinal)];
        static Dictionary<string, T> Table<T>(IEnumerable<KeyValuePair<string, T>> items, Func<T, T, T> merge)
        {
            var result = new SortedDictionary<string, T>(StringComparer.Ordinal);
            foreach (var (key, value) in items)
                result[key] = result.TryGetValue(key, out var old) ? merge(old, value) : value;
            return new(result, StringComparer.Ordinal);
        }
        return new Info
        {
            Modes = Names(infos.SelectMany(x => x.Modes)),
            Phases = Names(infos.SelectMany(x => x.Phases)),
            Scenes = Names(infos.SelectMany(x => x.Scenes)),
            Labels = Table(infos.SelectMany(x => x.Labels), (a, _) => a),
            Characters = Names(infos.SelectMany(x => x.Characters)),
            Votings = Table(infos.SelectMany(x => x.Votings), (a, b) => new VotingInfo
            {
                UsedOptions = Names(a.UsedOptions.Concat(b.UsedOptions)),
            }),
            Options = Names(infos.SelectMany(x => x.Options)),
            Sequences = Table(infos.SelectMany(x => x.Sequences), (a, b) => new SequenceInfo
            {
                Steps = Names(a.Steps.Concat(b.Steps)),
            }),
            Events = Names(infos.SelectMany(x => x.Events)),
            PlayerNotification = Names(infos.SelectMany(x => x.PlayerNotification)),
        };
    }

    /// <summary>
    /// The elements the real mode <paramref name="mode"/> uses, from its program
    /// (<paramref name="info"/> is <see cref="Build"/> of it): its characters and wins, every
    /// phase with its scenes and every event (the engine picks them), and what the code of the
    /// used elements names (typed names, <c>spawn</c>, <c>notify</c>), until nothing new is found.
    /// </summary>
    public static ModeInfo Usage(BoundProgram program, ModeSymbol mode, Info info)
    {
        var used = new HashSet<(SymbolKind Kind, string Name)>();
        var notifications = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<Symbol>();
        void Use(SymbolKind kind, string name)
        {
            if (program.Table(kind).TryGetValue(name, out var symbol) && !symbol.IsAbstract && used.Add((kind, name)))
                pending.Enqueue(symbol.Merged());
        }
        var resolved = mode.Merged();
        foreach (var character in resolved.Characters)
            Use(SymbolKind.Character, character.Text);
        foreach (var win in resolved.Wins)
            Use(SymbolKind.Win, win.Text);
        foreach (var kind in new[] { SymbolKind.Phase, SymbolKind.Scene, SymbolKind.Event })
            foreach (var name in program.Table(kind).Keys)
                Use(kind, name);
        while (pending.Count > 0)
        {
            var symbol = pending.Dequeue();
            foreach (var node in Blocks(symbol).SelectMany(x => x.GetAll(_ => true)))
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
                        _ = notifications.Add(x.Name.Text);
                        break;
                }
            }
        }
        bool Uses(SymbolKind kind, string name) => used.Contains((kind, name));
        return new ModeInfo
        {
            Phases = [.. info.Phases.Where(x => Uses(SymbolKind.Phase, x))],
            Scenes = [.. info.Scenes.Where(x => Uses(SymbolKind.Scene, x))],
            Labels = Filter(info.Labels, x => Uses(SymbolKind.Label, x)),
            Characters = [.. info.Characters.Where(x => Uses(SymbolKind.Character, x))],
            Votings = Filter(info.Votings, x => Uses(SymbolKind.Voting, x)),
            Options = [.. info.Options.Where(x => Uses(SymbolKind.Option, x))],
            Sequences = Filter(info.Sequences, x => Uses(SymbolKind.Sequence, x)),
            Events = [.. info.Events.Where(x => Uses(SymbolKind.Event, x))],
            PlayerNotification = [.. info.PlayerNotification.Where(notifications.Contains)],
        };
    }

    private static Dictionary<string, T> Filter<T>(Dictionary<string, T> dict, Func<string, bool> keep)
        => dict.Where(x => keep(x.Key)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);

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
        _ => throw new InvalidOperationException($"Unexpected type {type}"),
    };
}
