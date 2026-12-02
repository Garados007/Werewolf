using System.Text.Json.Serialization;

namespace Werewolf.Game.Events;

public class Vote : TaggedEvent
{
    [JsonPropertyName("vid"), JsonRequired, JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public ulong VotingId { get; set; }

    [JsonPropertyName("id"), JsonRequired, JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int EntryId { get; set; }
}
