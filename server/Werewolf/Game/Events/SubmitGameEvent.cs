using System.Text.Json;
using MaxLib.WebServer.WebSocket;
using Werewolf.Theme;
using Werewolf.User;

namespace Werewolf.Game.Events;

/// <summary>
/// Wraps a <see cref="GameEvent" /> of the game logic. The game event writes the complete JSON
/// object (including <c>$type</c>) for the receiving user.
/// </summary>
public sealed class SubmitGameEvents(GameEvent gameEvent, GameRoom room, UserInfo user) : EventBase, IRawJsonEvent
{
    public GameEvent GameEvent { get; } = gameEvent;

    public GameRoom Room { get; } = room;

    public UserInfo User { get; } = user;

    public void WriteJson(Utf8JsonWriter writer)
    {
        GameEvent.Write(writer, Room, User);
    }
}
