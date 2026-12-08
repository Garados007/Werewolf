using System;
using System.Collections.Generic;
using Werewolf.Theme;

namespace Test.Tools;

/// <summary>
/// The room options of the tests and their defaults, shared by
/// <see cref="Runner{TMode}.DefaultConfig"/> and the scenario tests (where they are set by their
/// YAML name in <c>setup.config</c>).
/// </summary>
public static class RoomOptions
{
    public static IReadOnlyDictionary<string, (bool Default, Action<GameRoom, bool> Set)> Options { get; }
        = new Dictionary<string, (bool, Action<GameRoom, bool>)>
        {
            ["leader-plays"] = (true, (g, v) => g.LeaderIsPlayer = v),
            ["dead-see-all-roles"] = (true, (g, v) => g.DeadCanSeeAllRoles = v),
            ["all-see-role-of-dead"] = (false, (g, v) => g.AllCanSeeRoleOfDead = v),
            ["auto-finish-votings"] = (false, (g, v) => g.AutoFinishVotings = v),
            ["voting-timeouts"] = (true, (g, v) => g.UseVotingTimeouts = v),
            ["auto-finish-rounds"] = (true, (g, v) => g.AutoFinishRounds = v),
        };

    /// <summary>
    /// Set every option to its default; votings always start at once (no leader in the tests
    /// starts them).
    /// </summary>
    public static void ApplyDefaults(GameRoom game)
    {
        foreach (var (_, (value, set)) in Options)
            set(game, value);
        game.AutostartVotings = true;
    }
}
