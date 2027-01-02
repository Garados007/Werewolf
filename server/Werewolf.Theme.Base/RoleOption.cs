namespace Werewolf.Theme;

/// <summary>
/// A vote option that offers a role, e.g. a spare card: the players see the role card. Its id
/// <c>#role</c> can't be the name of an option of the logic; the variable <c>role</c> is the name
/// of the role in the mode.
/// </summary>
public class RoleOption(GameRoom game, Type role)
    : VoteOption("#role", ("role", game.Theme?.GetCharacterName(role) ?? role.Name))
{
    public Type Role { get; } = role;
}
