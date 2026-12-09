using LogicTools;
using W5Logic.Binding;

namespace W5Logic;

/// <summary>The info of the sources: the names of the elements, the used options, ... (sorted).</summary>
internal static class InfoBuilder
{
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
            Modes = { program.Modes.Keys.Order(StringComparer.Ordinal) },
            Phases = { program.Phases.Keys.Order(StringComparer.Ordinal) },
            Scenes = { program.Scenes.Keys.Order(StringComparer.Ordinal) },
            Labels =
            {
                program.Labels
                    .Select(x => (x.Key, new LogicTools.LabelInfo { Target = x.Value.Target }))
                    .OrderBy(x => x.Key, StringComparer.Ordinal)
            },
            Characters = { program.Characters.Keys.Order(StringComparer.Ordinal) },
            Votings =
            {
                program.Votings.Select(x =>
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
            Options = { program.Options.Keys.Order(StringComparer.Ordinal) },
            Sequences =
            {
                // auto steps and sequences with only auto steps are never shown, they need no texts
                program.Sequences
                .Where(x => x.Value.Steps.Count == 0 || x.Value.Steps.Any(y => !y.IsAuto))
                .Select(x =>
                    (x.Key, new SequenceInfo
                    {
                        Steps = { x.Value.Steps.Where(y => !y.IsAuto).Select(y => y.Name.Text).Order(StringComparer.Ordinal) }
                    })
                )
                .OrderBy(x => x.Key, StringComparer.Ordinal)
            },
            Events = { program.Events.Keys.Order(StringComparer.Ordinal) },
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
