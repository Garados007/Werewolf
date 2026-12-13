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
}
