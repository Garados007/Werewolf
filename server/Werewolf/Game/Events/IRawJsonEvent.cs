using System.Text.Json;

namespace Werewolf.Game.Events;

/// <summary>
/// An event that the server sends with a hand-written JSON body. MaxLib.WebServer 5 serializes
/// <see cref="MaxLib.WebServer.WebSocket.EventBase" /> with System.Text.Json; these events keep
/// their exact wire format instead and are sent as raw text frames by
/// <see cref="GameWebSocketConnection" />.
/// </summary>
public interface IRawJsonEvent
{
    /// <summary>
    /// Write the complete event object, including <c>$type</c>.
    /// </summary>
    void WriteJson(Utf8JsonWriter writer);
}
