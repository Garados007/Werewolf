using System.Text.Json.Serialization;

namespace Werewolf.Game.Events;

public class SetUserConfig : TaggedEvent
{
    [JsonPropertyName("theme")]
    public string? Theme { get; set; }

    [JsonPropertyName("background")]
    public string? BackgroundImage { get; set; }

    [JsonPropertyName("language")]
    public string? Language { get; set; }
}
