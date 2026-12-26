using System.Text.Json.Serialization;
using Werewolf.User;

namespace Werewolf.Game.Events;

public class SetGameConfig : TaggedEvent
{
    [JsonPropertyName("leader")]
    public UserId? Leader { get; set; }

    [JsonPropertyName("config")]
    public Dictionary<string, int>? RoleConfig { get; set; }

    [JsonPropertyName("leader-is-player")]
    public bool? LeaderIsPlayer { get; set; }

    [JsonPropertyName("dead-can-see-all-roles")]
    public bool? DeadCanSeeAllRoles { get; set; }

    [JsonPropertyName("all-can-see-role-of-dead")]
    public bool? AllCanSeeRoleOfDead { get; set; }

    [JsonPropertyName("autostart-votings")]
    public bool? AutostartVotings { get; set; }

    [JsonPropertyName("autofinish-votings")]
    public bool? AutoFinishVotings { get; set; }

    [JsonPropertyName("voting-timeout")]
    public bool? UseVotingTimeouts { get; set; }

    [JsonPropertyName("autofinish-rounds")]
    public bool? AutoFinishRounds { get; set; }

    [JsonPropertyName("theme-impl")]
    public string? Theme { get; set; }

    [JsonPropertyName("theme-lang")]
    public string? ThemeLang { get; set; }

    /// <summary>
    /// New values of mode settings: name → value (see <see cref="Theme.ModeSetting"/>). With a
    /// new mode in the same message they are settings of that mode.
    /// </summary>
    [JsonPropertyName("settings")]
    public Dictionary<string, System.Text.Json.JsonElement>? Settings { get; set; }
}
