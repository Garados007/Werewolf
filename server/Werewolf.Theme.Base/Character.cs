using Werewolf.User;
using Werewolf.Theme.Labels;

namespace Werewolf.Theme;

/// <summary>
/// The basic role every game user has. Any special state is encoded in this role.
/// </summary>
public abstract class Character : ILabelHost<ICharacterLabel>
{
    public Character(GameMode mode)
    {
        Mode = mode;
        Labels.Changing += () =>
        {
            if (!Preparing)
                viewBeforeChange = GetView();
        };
        Labels.Added += _ => OnOwnStateChanged();
        Labels.Removed += _ => OnOwnStateChanged();
    }

    public LabelCollection<ICharacterLabel> Labels { get; } = new();

    /// <summary>The player this role instance was given to; <c>null</c> before.</summary>
    public Player? Player { get; internal set; }

    /// <summary>
    /// The spare cards of this role instance (<c>spare N;</c>), chosen at the deal. They stay with
    /// the instance: a player who gets another role has none.
    /// </summary>
    public IReadOnlyList<Type> Spares { get; set; } = [];

    /// <summary>
    /// Chooses the spare cards at the deal (<c>func select_spares</c>): the deal takes the first
    /// ones of the result that are in <paramref name="pool"/>, the cards nobody has, shuffled.
    /// <c>null</c> takes random ones.
    /// </summary>
    public virtual IEnumerable<Type>? SelectSpares(GameRoom game, IReadOnlyList<Type> pool) => null;

    /// <summary>
    /// Whether a role change prepares this instance: it sends no events until the player has it.
    /// </summary>
    internal bool Preparing { get; private set; }

    /// <summary>
    /// Prepares this new instance to replace <paramref name="old"/>: the state that belongs to the
    /// player (<see cref="Enabled"/>, <see cref="RoleHidden"/>) and the labels that aren't role
    /// bound come along, without their attach hooks. The old instance keeps everything.
    /// </summary>
    internal void PrepareFrom(Character old, Player prepared)
    {
        Preparing = true;
        Player = prepared;
        enabled = old.enabled;
        roleHidden = old.roleHidden;
        foreach (var label in old.Labels)
            if (label is not IRoleBoundLabel)
                _ = Labels.Add(label);
    }

    /// <summary>The player has this instance now.</summary>
    internal void EndPrepare()
    {
        Preparing = false;
        viewBeforeChange = null;
    }

    private bool enabled = true;
    public bool Enabled
    {
        get => enabled;
        set
        {
            if (Preparing)
            {
                enabled = value;
                return;
            }
            viewBeforeChange = GetView();
            enabled = value;
            OnOwnStateChanged();
            // a dead player writes into fewer chats
            Mode.Game?.SendEvent(new Events.SendChatRooms());
        }
    }

    private bool roleHidden;

    /// <summary>
    /// Whether the role stays hidden when the character is disabled: the room option
    /// <see cref="GameRoom.AllCanSeeRoleOfDead"/> skips it. The player, disabled players who may
    /// see all roles, the game master who doesn't play and the views of the logic still see it,
    /// and everyone at the game end.
    /// </summary>
    public bool RoleHidden
    {
        get => roleHidden;
        set
        {
            if (roleHidden == value)
                return;
            roleHidden = value;
            if (!Preparing)
                SendRoleInfoChanged();
        }
    }

    /// <summary>
    /// Get a list of special tags that are defined for this role.
    /// </summary>
    /// <param name="game">The current game</param>
    /// <param name="viewer">The viewer of this role. null for a guest without a character</param>
    /// <returns>a list of defined tags</returns>
    public virtual IEnumerable<string> GetTags(GameRoom game, Character? viewer)
    {
        foreach (var effect in Labels.GetEffects())
            if (effect.CanLabelBeSeen(game, Player!, viewer?.Player))
                yield return effect.Name;
    }

    public void SendRoleInfoChanged()
    {
        if (Player is { } player)
            Mode.Game?.SendEvent(new Events.OnRoleInfoChanged(player));
    }

    /// <summary>
    /// What the player of this character sees of the other characters before the current change
    /// of its labels or <see cref="Enabled"/> state.
    /// </summary>
    private Dictionary<Player, (Type? role, string tags)>? viewBeforeChange;

    /// <summary>
    /// The labels or the <see cref="Enabled"/> state of this character changed. Everyone gets the
    /// new info of this character. The labels and the state can also change what the player of
    /// this character sees of the others (e.g. the labels the other enchanted players have): the
    /// player gets the info of every other character whose view changed.
    /// </summary>
    private void OnOwnStateChanged()
    {
        if (Preparing)
            return;
        SendRoleInfoChanged();
        var before = viewBeforeChange;
        var after = GetView();
        viewBeforeChange = after;
        if (after is null || Mode.Game is not GameRoom game || game.TryGetId(this) is not UserId id)
            return;
        foreach (var (other, seen) in after)
            if (before is null || !before.TryGetValue(other, out var old) || old != seen)
                game.SendEvent(new Events.OnRoleInfoChanged(other, target: id));
    }

    /// <summary>
    /// Gets the role and the tags the player of this character sees of every other character, or
    /// <c>null</c> if this character has no player in a game.
    /// </summary>
    private Dictionary<Player, (Type? role, string tags)>? GetView()
    {
        if (Mode.Game is not GameRoom game || game.TryGetId(this) is not UserId id
            || !game.Users.TryGetValue(id, out var entry))
            return null;
        var view = new Dictionary<Player, (Type? role, string tags)>();
        foreach (var (otherId, otherEntry) in game.Users)
        {
            if (otherEntry.Character is not Character other || other == this)
                continue;
            view[otherEntry.Player] = (
                GetSeenRole(game, null, entry.User, otherId, other),
                string.Join('\n', GetSeenTags(game, entry.User, this, other))
            );
        }
        return view;
    }

    public GameMode Mode { get; }

    /// <summary>
    /// The current faction of the character; <c>null</c> in a mode without factions. A character
    /// starts with the default faction of its role, and the logic may change it.
    /// </summary>
    public Faction? Faction { get; set; }

    /// <summary>
    /// Whether both characters are in the same faction; <c>null</c> if one of them has none (a mode
    /// without factions).
    /// </summary>
    public virtual bool? IsSameFaction(Character other)
        => Faction is null || other.Faction is null ? null : Faction == other.Faction;

    /// <summary>
    /// List of all character that can see the true identity of this character regardless of the
    /// usual rules.
    /// </summary>
    public List<Player> Visible { get; } = [];

    public abstract Type ViewRole(GameRoom game, Player viewer);

    public abstract string Name { get; }

    public static Type? GetSeenRole(GameRoom game, uint? round, UserInfo user, UserId targetId, Character target)
    {
        var ownRole = game.TryGetRole(user.Id);
        return  // viewer is gm without a character
                (game.Leader == user.Id && !game.LeaderIsPlayer) ||
                // viewer is the character itself
                targetId == user.Id ||
                // the game is over
                round == game.ExecutionRound ||
                // target is disabled and it is allowed to see details, unless the logic hides it
                (game.AllCanSeeRoleOfDead && !target.Enabled && !target.RoleHidden) ||
                // viewer is disabled and is allowed to see details
                (ownRole != null && game.DeadCanSeeAllRoles && !ownRole.Enabled) ||
                // viewer was explicitely whitelisted to see this character
                (ownRole is not null && target.Visible.Contains(ownRole.Player!)) ?
            // show real type
            target.GetType() :
            ownRole != null ?
            // let the character decide
            target.ViewRole(game, ownRole.Player!) :
            // viewer is a guest
            null;
    }

    public static IEnumerable<string> GetSeenTags(GameRoom game, UserInfo user, Character? viewer, Character target)
    {
        // the game master who doesn't play sees every label, and so does a dead player who may
        // see all roles; the game logic isn't asked for them
        if ((game.Leader == user.Id && !game.LeaderIsPlayer) ||
            (viewer != null && game.DeadCanSeeAllRoles && !viewer.Enabled))
            return target.Labels.GetEffects().Select(x => x.Name);
        // the game logic decides for a player and for a guest (no character): a guest sees only
        // public labels
        return target.GetTags(game, viewer);
    }

    public virtual void Init(GameRoom game) { }
}
