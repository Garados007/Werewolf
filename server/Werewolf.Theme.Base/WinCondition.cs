using System.Diagnostics.CodeAnalysis;

namespace Werewolf.Theme;

public delegate bool WinConditionCheck(GameRoom game, [NotNullWhen(true)] out ReadOnlyMemory<Character>? winner);

public class WinCondition
{
    /// <summary>
    /// The name of the engine's own win: only one faction is left. A name of the logic can't start
    /// with <c>@</c>.
    /// </summary>
    public const string OnlyOneFactionId = "@OnlyOneFaction";

    /// <summary>
    /// Checks the win conditions of the mode in their order, then the engine's own one (not in a
    /// mode with factions: there all wins come from the mode). <paramref name="id"/> is the name
    /// of the win that matched.
    /// </summary>
    public bool Check(GameRoom game, [NotNullWhen(true)] out ReadOnlyMemory<Character>? winner, [NotNullWhen(true)] out string? id)
    {
        // first execute the theme win conditions. These are expected to return faster
        if (game.Theme != null)
            foreach (var (conditionId, condition) in game.Theme.GetWinConditions())
                if (condition(game, out winner))
                {
                    id = conditionId;
                    return true;
                }
        // second execute our win conditions
        if (game.Theme?.HasFactions != true && OnlyOneFaction(game, out winner))
        {
            id = OnlyOneFactionId;
            return true;
        }
        // no win condition matches
        winner = null;
        id = null;
        return false;
    }

    private static bool OnlyOneFaction(GameRoom game, [NotNullWhen(true)] out ReadOnlyMemory<Character>? winner)
    {
        static bool IsSameFaction(Character role1, Character role2)
        {
            var check = role1.IsSameFaction(role2);
            if (check == null)
                check = role2.IsSameFaction(role1);
            return check ?? false;
        }

        Span<Character> player = game.EnabledCharacters.ToArray();
        for (int i = 0; i < player.Length; ++i)
            for (int j = i + 1; j < player.Length; ++j)
                if (!IsSameFaction(player[i], player[j]))
                {
                    winner = null;
                    return false;
                }

        // game is finished, now get all players that won
        var list = new List<Character>(player.ToArray());
        if (list.Count == 0)
        {
            winner = list.ToArray();
            return true;
        }
        foreach (var role in game.Users.Select(x => x.Value.Character))
            if (role != null && !role.Enabled)
            {
                // check if has same faction with all players
                for (int i = 0; i < player.Length; ++i)
                    if (!IsSameFaction(role, player[i]))
                        // skip current loop and check next one. this goto is faster than the
                        // boolean checks
                        goto continue_next;
                list.Add(role);
            continue_next:;
            }
        winner = list.ToArray();
        return true;
    }
}
