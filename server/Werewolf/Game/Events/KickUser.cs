using System.Text.Json.Serialization;
using Werewolf.User;

namespace Werewolf.Game.Events;

public class KickUser : TaggedEvent
{
    [JsonPropertyName("user"), JsonRequired]
    public UserId User { get; set; }
}
