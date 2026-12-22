using Werewolf.User;
using System.Text.Json;
using Werewolf.Theme.Chats;

namespace Werewolf.Theme.Events;

/// <summary>
/// A chat message of a user, either in the chat of the current scene or in a chat room.
/// </summary>
/// <param name="sender">The user who wrote the message.</param>
/// <param name="phase">The scene the sender was in. A message to the chat of the scene only
/// reaches the others while this scene runs; for a room it is only shown.</param>
/// <param name="message">The text.</param>
/// <param name="canSend">Whether the sender was allowed to write it. A refused message only goes
/// back to the sender.</param>
/// <param name="room">The chat room, or <c>null</c> for the chat of the scene.</param>
public class ChatEvent(UserId sender, string? phase, string message, bool canSend, ChatId? room = null) : GameEvent
{
    public UserId Sender { get; } = sender;

    public string? Phase { get; } = phase;

    public string Message { get; } = message;

    public bool CanSend { get; } = canSend;

    public ChatId? Room { get; } = room;

    public override bool CanSendTo(GameRoom game, UserInfo user)
    {
        if (user.Id == Sender)
            return true;
        if (!CanSend)
            return false;
        if (Room is null && game.Phase?.CurrentScene?.LanguageId != Phase)
            return false;
        return game.CanReadChat(user.Id, Room);
    }

    public override void WriteContent(Utf8JsonWriter writer, GameRoom game, UserInfo user)
    {
        writer.WriteString("sender", Sender);
        writer.WriteString("phase", Phase);
        writer.WriteString("message", Message);
        writer.WriteBoolean("can-send", CanSend);
        if (Room is ChatId room)
            writer.WriteNumber("room", room.Value);
        else
            writer.WriteNull("room");
    }
}
