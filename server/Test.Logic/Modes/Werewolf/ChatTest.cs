using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme.Events;

namespace Test.Logic.Modes.Werewolf;

[TestClass]
public class ChatTest
{
    [TestMethod]
    [DataRow(false, DisplayName = "dead players can't see all roles")]
    [DataRow(true, DisplayName = "dead players can see all roles")]
    public async Task DeadPlayersReadAndWrite(bool deadCanSeeAllRoles)
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(4)
            .InitChars<Character_Werewolf>(2);
        var room = runner.GameRoom;
        room.DeadCanSeeAllRoles = deadCanSeeAllRoles;
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var vill2 = room.GetCharacter<Character_Villager>(1);
        var vill3 = room.GetCharacter<Character_Villager>(2);
        var vill4 = room.GetCharacter<Character_Villager>(3);
        var wolf1 = room.GetCharacter<Character_Werewolf>(0);
        var wolf2 = room.GetCharacter<Character_Werewolf>(1);

        // first night: the werewolves kill a villager
        await room.StartGameAsync();
        var scene = room.Phase?.CurrentScene;
        IsInstanceOfType<Scene_Werewolf>(scene);
        IsTrue(scene.CanWrite(room, wolf1));
        IsTrue(scene.CanRead(room, wolf1));
        IsFalse(scene.CanRead(room, vill1));
        var wolfVoting = room.ExpectVoting<Voting_Werewolf_SelectTarget>();
        IsNull(wolfVoting.Vote(room, wolf1, vill1));
        IsNull(wolfVoting.Vote(room, wolf2, vill1));
        wolfVoting.FinishVoting(room);
        room.Continue();
        IsFalse(vill1.Enabled);

        // day: the dead villager reads the day chat but can't write into it
        IsInstanceOfType<Scene_Major>(room.Phase?.CurrentScene);
        room.Continue(true);
        scene = room.Phase?.CurrentScene;
        IsInstanceOfType<Scene_DailyVote>(scene);
        IsTrue(scene.CanRead(room, vill1));
        IsFalse(scene.CanWrite(room, vill1));
        IsTrue(scene.CanWrite(room, vill2));

        // the village votes out a werewolf
        var dayVoting = room.ExpectVoting<Voting_DailyVoting>();
        IsNull(dayVoting.Vote(room, vill2, wolf1));
        IsNull(dayVoting.Vote(room, vill3, wolf1));
        IsNull(dayVoting.Vote(room, vill4, wolf1));
        dayVoting.FinishVoting(room);
        room.Continue();
        IsFalse(wolf1.Enabled);

        // second night: dead players don't write; they only read the werewolf chat when they can
        // see all roles
        scene = room.Phase?.CurrentScene;
        IsInstanceOfType<Scene_Werewolf>(scene);
        AreEqual(deadCanSeeAllRoles, scene.CanRead(room, wolf1));
        AreEqual(deadCanSeeAllRoles, scene.CanRead(room, vill1));
        IsFalse(scene.CanWrite(room, vill1));
        IsFalse(scene.CanRead(room, vill2));
        IsFalse(scene.CanWrite(room, wolf1));
        IsTrue(scene.CanRead(room, wolf2));
        IsTrue(scene.CanWrite(room, wolf2));
    }

    [TestMethod]
    [DataRow(false, DisplayName = "game master doesn't play")]
    [DataRow(true, DisplayName = "game master plays")]
    public async Task AGameMasterWhoDoesNotPlayReadsEveryChat(bool leaderPlays)
    {
        var runner = new Runner<Mode_BasicWerewolf>().DefaultConfig();
        var room = runner.GameRoom;
        room.LeaderIsPlayer = leaderPlays;
        _ = runner
            .InitChars<Character_Villager>(4)
            .InitChars<Character_Werewolf>(2);
        var leader = room.Users[room.Leader].User;
        var wolf = room.GetCharacter<Character_Werewolf>(0);
        var wolfUser = room.Users[room.TryGetId(wolf)!.Value].User;
        var villagerUser = room.Users[room.TryGetId(room.GetCharacter<Character_Villager>(0))!.Value].User;

        // first night: only the werewolves (and a game master who doesn't play) read the werewolf chat
        await room.StartGameAsync();
        var scene = room.Phase?.CurrentScene;
        IsInstanceOfType<Scene_Werewolf>(scene);
        var message = new ChatEvent(wolfUser.Id, scene.LanguageId, "hello", canSend: true);
        IsFalse(message.CanSendTo(room, villagerUser));
        AreEqual(!leaderPlays || room.TryGetRole(leader.Id) is Character_Werewolf, message.CanSendTo(room, leader));
        // a refused message reaches nobody but its sender
        IsFalse(new ChatEvent(wolfUser.Id, scene.LanguageId, "hello", canSend: false).CanSendTo(room, leader));
    }
}
