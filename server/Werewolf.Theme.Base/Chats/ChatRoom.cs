namespace Werewolf.Theme.Chats;

/// <summary>
/// A chat room besides the chat of the current scene. The game logic creates it and decides its
/// members. A room never changes: <see cref="ChatRooms"/> replaces it with a changed copy.
/// </summary>
/// <param name="Id">The id of the room.</param>
/// <param name="Name">The name of the room. The client shows the text of this name, and several
/// rooms can have the same name (e.g. one night room per witch).</param>
/// <param name="Members">The characters who read and write in this room, alive or dead.</param>
/// <param name="PinnedTo">The scene this room belongs to: the room is removed when the game
/// leaves this scene. <c>null</c> if the room lasts until the game ends.</param>
public sealed record ChatRoom(ChatId Id, string Name, IReadOnlySet<Character> Members, Scene? PinnedTo);
