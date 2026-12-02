using System.Text.Json.Serialization;

namespace Werewolf.Game.Events;

public class VotingFinish : TaggedEvent
{
    [JsonPropertyName("vid"), JsonRequired, JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public ulong VotingId { get; set; }
}
