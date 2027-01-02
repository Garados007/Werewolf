using Werewolf.Theme.Labels;
using Werewolf.User;

namespace Werewolf.Theme;

/// <summary>
/// One player of a game: the stable handle of a user with a role. Everything that keeps a player
/// stores this handle, and the game logic works with it. The role of the player is <see
/// cref="Character"/>, read anew on every access, so a place that stores the handle always reaches
/// the current role. Two handles are equal when they name the same player.
/// </summary>
/// <remarks>
/// The members forward to the current role instance, so the logic reads and changes the role's
/// labels, state and faction through the handle. That state lives on the role instance: giving
/// the player another instance keeps only the handle, the state has to move with it.
/// </remarks>
public sealed class Player : ILabelHost<ICharacterLabel>, IEquatable<Player>
{
    private readonly GameUserEntry entry;

    /// <summary>
    /// The role instance this handle reads while a role change prepares it (its <c>func
    /// create</c> runs before the player gets it); <c>null</c> for the current role.
    /// </summary>
    private Character? prepared;

    internal Player(GameUserEntry entry)
    {
        this.entry = entry;
    }

    /// <summary>Whether a role change prepares a new role of this player right now.</summary>
    internal bool IsPreparing => prepared is not null;

    /// <summary>
    /// Until <see cref="Release"/> the handle reads <paramref name="role"/>: everything that
    /// reaches the player while the new role is prepared sees the new role.
    /// </summary>
    internal void Prepare(Character role) => prepared = role;

    /// <summary>The handle reads the role of the player again.</summary>
    internal void Release() => prepared = null;

    /// <summary>The user of this player.</summary>
    public UserId Id => entry.User.Id;

    /// <summary>The current role instance of the player.</summary>
    /// <exception cref="InvalidOperationException">The player has no role (e.g. in the lobby).</exception>
    public Character Character
        => prepared ?? entry.Character ?? throw new InvalidOperationException($"The player {Id} has no role.");

    /// <summary>Whether the player has a role right now.</summary>
    public bool HasCharacter => (prepared ?? entry.Character) is not null;

    public LabelCollection<ICharacterLabel> Labels => Character.Labels;

    public bool Enabled
    {
        get => Character.Enabled;
        set => Character.Enabled = value;
    }

    /// <inheritdoc cref="Theme.Character.RoleHidden"/>
    public bool RoleHidden
    {
        get => Character.RoleHidden;
        set => Character.RoleHidden = value;
    }

    /// <inheritdoc cref="Theme.Character.Faction"/>
    public Faction? Faction
    {
        get => Character.Faction;
        set => Character.Faction = value;
    }

    /// <inheritdoc cref="Theme.Character.Visible"/>
    public List<Player> Visible => Character.Visible;

    /// <inheritdoc cref="Theme.Character.Name"/>
    public string Name => Character.Name;

    public GameMode Mode => Character.Mode;

    /// <inheritdoc cref="Theme.Character.IsSameFaction(Theme.Character)"/>
    public bool? IsSameFaction(Player other) => Character.IsSameFaction(other.Character);

    public bool Equals(Player? other) => other is not null && ReferenceEquals(entry, other.entry);

    public override bool Equals(object? obj) => obj is Player other && Equals(other);

    public override int GetHashCode() => entry.GetHashCode();

    public static bool operator ==(Player? left, Player? right)
        => left is null ? right is null : left.Equals(right);

    public static bool operator !=(Player? left, Player? right) => !(left == right);

    /// <summary>The player of a role instance that was given to a player; <c>null</c> stays <c>null</c>.</summary>
    /// <exception cref="InvalidOperationException">The instance belongs to no player.</exception>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(character))]
    public static implicit operator Player?(Character? character)
        => character is null ? null
            : character.Player ?? throw new InvalidOperationException($"The role {character.Name} belongs to no player.");

    public override string ToString() => $"Player {Id}";
}
