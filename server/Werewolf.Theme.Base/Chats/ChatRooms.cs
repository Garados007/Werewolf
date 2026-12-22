using System.Collections.Immutable;

namespace Werewolf.Theme.Chats;

/// <summary>
/// The chat rooms of a game. The game logic changes them; the connections read them from their
/// own threads. Every change replaces the whole set under a lock, so a reader always sees a
/// complete state without locking. Each change tells the clients their new rooms.
/// </summary>
public sealed class ChatRooms(GameRoom game)
{
    private readonly Lock writeLock = new();
    private ImmutableSortedDictionary<long, ChatRoom> rooms = ImmutableSortedDictionary<long, ChatRoom>.Empty;
    private long lastId;

    /// <summary>
    /// All rooms, ordered by their creation.
    /// </summary>
    public IEnumerable<ChatRoom> All => Volatile.Read(ref rooms).Values;

    /// <summary>
    /// The room with this id, or <c>null</c> if it doesn't exist (any more).
    /// </summary>
    public ChatRoom? Get(ChatId id)
        => Volatile.Read(ref rooms).TryGetValue(id.Value, out var room) ? room : null;

    /// <summary>
    /// The ids of all rooms with this name, ordered by their creation.
    /// </summary>
    public IReadOnlyList<ChatId> Find(string name)
        => [.. Volatile.Read(ref rooms).Values.Where(x => x.Name == name).Select(x => x.Id)];

    /// <summary>
    /// Creates a new room with these members.
    /// </summary>
    public ChatId Spawn(string name, IEnumerable<Character> members)
    {
        ChatId id;
        lock (writeLock)
        {
            id = new ChatId(++lastId);
            var room = new ChatRoom(id, name, members.ToImmutableHashSet(), null);
            Volatile.Write(ref rooms, rooms.Add(id.Value, room));
        }
        Changed();
        return id;
    }

    /// <summary>
    /// Removes these rooms. Ids of rooms that don't exist are ignored.
    /// </summary>
    public void Remove(IEnumerable<ChatId> ids)
        => Update(ids, _ => null);

    /// <summary>
    /// Adds these characters to the rooms. Characters who are already members stay members.
    /// </summary>
    public void AddMembers(IEnumerable<ChatId> ids, IEnumerable<Character> members)
    {
        var list = members.ToArray();
        Update(ids, room => room with { Members = room.Members.ToImmutableHashSet().Union(list) });
    }

    /// <summary>
    /// Removes these characters from the rooms. Characters who aren't members are ignored.
    /// </summary>
    public void RemoveMembers(IEnumerable<ChatId> ids, IEnumerable<Character> members)
    {
        var list = members.ToArray();
        Update(ids, room => room with { Members = room.Members.ToImmutableHashSet().Except(list) });
    }

    /// <summary>
    /// The members of these rooms (each character once).
    /// </summary>
    public IReadOnlyList<Character> Members(IEnumerable<ChatId> ids)
    {
        var current = Volatile.Read(ref rooms);
        var result = new List<Character>();
        var seen = new HashSet<Character>();
        foreach (var id in ids)
            if (current.TryGetValue(id.Value, out var room))
                foreach (var member in room.Members)
                    if (seen.Add(member))
                        result.Add(member);
        return result;
    }

    /// <summary>
    /// Pins these rooms to the scene: they are removed when the game leaves the scene.
    /// </summary>
    public void Pin(IEnumerable<ChatId> ids, Scene scene)
        => Update(ids, room => room with { PinnedTo = scene });

    /// <summary>
    /// Removes the rooms that are pinned to <paramref name="scene"/>. The game calls this when it
    /// leaves the scene, before the next scene starts.
    /// </summary>
    internal void RemovePinnedTo(Scene scene)
    {
        var ids = Volatile.Read(ref rooms).Values
            .Where(x => x.PinnedTo == scene)
            .Select(x => x.Id)
            .ToArray();
        if (ids.Length > 0)
            Remove(ids);
    }

    /// <summary>
    /// Removes all rooms and starts the ids again. The game calls this at its start and end.
    /// </summary>
    internal void Clear()
    {
        lock (writeLock)
        {
            Volatile.Write(ref rooms, ImmutableSortedDictionary<long, ChatRoom>.Empty);
            lastId = 0;
        }
    }

    private void Update(IEnumerable<ChatId> ids, Func<ChatRoom, ChatRoom?> change)
    {
        var changed = false;
        lock (writeLock)
        {
            var builder = rooms.ToBuilder();
            foreach (var id in ids)
            {
                if (!builder.TryGetValue(id.Value, out var room))
                    continue;
                var next = change(room);
                if (next is null)
                    _ = builder.Remove(id.Value);
                else if (next.Members.SetEquals(room.Members) && next.PinnedTo == room.PinnedTo)
                    continue;
                else
                    builder[id.Value] = next;
                changed = true;
            }
            if (changed)
                Volatile.Write(ref rooms, builder.ToImmutable());
        }
        if (changed)
            Changed();
    }

    private void Changed()
        => game.SendEvent(new Events.SendChatRooms());
}
