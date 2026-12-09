namespace W5Logic.Ast;

/// <summary>The elements of one source file (filled by <see cref="SyntaxMapper"/>).</summary>
internal sealed class File(string source)
{
    public List<ModeNode> Modes { get; } = [];
    public List<PhaseNode> Phases { get; } = [];
    public List<SceneNode> Scenes { get; } = [];
    public List<LabelNode> Labels { get; } = [];
    public List<CharacterNode> Characters { get; } = [];
    public List<VotingNode> Votings { get; } = [];
    public List<OptionNode> Options { get; } = [];
    public List<WinNode> Wins { get; } = [];
    public List<SequenceNode> Sequences { get; } = [];
    public List<EventNode> Events { get; } = [];

    /// <summary>The path of the source file.</summary>
    public string Source { get; } = source;
}
