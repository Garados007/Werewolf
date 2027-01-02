namespace Werewolf.Theme.Labels;

/// <summary>
/// A label that holds the state of a role (<c>role_bound;</c> in the logic), e.g. a potion of the
/// witch. It stays with the role instance when the player changes the role; all other labels move
/// to the new role. Its detach hook doesn't run then: the old instance keeps the label, and nobody
/// plays that instance any more.
/// </summary>
public interface IRoleBoundLabel : ICharacterLabel
{
}
