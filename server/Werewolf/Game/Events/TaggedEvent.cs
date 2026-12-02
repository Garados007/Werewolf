using System.Text.Json.Serialization;
using MaxLib.WebServer.WebSocket;

namespace Werewolf.Game.Events;

/// <summary>
/// Base of all events with an optional <c>$tag</c>. A client can set the tag on a request; the
/// server copies it into the answer (<see cref="Success" /> or an error message).
/// </summary>
public abstract class TaggedEvent : EventBase
{
    /// <summary>
    /// Not part of the System.Text.Json contract: System.Text.Json rejects other properties
    /// starting with <c>$</c> after a leading <c>$type</c>. <see cref="GameWebSocketConnection" />
    /// takes <c>$tag</c> out of the received JSON and sets it here; <see cref="ServerEvent" />
    /// writes it.
    /// </summary>
    [JsonIgnore]
    public string? Tag { get; set; }
}
