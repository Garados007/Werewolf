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
        Labels.Changing += () => viewBeforeChange = GetView();
        Labels.Added += _ => OnOwnStateChanged();
        Labels.Removed += _ => OnOwnStateChanged();
    }

    public LabelCollection<ICharacterLabel> Labels { get; } = new();

    private bool enabled = true;
    public bool Enabled
    {
        get => enabled;
        set
        {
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
            if (effect.CanLabelBeSeen(game, this, viewer))
                yield return effect.Name;
    }

    public void SendRoleInfoChanged()
    {
        Mode.Game?.SendEvent(new Events.OnRoleInfoChanged(this));
    }

    /// <summary>
    /// What the player of this character sees of the other characters before the current change
    /// of its labels or <see cref="Enabled"/> state.
    /// </summary>
    private Dictionary<Character, (Type? role, string tags)>? viewBeforeChange;

    /// <summary>
    /// The labels or the <see cref="Enabled"/> state of this character changed. Everyone gets the
    /// new info of this character. The labels and the state can also change what the player of
    /// this character sees of the others (e.g. the labels the other enchanted players have): the
    /// player gets the info of every other character whose view changed.
    /// </summary>
    private void OnOwnStateChanged()
    {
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
    private Dictionary<Character, (Type? role, string tags)>? GetView()
    {
        if (Mode.Game is not GameRoom game || game.TryGetId(this) is not UserId id
            || !game.Users.TryGetValue(id, out var entry))
            return null;
        var view = new Dictionary<Character, (Type? role, string tags)>();
        foreach (var (otherId, otherEntry) in game.Users)
        {
            if (otherEntry.Character is not Character other || other == this)
                continue;
            view[other] = (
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
    public List<Character> Visible { get; } = [];

    public abstract Type ViewRole(GameRoom game, Character viewer);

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
                (ownRole is not null && target.Visible.Contains(ownRole)) ?
            // show real type
            target.GetType() :
            ownRole != null ?
            // let the character decide
            target.ViewRole(game, ownRole) :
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
