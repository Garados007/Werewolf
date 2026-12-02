using System.Text.Json.Serialization;

namespace Werewolf.Game.Events;

public class Message : TaggedEvent
{
    [JsonPropertyName("phase")]
    public string? Phase { get; set; }

    [JsonPropertyName("message"), JsonRequired]
    public string Content { get; set; } = "";
}
