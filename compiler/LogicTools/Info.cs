namespace LogicTools;

/// <summary>
/// The info of a mode group: the names of its elements (all real modes together) and, in
/// <see cref="RealModes"/>, the elements each real mode uses.
/// </summary>
public sealed class Info
{
    public List<string> Modes { get; set; } = [];

    public List<string> PlayerNotification { get; set; } = [];

    /// <summary>The names of the chat rooms that the code creates (<c>spawn_chat</c>).</summary>
    public List<string> Chats { get; set; } = [];

    public Dictionary<string, LabelInfo> Labels { get; set; } = [];

    public List<string> Scenes { get; set; } = [];

    public List<string> Phases { get; set; } = [];

    public List<string> Characters { get; set; } = [];

    public Dictionary<string, SequenceInfo> Sequences { get; set; } = [];

    public Dictionary<string, VotingInfo> Votings { get; set; } = [];

    public List<string> Options { get; set; } = [];

    public List<string> Events { get; set; } = [];

    /// <summary>The names of the wins (the end screen shows the text of the win that ended the game).</summary>
    public List<string> Wins { get; set; } = [];

    /// <summary>
    /// The factions by name, each with the characters whose default faction it is. Empty for a
    /// group without factions.
    /// </summary>
    public Dictionary<string, FactionInfo> Factions { get; set; } = [];

    /// <summary>The number of spare cards of each character with <c>spare N;</c> (the others aren't in it).</summary>
    public Dictionary<string, int> Spares { get; set; } = [];

    /// <summary>
    /// The elements each real mode uses, by the name of the mode: what its game can reach from
    /// the mode (its characters and wins, the phases with their scenes, the events, the
    /// invariants) and what the code of these elements names, with the <c>#if</c> resolved for the
    /// mode. The generated code of the mode has a class for each of these elements and no other.
    /// Empty for a group without real modes.
    /// </summary>
    public Dictionary<string, ModeInfo> RealModes { get; set; } = [];

    /// <summary>The elements of the real mode <paramref name="mode"/>; all elements of the group if it has no entry.</summary>
    public ModeInfo ForMode(string mode)
        => RealModes.TryGetValue(mode, out var info) ? info : AllElements();

    /// <summary>All elements of the group.</summary>
    public ModeInfo AllElements()
        => new()
        {
            PlayerNotification = PlayerNotification,
            Chats = Chats,
            Labels = Labels,
            Scenes = Scenes,
            Phases = Phases,
            Characters = Characters,
            Sequences = Sequences,
            Votings = Votings,
            Options = Options,
            Events = Events,
            Wins = Wins,
            Factions = Factions,
            Spares = Spares,
        };
}

/// <summary>The elements one real mode uses (see <see cref="Info.RealModes"/>).</summary>
public sealed class ModeInfo
{
    public List<string> PlayerNotification { get; set; } = [];

    /// <summary>The names of the chat rooms that the code creates (<c>spawn_chat</c>).</summary>
    public List<string> Chats { get; set; } = [];

    public Dictionary<string, LabelInfo> Labels { get; set; } = [];

    public List<string> Scenes { get; set; } = [];

    public List<string> Phases { get; set; } = [];

    public List<string> Characters { get; set; } = [];

    public Dictionary<string, SequenceInfo> Sequences { get; set; } = [];

    public Dictionary<string, VotingInfo> Votings { get; set; } = [];

    public List<string> Options { get; set; } = [];

    public List<string> Events { get; set; } = [];

    /// <summary>The names of the wins of the mode.</summary>
    public List<string> Wins { get; set; } = [];

    /// <summary>
    /// All factions of the group (the logic may move a character into any of them), each with the
    /// characters of the mode whose default faction it is.
    /// </summary>
    public Dictionary<string, FactionInfo> Factions { get; set; } = [];

    /// <summary>The number of spare cards of each character of the mode with <c>spare N;</c>; the role editor counts them.</summary>
    public Dictionary<string, int> Spares { get; set; } = [];

    /// <summary>The settings of the mode (with those of its bases) in the order of the w5logic.</summary>
    public List<SettingInfo> Settings { get; set; } = [];
}

/// <summary>A setting of a real mode: <c>with type{restriction} name = default;</c>.</summary>
public sealed class SettingInfo
{
    public string Name { get; set; } = "";

    /// <summary><c>bool</c>, <c>int</c>, <c>string</c>, <c>option</c> or <c>character</c>.</summary>
    public string Type { get; set; } = "";

    /// <summary>A bool, an integer, a string or the name of an option; <c>null</c> for a character setting.</summary>
    public object? Default { get; set; }

    public long? Min { get; set; }

    public long? Max { get; set; }

    public List<string> Patterns { get; set; } = [];

    public List<string> Options { get; set; } = [];
}

public sealed class LabelInfo
{
    public LabelTarget Target { get; set; }
}

public sealed class SequenceInfo
{
    public List<string> Steps { get; set; } = [];
}

public sealed class VotingInfo
{
    public List<string> UsedOptions { get; set; } = [];
}

public sealed class FactionInfo
{
    /// <summary>The characters whose default faction this is (the role editor groups them).</summary>
    public List<string> Characters { get; set; } = [];
}
