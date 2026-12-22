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
        CollectionAssert.AreEquivalent(new Character[] { vill1 }, dead.Members.ToArray());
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
        CollectionAssert.AreEquivalent(new Character[] { vill1, wolf1 }, dead.Members.ToArray());
        IsTrue(room.CanWriteChat(Id(room, wolf1), dead.Id));
        IsFalse(room.CanReadChat(Id(room, wolf2), dead.Id));
    }
}
