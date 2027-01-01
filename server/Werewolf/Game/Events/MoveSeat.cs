using System.Text.Json.Serialization;
using Werewolf.User;

namespace Werewolf.Game.Events;

/// <summary>
/// Moves <see cref="User"/> in front of <see cref="Before"/> (<c>null</c> = to the end of the
/// seating order). Only in the lobby; the leader moves every player, a player only themself.
/// </summary>
public class MoveSeat : TaggedEvent
{
    [JsonPropertyName("user"), JsonRequired]
    public UserId User { get; set; }

    [JsonPropertyName("before")]
    public UserId? Before { get; set; }
}
