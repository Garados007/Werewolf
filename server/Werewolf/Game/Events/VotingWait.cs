using System.Text.Json.Serialization;

namespace Werewolf.Game.Events;

public class VotingWait : TaggedEvent
{
    [JsonPropertyName("vid"), JsonRequired, JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public ulong VotingId { get; set; }
}
