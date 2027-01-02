using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme;
using Werewolf.Theme.Chats;
using Werewolf.User;

namespace Test.Logic.Modes.Werewolf;

[TestClass]
public class ChatRoomsTest
{
    private static UserId Id(GameRoom room, Character character)
        => room.TryGetId(character)!.Value;

    private static ChatRoom Single(GameRoom room, string name)
    {
        var ids = room.ChatRooms.Find(name);
        AreEqual(1, ids.Count, $"rooms named {name}");
        return room.ChatRooms.Get(ids[0])!;
    }

    [TestMethod]
    public async Task TheDeadTalkInTheirOwnRoom()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(4)
            .InitChars<Character_Werewolf>(2);
        var room = runner.GameRoom;
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var vill2 = room.GetCharacter<Character_Villager>(1);
        var vill3 = room.GetCharacter<Character_Villager>(2);
        var vill4 = room.GetCharacter<Character_Villager>(3);
        var wolf1 = room.GetCharacter<Character_Werewolf>(0);
        var wolf2 = room.GetCharacter<Character_Werewolf>(1);

        // nobody is dead yet: no room
        await room.StartGameAsync();
        IsEmpty(room.ChatRooms.Find("dead"));

        // the first death opens the room of the dead
        var wolfVoting = room.ExpectVoting<Voting_Werewolf_SelectTarget>();
        IsNull(wolfVoting.Vote(room, wolf1, vill1));
        IsNull(wolfVoting.Vote(room, wolf2, vill1));
        wolfVoting.FinishVoting(room);
        room.Continue();
        IsFalse(vill1.Enabled);
        var dead = Single(room, "dead");
        CollectionAssert.AreEquivalent(new Character[] { vill1 }, dead.Members.Select(x => x.Character).ToArray());
        IsTrue(room.CanWriteChat(Id(room, vill1), dead.Id));
        IsFalse(room.CanReadChat(Id(room, vill2), dead.Id));

        // a later death joins the same room
        IsInstanceOfType<Scene_Major>(room.Phase?.CurrentScene);
        room.Continue(true);
        IsInstanceOfType<Scene_DailyVote>(room.Phase?.CurrentScene);
        var dayVoting = room.ExpectVoting<Voting_DailyVoting>();
        IsNull(dayVoting.Vote(room, vill2, wolf1));
        IsNull(dayVoting.Vote(room, vill3, wolf1));
        IsNull(dayVoting.Vote(room, vill4, wolf1));
        dayVoting.FinishVoting(room);
        room.Continue();
        IsFalse(wolf1.Enabled);
        dead = Single(room, "dead");
        CollectionAssert.AreEquivalent(new Character[] { vill1, wolf1 }, dead.Members.Select(x => x.Character).ToArray());
        IsTrue(room.CanWriteChat(Id(room, wolf1), dead.Id));
        IsFalse(room.CanReadChat(Id(room, wolf2), dead.Id));
    }

    [TestMethod]
    public async Task EachWitchTalksOnlyWithTheGameMaster()
    {
        var runner = new Runner<Mode_BasicWerewolf>().DefaultConfig();
        var room = runner.GameRoom;
        // a game master who doesn't play
        room.LeaderIsPlayer = false;
        _ = runner
            .InitChars<Character_Villager>(3)
            .InitChars<Character_Witch>(2)
            .InitChars<Character_Werewolf>(1);
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var witch1 = room.GetCharacter<Character_Witch>(0);
        var witch2 = room.GetCharacter<Character_Witch>(1);
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        await room.StartGameAsync();
        var wolfVoting = room.ExpectVoting<Voting_Werewolf_SelectTarget>();
        IsNull(wolfVoting.Vote(room, wolf, vill1));
        wolfVoting.FinishVoting(room);
        room.Continue();

        // every witch has a room of her own; nobody writes in the chat of the scene
        var scene = room.Phase?.CurrentScene;
        IsInstanceOfType<Scene_Witch>(scene);
        IsFalse(scene.CanWrite(room, witch1));
        IsFalse(room.CanWriteChat(Id(room, witch1), null));
        var rooms = room.ChatRooms.Find("witch").Select(id => room.ChatRooms.Get(id)!).ToList();
        AreEqual(2, rooms.Count);
        var room1 = rooms.Single(x => x.Members.Contains(witch1));
        var room2 = rooms.Single(x => x.Members.Contains(witch2));
        AreEqual(1, room1.Members.Count);
        AreEqual(1, room2.Members.Count);
        IsTrue(room.CanWriteChat(Id(room, witch1), room1.Id));
        IsFalse(room.CanReadChat(Id(room, witch1), room2.Id));
        IsFalse(room.CanReadChat(Id(room, wolf), room1.Id));
        // the game master who doesn't play reads and writes in every room
        IsTrue(room.CanWriteChat(room.Leader, room1.Id));
        IsTrue(room.CanWriteChat(room.Leader, room2.Id));

        // the rooms end with the scene
        room.Continue(true);
        IsNotInstanceOfType<Scene_Witch>(room.Phase?.CurrentScene);
        IsEmpty(room.ChatRooms.Find("witch"));
    }

    [TestMethod]
    public async Task TheNightRoomsOfTheOtherRoles()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Amor>(1)
            .InitChars<Character_Healer>(1)
            .InitChars<Character_Oracle>(1)
            .InitChars<Character_Flutist>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var amor = room.GetCharacter<Character_Amor>(0);
        var healer = room.GetCharacter<Character_Healer>(0);
        var oracle = room.GetCharacter<Character_Oracle>(0);
        var flutist = room.GetCharacter<Character_Flutist>(0);
        var expected = new Dictionary<Type, (string name, Character member)>
        {
            [typeof(Scene_Amor)] = ("amor", amor),
            [typeof(Scene_Healer)] = ("healer", healer),
            [typeof(Scene_OracleView)] = ("oracle", oracle),
            [typeof(Scene_Flutist)] = ("flutist", flutist),
        };

        // the first night; every scene of these roles has the room of its role only
        await room.StartGameAsync();
        var seen = new HashSet<Type>();
        while (room.Phase is Phase_Night night && night.CurrentScene is Scene scene)
        {
            var rooms = room.ChatRooms.All.Where(x => x.Name != "dead").ToList();
            if (expected.TryGetValue(scene.GetType(), out var entry))
            {
                _ = seen.Add(scene.GetType());
                AreEqual(1, rooms.Count, scene.GetType().Name);
                AreEqual(entry.name, rooms[0].Name);
                CollectionAssert.AreEquivalent(new Character[] { entry.member }, rooms[0].Members.Select(x => x.Character).ToArray());
                IsFalse(scene.CanWrite(room, entry.member));
            }
            else
            {
                IsEmpty(rooms, scene.GetType().Name);
            }
            room.Continue(true);
        }
        CollectionAssert.AreEquivalent(expected.Keys.ToArray(), seen.ToArray());
    }

    [TestMethod]
    public async Task PlayersWithTheSameRoleShareOneRoomWhenTheyActTogether()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Amor>(2)
            .InitChars<Character_Healer>(2)
            .InitChars<Character_Oracle>(2)
            .InitChars<Character_Witch>(2)
            .InitChars<Character_Flutist>(2)
            .InitChars<Character_Werewolf>(1)
            .Setting("sameRole", "Together");
        var room = runner.GameRoom;
        Character[] Both<T>() where T : Character
            => [room.GetCharacter<T>(0), room.GetCharacter<T>(1)];
        var shared = new Dictionary<Type, (string name, Character[] members)>
        {
            [typeof(Scene_Amor)] = ("amor", Both<Character_Amor>()),
            [typeof(Scene_Healer)] = ("healer", Both<Character_Healer>()),
            [typeof(Scene_OracleView)] = ("oracle", Both<Character_Oracle>()),
            [typeof(Scene_Witch)] = ("witch", Both<Character_Witch>()),
        };

        await room.StartGameAsync();
        var seen = new HashSet<Type>();
        while (room.Phase is Phase_Night night && night.CurrentScene is Scene scene)
        {
            _ = seen.Add(scene.GetType());
            var rooms = room.ChatRooms.All.Where(x => x.Name != "dead").ToList();
            if (shared.TryGetValue(scene.GetType(), out var entry))
            {
                AreEqual(1, rooms.Count, scene.GetType().Name);
                AreEqual(entry.name, rooms[0].Name);
                CollectionAssert.AreEquivalent(entry.members, rooms[0].Members.Select(x => x.Character).ToArray());
            }
            else if (scene is Scene_Flutist)
            {
                // the flutists always act alone
                AreEqual(2, rooms.Count);
                IsTrue(rooms.All(x => x.Name == "flutist" && x.Members.Count == 1));
            }
            room.Continue(true);
        }
        IsTrue(seen.IsSupersetOf([.. shared.Keys, typeof(Scene_Flutist)]));
    }
}
