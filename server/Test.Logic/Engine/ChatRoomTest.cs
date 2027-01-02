using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme;
using Werewolf.Theme.Chats;
using Werewolf.Theme.Events;
using Werewolf.User;

namespace Test.Logic.Engine;

/// <summary>
/// Chat rooms besides the chat of the scene: members read and write their room, alive or dead;
/// the game master who doesn't play reads and writes every room; a dead player who may see all
/// roles reads every room; guests read none. Rooms pinned to a scene end with it, and all rooms
/// end with the game.
/// </summary>
[TestClass]
public class ChatRoomTest
{
    private sealed record Game(
        Runner<Mode_BasicWerewolf> Runner,
        GameRoom Room,
        UserInfo Master,
        UserInfo Guest,
        Character Member,
        UserInfo MemberUser,
        Character Other,
        UserInfo OtherUser
    );

    private static async Task<Game> StartAsync(bool deadCanSeeAllRoles = false)
    {
        var runner = new Runner<Mode_BasicWerewolf>().DefaultConfig();
        var room = runner.GameRoom;
        room.LeaderIsPlayer = false;
        room.DeadCanSeeAllRoles = deadCanSeeAllRoles;
        room.BackgroundTimers = false;
        _ = runner
            .InitChars<Character_Villager>(4)
            .InitChars<Character_Werewolf>(2);
        var guest = runner.AddUser();
        await room.StartGameAsync();
        var member = room.GetCharacter<Character_Villager>(0);
        var other = room.GetCharacter<Character_Villager>(1);
        return new Game(
            runner, room, room.Users[room.Leader].User, guest,
            member, UserOf(room, member), other, UserOf(room, other)
        );
    }

    private static UserInfo UserOf(GameRoom room, Character character)
        => room.Users[room.TryGetId(character)!.Value].User;

    private static JsonElement Write(GameEvent @event, GameRoom room, UserInfo user)
    {
        using var m = new MemoryStream();
        using (var writer = new Utf8JsonWriter(m))
            @event.Write(writer, room, user);
        using var json = JsonDocument.Parse(m.ToArray());
        return json.RootElement.Clone();
    }

    [TestMethod]
    [DataRow(false, DisplayName = "dead players can't see all roles")]
    [DataRow(true, DisplayName = "dead players can see all roles")]
    public async Task WhoReadsAndWritesARoom(bool deadCanSeeAllRoles)
    {
        var game = await StartAsync(deadCanSeeAllRoles);
        var room = game.Room;
        var id = room.ChatRooms.Spawn("secret", [game.Member]);

        // members and the game master who doesn't play read and write
        IsTrue(room.CanReadChat(game.MemberUser.Id, id));
        IsTrue(room.CanWriteChat(game.MemberUser.Id, id));
        IsTrue(room.CanReadChat(game.Master.Id, id));
        IsTrue(room.CanWriteChat(game.Master.Id, id));
        // other players and guests don't
        IsFalse(room.CanReadChat(game.OtherUser.Id, id));
        IsFalse(room.CanWriteChat(game.OtherUser.Id, id));
        IsFalse(room.CanReadChat(game.Guest.Id, id));
        IsFalse(room.CanWriteChat(game.Guest.Id, id));

        // a dead member keeps the room; a dead player who may see all roles reads every room
        game.Member.Enabled = false;
        game.Other.Enabled = false;
        IsTrue(room.CanReadChat(game.MemberUser.Id, id));
        IsTrue(room.CanWriteChat(game.MemberUser.Id, id));
        AreEqual(deadCanSeeAllRoles, room.CanReadChat(game.OtherUser.Id, id));
        IsFalse(room.CanWriteChat(game.OtherUser.Id, id));

        // a removed room is read by nobody
        room.ChatRooms.Remove([id]);
        IsFalse(room.CanReadChat(game.Master.Id, id));
        IsFalse(room.CanWriteChat(game.MemberUser.Id, id));
    }

    [TestMethod]
    public async Task AMessageInARoomReachesItsReaders()
    {
        var game = await StartAsync();
        var room = game.Room;
        var id = room.ChatRooms.Spawn("secret", [game.Member]);
        // the room doesn't depend on the scene the sender saw
        var message = new ChatEvent(game.Master.Id, "SomeOtherScene", "hello", canSend: true, room: id);
        IsTrue(message.CanSendTo(room, game.Master));
        IsTrue(message.CanSendTo(room, game.MemberUser));
        IsFalse(message.CanSendTo(room, game.OtherUser));
        IsFalse(message.CanSendTo(room, game.Guest));
        AreEqual(id.Value, Write(message, room, game.MemberUser).GetProperty("room").GetInt64());

        // a refused message, or a message to a removed room, only goes back to its sender
        var refused = new ChatEvent(game.MemberUser.Id, null, "hello", canSend: false, room: id);
        IsTrue(refused.CanSendTo(room, game.MemberUser));
        IsFalse(refused.CanSendTo(room, game.Master));
        room.ChatRooms.Remove([id]);
        IsTrue(message.CanSendTo(room, game.Master));
        IsFalse(message.CanSendTo(room, game.MemberUser));

        // a message to the scene chat has no room
        var scene = new ChatEvent(game.Master.Id, room.Phase!.CurrentScene!.LanguageId, "hi", canSend: true);
        AreEqual(JsonValueKind.Null, Write(scene, room, game.Master).GetProperty("room").ValueKind);
    }

    [TestMethod]
    public async Task TheServerAcceptsMessagesOfWriters()
    {
        var game = await StartAsync();
        var room = game.Room;
        var id = room.ChatRooms.Spawn("secret", [game.Member]);
        var scene = room.Phase!.CurrentScene!.LanguageId;

        // a room message doesn't depend on the scene
        IsTrue(room.AcceptsChatMessage(game.MemberUser.Id, "SomeOtherScene", id));
        IsTrue(room.AcceptsChatMessage(game.Master.Id, null, id));
        IsFalse(room.AcceptsChatMessage(game.OtherUser.Id, scene, id));
        IsFalse(room.AcceptsChatMessage(game.Guest.Id, scene, id));
        IsFalse(room.AcceptsChatMessage(game.MemberUser.Id, scene, new ChatId(999)));

        // the scene chat: the werewolves of the first night write in their scene only; the game
        // master who doesn't play writes anyway
        var wolf = UserOf(room, room.GetCharacter<Character_Werewolf>(0));
        IsTrue(room.AcceptsChatMessage(wolf.Id, scene, null));
        IsFalse(room.AcceptsChatMessage(wolf.Id, "SomeOtherScene", null));
        IsFalse(room.AcceptsChatMessage(game.MemberUser.Id, scene, null));
        IsTrue(room.AcceptsChatMessage(game.Master.Id, "SomeOtherScene", null));
        IsFalse(room.AcceptsChatMessage(game.Guest.Id, scene, null));
    }

    [TestMethod]
    public async Task MembersChangeAndNamesFindRooms()
    {
        var game = await StartAsync();
        var rooms = game.Room.ChatRooms;
        var first = rooms.Spawn("witch", [game.Member]);
        var second = rooms.Spawn("witch", [game.Other]);
        var dead = rooms.Spawn("dead", []);
        AreNotEqual(first, second);
        CollectionAssert.AreEqual(new[] { first, second }, rooms.Find("witch").ToArray());
        CollectionAssert.AreEqual(new[] { dead }, rooms.Find("dead").ToArray());
        AreEqual(0, rooms.Find("nothing").Count);

        // adding twice or removing a non-member changes nothing
        rooms.AddMembers([dead], [game.Member, game.Member]);
        rooms.AddMembers([dead], [game.Member]);
        rooms.RemoveMembers([dead], [game.Other]);
        CollectionAssert.AreEquivalent(new[] { game.Member }, rooms.Members([dead]).Select(x => x.Character).ToArray());
        // the members of several rooms, each once
        CollectionAssert.AreEquivalent(new[] { game.Member, game.Other }, rooms.Members([first, second, dead]).Select(x => x.Character).ToArray());

        rooms.RemoveMembers([first, dead], [game.Member]);
        AreEqual(0, rooms.Members([first, dead]).Count);
        // unknown ids are ignored
        rooms.AddMembers([new ChatId(999)], [game.Member]);
        rooms.Remove([new ChatId(999)]);
        AreEqual(3, rooms.All.Count());
    }

    [TestMethod]
    public async Task APinnedRoomEndsWithItsScene()
    {
        var game = await StartAsync();
        var room = game.Room;
        var scene = room.Phase!.CurrentScene!;
        var pinned = room.ChatRooms.Spawn("night", [game.Member]);
        var kept = room.ChatRooms.Spawn("dead", [game.Member]);
        room.ChatRooms.Pin([pinned], scene);
        AreSame(scene, room.ChatRooms.Get(pinned)!.PinnedTo);

        room.NextScene();
        AreNotSame(scene, room.Phase?.CurrentScene);
        IsNull(room.ChatRooms.Get(pinned));
        IsNotNull(room.ChatRooms.Get(kept));
    }

    [TestMethod]
    public async Task TheGameEndRemovesAllRooms()
    {
        var game = await StartAsync();
        var room = game.Room;
        _ = room.ChatRooms.Spawn("dead", [game.Member]);
        _ = room.ChatRooms.Spawn("dead", [game.Other]);

        await room.StopGameAsync(null);
        AreEqual(0, room.ChatRooms.All.Count());
        // the next game counts the ids from the start
        await room.StartGameAsync();
        AreEqual(new ChatId(1), room.ChatRooms.Spawn("dead", [game.Member]));
    }

    [TestMethod]
    public async Task APlayerWhoBecomesLeaderReadsOnlyTheirRooms()
    {
        var game = await StartAsync();
        var room = game.Room;
        var id = room.ChatRooms.Spawn("secret", [game.Member]);
        game.Runner.ClearEvents();

        // the game master leaves; a player takes over the lead and keeps their character
        room.Leader = game.OtherUser.Id;
        IsTrue(game.Runner.HasCapturedEvents<SendChatRooms>());
        IsFalse(room.IsGameMasterWithoutCharacter(game.OtherUser.Id));
        IsFalse(room.CanReadChat(game.OtherUser.Id, id));
        IsFalse(room.CanWriteChat(game.OtherUser.Id, id));
    }

    [TestMethod]
    public async Task EveryUserLearnsTheirRooms()
    {
        var game = await StartAsync(deadCanSeeAllRoles: true);
        var room = game.Room;
        game.Runner.ClearEvents();
        var id = room.ChatRooms.Spawn("secret", [game.Member]);
        IsTrue(game.Runner.HasCapturedEvents<SendChatRooms>());

        static long[] Rooms(JsonElement json)
            => [.. json.GetProperty("chats").GetProperty("rooms").EnumerateArray().Select(x => x.GetProperty("id").GetInt64())];

        var update = new SendChatRooms();
        var member = Write(update, room, game.MemberUser);
        CollectionAssert.AreEqual(new[] { id.Value }, Rooms(member));
        var entry = member.GetProperty("chats").GetProperty("rooms")[0];
        AreEqual("secret", entry.GetProperty("name").GetString());
        IsTrue(entry.GetProperty("can-write").GetBoolean());
        // the users who write in the room: its member and the game master who doesn't play
        CollectionAssert.AreEquivalent(
            new[] { game.MemberUser.Id.ToString(), game.Master.Id.ToString() },
            entry.GetProperty("members").EnumerateArray().Select(x => x.GetString()).ToArray()
        );
        // a villager doesn't read the werewolf chat of the first night
        var scene = member.GetProperty("chats").GetProperty("scene");
        IsFalse(scene.GetProperty("can-read").GetBoolean());
        IsFalse(scene.GetProperty("can-write").GetBoolean());

        IsEmpty(Rooms(Write(update, room, game.OtherUser)));
        IsEmpty(Rooms(Write(update, room, game.Guest)));
        CollectionAssert.AreEqual(new[] { id.Value }, Rooms(Write(update, room, game.Master)));

        // a death changes the chats of the dead player: with "dead see all roles" they read the room
        game.Runner.ClearEvents();
        game.Other.Enabled = false;
        IsTrue(game.Runner.HasCapturedEvents<SendChatRooms>());
        var dead = Write(update, room, game.OtherUser).GetProperty("chats").GetProperty("rooms")[0];
        IsFalse(dead.GetProperty("can-write").GetBoolean());

        // changes that do nothing send nothing
        game.Runner.ClearEvents();
        room.ChatRooms.AddMembers([id], [game.Member]);
        room.ChatRooms.Remove([new ChatId(999)]);
        IsFalse(game.Runner.HasCapturedEvents<SendChatRooms>());
    }
}
