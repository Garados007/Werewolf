using System.Text.Json.Serialization;

namespace Werewolf.Game.Events;

public class Message : TaggedEvent
{
    [JsonPropertyName("phase")]
    public string? Phase { get; set; }

    /// <summary>
    /// The chat room, or <c>null</c> for the chat of the current scene.
    /// </summary>
    [JsonPropertyName("room")]
    public long? Room { get; set; }

    [JsonPropertyName("message"), JsonRequired]
    public string Content { get; set; } = "";
}
