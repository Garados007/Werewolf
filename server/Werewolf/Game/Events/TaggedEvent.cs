using System.Text.Json.Serialization;
using MaxLib.WebServer.WebSocket;

namespace Werewolf.Game.Events;

/// <summary>
/// Base of all events with an optional <c>_tag</c>. A client can set the tag on a request; the
/// server copies it into the answer (<see cref="Success" /> or an error message).
/// </summary>
public abstract class TaggedEvent : EventBase
{
    /// <summary>
    /// The request id of the client. Not <c>$tag</c>: System.Text.Json treats every property
    /// starting with <c>$</c> as metadata when <c>$type</c> comes first and rejects it.
    /// </summary>
    [JsonPropertyName("_tag")]
    public string? Tag { get; set; }
}
