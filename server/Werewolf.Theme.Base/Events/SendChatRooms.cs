using System.Text.Json;
using Werewolf.User;

namespace Werewolf.Theme.Events;

/// <summary>
/// Tells every user which chats they can read and write: the chat of the current scene and the
/// chat rooms. Each user gets only the rooms they can read, with the users who write there: the
/// members and the game master who doesn't play.
/// </summary>
public sealed class SendChatRooms : GameEvent
{
    public override bool CanSendTo(GameRoom game, UserInfo user)
        => true;

    public override void WriteContent(Utf8JsonWriter writer, GameRoom game, UserInfo user)
    {
        writer.WriteStartObject("chats");
        writer.WriteStartObject("scene");
        writer.WriteBoolean("can-read", game.CanReadChat(user.Id, null));
        writer.WriteBoolean("can-write", game.CanWriteChat(user.Id, null));
        writer.WriteEndObject(); // scene
        writer.WriteStartArray("rooms");
        foreach (var room in game.ChatRooms.All)
        {
            if (!game.CanReadChat(user.Id, room.Id))
                continue;
            writer.WriteStartObject();
            writer.WriteNumber("id", room.Id.Value);
            writer.WriteString("name", room.Name);
            writer.WriteBoolean("can-write", game.CanWriteChat(user.Id, room.Id));
            writer.WriteStartArray("members");
            foreach (var (id, entry) in game.Users)
                if (game.IsGameMasterWithoutCharacter(id)
                    || (entry.Character is Character character && room.Members.Contains(character)))
                    writer.WriteStringValue(id.ToString());
            writer.WriteEndArray(); // members
            writer.WriteEndObject();
        }
        writer.WriteEndArray(); // rooms
        writer.WriteEndObject(); // chats
    }
}
