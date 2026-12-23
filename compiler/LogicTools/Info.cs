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
