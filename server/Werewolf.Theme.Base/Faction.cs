namespace Werewolf.Theme;

/// <summary>
/// A side of the game (the <c>faction</c> elements of the logic). Each faction has one instance;
/// two factions are equal if they have the same name.
/// </summary>
public abstract class Faction : IEquatable<Faction>
{
    /// <summary>The name of the faction in the logic, e.g. <c>Village</c>.</summary>
    public abstract string Name { get; }

    public bool Equals(Faction? other)
        => other is not null && Name == other.Name;

    public override bool Equals(object? obj)
        => Equals(obj as Faction);

    public override int GetHashCode()
        => Name.GetHashCode(StringComparison.Ordinal);

    public override string ToString() => Name;

    public static bool operator ==(Faction? left, Faction? right)
        => left is null ? right is null : left.Equals(right);

    public static bool operator !=(Faction? left, Faction? right)
        => !(left == right);
}
