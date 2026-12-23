namespace Werewolf.Theme.Chats;

/// <summary>
/// The id of a chat room. The game logic can only compare it; the number is used by the server
/// and the client to address the room. Ids are unique within one game.
/// </summary>
public readonly record struct ChatId(long Value);
