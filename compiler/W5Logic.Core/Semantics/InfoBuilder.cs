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
        // the options a player can choose: an option compared with `==`/`!=` is no choice
        static IEnumerable<string> SearchForUsedOptions(BoundBlock block)
        {
            var compared = new HashSet<BoundTypedName>(block
                .GetAll(x => x is BoundComparison)
                .Cast<BoundComparison>()
                .SelectMany(x => new[] { x.Left, x.Right })
                .OfType<BoundTypedName>());
            return block
                .GetAll(x => x is BoundTypedName)
                .Cast<BoundTypedName>()
                .Where(x => x.Type == NameType.Option && !compared.Contains(x))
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
                        // only the options a player can choose need a text
                        UsedOptions =
                        {
                            x.Value.Funcs.Where(x => x.Name.Text == "voting_option").Select(x => x.Body)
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
            Wins = { Names(program.Wins) },
            PlayerNotification =
            {
                AllBodies(program)
                .SelectMany(x => x.GetAll(y => y is BoundNotifyCharacters))
                .Cast<BoundNotifyCharacters>()
                .Select(x => x.Name.Text)
                .Distinct()
                .Order(StringComparer.Ordinal)
            },
            Chats =
            {
                AllBodies(program)
                .SelectMany(x => x.GetAll(y => Functions.AllFunctions.ChatArgs.SpawnedName(y) is not null))
                .Select(x => Functions.AllFunctions.ChatArgs.SpawnedName(x)!)
                .Distinct()
                .Order(StringComparer.Ordinal)
            },
            Factions =
            {
                program.Factions.Keys.Order(StringComparer.Ordinal).Select(name => (name, new FactionInfo
                {
                    Characters =
                    {
                        Concrete(program.Characters)
                            .Where(x => x.Value.Faction?.Text == name)
                            .Select(x => x.Key)
                            .Order(StringComparer.Ordinal)
                    },
                }))
            },
            Spares =
            {
                Concrete(program.Characters)
                    .Where(x => x.Value.Merged().Spare is > 0)
                    .OrderBy(x => x.Key, StringComparer.Ordinal)
                    .Select(x => (x.Key, x.Value.Merged().Spare!.Value))
            },
        };
    }

    /// <summary>The code of every element of the program.</summary>
    private static List<BoundBlock> AllBodies(BoundProgram program)
        => new List<BoundBlock>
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
        };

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
            Wins = Names(infos.SelectMany(x => x.Wins)),
            PlayerNotification = Names(infos.SelectMany(x => x.PlayerNotification)),
            Chats = Names(infos.SelectMany(x => x.Chats)),
            Factions = Table(infos.SelectMany(x => x.Factions), (a, b) => new FactionInfo
            {
                Characters = Names(a.Characters.Concat(b.Characters)),
            }),
            Spares = Table(infos.SelectMany(x => x.Spares), (a, _) => a),
        };
    }

    /// <summary>
    /// The elements of <paramref name="info"/> (<see cref="Build"/> of the program of a real
    /// mode) that the mode uses (<paramref name="usage"/>).
    /// </summary>
    public static ModeInfo Usage(ModeUsage usage, Info info, ModeSymbol mode)
        => new()
        {
            Settings = [.. mode.Merged().EffectiveSettings.Select(x => new SettingInfo
            {
                Name = x.Name,
                Type = x.Declaration.KindName!.Text,
                Default = x.Default?.Value is Identifier option ? option.Text : x.Default?.Value,
                Min = x.Declaration.Min,
                Max = x.Declaration.Max,
                Patterns = [.. x.Declaration.Patterns],
                Options = [.. x.Declaration.Options.Select(y => y.Text)],
            })],
            Phases = [.. info.Phases.Where(x => usage.Uses(SymbolKind.Phase, x))],
            Scenes = [.. info.Scenes.Where(x => usage.Uses(SymbolKind.Scene, x))],
            Labels = Filter(info.Labels, x => usage.Uses(SymbolKind.Label, x)),
            Characters = [.. info.Characters.Where(x => usage.Uses(SymbolKind.Character, x))],
            Votings = Filter(info.Votings, x => usage.Uses(SymbolKind.Voting, x)),
            Options = [.. info.Options.Where(x => usage.Uses(SymbolKind.Option, x))],
            Sequences = Filter(info.Sequences, x => usage.Uses(SymbolKind.Sequence, x)),
            Events = [.. info.Events.Where(x => usage.Uses(SymbolKind.Event, x))],
            Wins = [.. info.Wins.Where(x => usage.Uses(SymbolKind.Win, x))],
            PlayerNotification = [.. info.PlayerNotification.Where(usage.Notifications.Contains)],
            Chats = [.. info.Chats.Where(usage.Chats.Contains)],
            Factions = info.Factions.ToDictionary(x => x.Key, x => new FactionInfo
            {
                Characters = [.. x.Value.Characters.Where(y => usage.Uses(SymbolKind.Character, y))],
            }, StringComparer.Ordinal),
            Spares = Filter(info.Spares, x => usage.Uses(SymbolKind.Character, x)),
        };

    private static Dictionary<string, T> Filter<T>(Dictionary<string, T> dict, Func<string, bool> keep)
        => dict.Where(x => keep(x.Key)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
}
