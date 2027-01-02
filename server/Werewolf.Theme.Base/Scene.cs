using Werewolf.Theme.Labels;

namespace Werewolf.Theme;

public abstract class Scene : ILabelHost<ISceneLabel>
{

    public LabelCollection<ISceneLabel> Labels { get; } = new();

    public virtual string LanguageId
    {
        get
        {
            var name = GetType().FullName ?? "";
            var ind = name.LastIndexOf('.');
            return ind >= 0 ? name[(ind + 1)..] : name;
        }
    }

    /// <summary>
    /// Whether the scene belongs to the game, e.g. because a player has its role (<c>func
    /// enable</c>). The phase checks it each time it reaches the scene.
    /// </summary>
    public virtual bool IsEnabled(GameRoom game) => true;

    /// <summary>Whether the scene runs now (<c>func run_on</c>), once it belongs to the game.</summary>
    public abstract bool CanExecute(GameRoom game);

    /// <summary>
    /// The chat rule of the mode: whether this character takes part in the chat of this scene. Use
    /// <see cref="CanWrite"/> and <see cref="CanRead"/>, which add the rules for dead characters.
    /// </summary>
    public abstract bool CanMessage(GameRoom game, Player role);

    /// <summary>
    /// Whether the character can write into the chat of this scene. Dead characters can't.
    /// </summary>
    public bool CanWrite(GameRoom game, Character role)
        => role.Enabled && CanMessage(game, role);

    /// <summary>
    /// Whether the character can read the chat of this scene. Dead characters read every chat when
    /// they can see all roles (<see cref="GameRoom.DeadCanSeeAllRoles"/>). Otherwise they only read
    /// a chat that every living character can read (the day chat), not the chat of a group like the
    /// werewolves.
    /// </summary>
    public bool CanRead(GameRoom game, Character role)
        => role.Enabled
        ? CanMessage(game, role)
        : game.DeadCanSeeAllRoles
            || (CanMessage(game, role) && game.EnabledCharacters.All(x => CanMessage(game, x)));

    public virtual void Init(GameRoom game)
    {
        game.ClearVotings();
    }

    public virtual void Exit(GameRoom game) { }
}
