namespace Werewolf.Theme;

/// <summary>A vote option that names a player.</summary>
public class CharacterOption(GameRoom game, Player player)
    : VoteOption("character", ("name", GetName(game, player)))
{
    public Player Player { get; } = player;

    private static string GetName(GameRoom game, Player player)
    {
        var id = game.TryGetId(player);
        return id == null
            ? $"<@unknown>"
            : !game.Users.TryGetValue(id.Value, out var profile)
            ? $"<@{id.Value}>"
            : profile.User.Config.Username;
    }
}
