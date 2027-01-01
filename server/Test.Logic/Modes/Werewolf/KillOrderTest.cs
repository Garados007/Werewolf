using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme;
using Werewolf.Theme.Labels;

namespace Test.Logic.Modes.Werewolf;

[TestClass]
public class KillOrderTest
{
    private static long OrderOf(Character character)
        => character.Labels.GetEffects<Label_Killed>().Single().Member_order;

    [TestMethod]
    public async Task KillsAreNumberedInTheOrderTheyStart()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(4)
            .InitChars<Character_Witch>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var vill2 = room.GetCharacter<Character_Villager>(1);
        var vill3 = room.GetCharacter<Character_Villager>(2);
        var vill4 = room.GetCharacter<Character_Villager>(3);
        var witch = room.GetCharacter<Character_Witch>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        await room.StartGameAsync();
        IsInstanceOfType<Scene_Werewolf>(room.Phase?.CurrentScene);

        // the werewolf and the witch kill one player each in the same night
        {
            var voting = room.ExpectVoting<Voting_Werewolf_SelectTarget>();
            IsNull(voting.Vote(room, wolf, vill1));
            voting.FinishVoting(room);
            room.Continue();
            IsInstanceOfType<Scene_Witch>(room.Phase?.CurrentScene);
        }
        {
            var voting = room.ExpectVoting<Voting_Witch_DeathPotion>();
            IsNull(voting.Vote(room, witch, vill2));
            voting.FinishVoting(room);
            room.Continue(true);
            IsInstanceOfType<Scene_Major>(room.Phase?.CurrentScene);
        }

        // both die in the same morning, each with their own number
        IsFalse(vill1.Enabled);
        IsFalse(vill2.Enabled);
        CollectionAssert.AreEquivalent(new long[] { 1, 2 }, new[] { OrderOf(vill1), OrderOf(vill2) });
        vill3.ExpectNoLabel<ICharacterLabel, Label_Killed>();

        // the next death continues the count
        room.Continue(true);
        IsInstanceOfType<Scene_DailyVote>(room.Phase?.CurrentScene);
        {
            var voting = room.ExpectVoting<Voting_DailyVoting>();
            IsNull(voting.Vote(room, vill4, vill3));
            voting.FinishVoting(room);
            room.Continue();
        }
        IsFalse(vill3.Enabled);
        AreEqual(3L, OrderOf(vill3));
        vill4.ExpectNoLabel<ICharacterLabel, Label_Killed>();
    }

    [TestMethod]
    public async Task ADeathByGriefIsNumberedRightAfterThePartner()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(4)
            .InitChars<Character_Amor>(1)
            .InitChars<Character_Witch>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var vill2 = room.GetCharacter<Character_Villager>(1);
        var vill3 = room.GetCharacter<Character_Villager>(2);
        var amor = room.GetCharacter<Character_Amor>(0);
        var witch = room.GetCharacter<Character_Witch>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        await room.StartGameAsync();
        IsInstanceOfType<Scene_Amor>(room.Phase?.CurrentScene);
        {
            var voting = room.ExpectVoting<Voting_AmorSelection>();
            IsNull(voting.Vote(room, amor, vill1));
            IsNull(voting.Vote(room, amor, vill2));
            IsNull(voting.Vote(room, amor, -1));
            voting.FinishVoting(room);
            room.Continue();
            IsInstanceOfType<Scene_Werewolf>(room.Phase?.CurrentScene);
        }
        {
            var voting = room.ExpectVoting<Voting_Werewolf_SelectTarget>();
            IsNull(voting.Vote(room, wolf, vill1));
            voting.FinishVoting(room);
            room.Continue();
            IsInstanceOfType<Scene_Witch>(room.Phase?.CurrentScene);
        }
        {
            var voting = room.ExpectVoting<Voting_Witch_DeathPotion>();
            IsNull(voting.Vote(room, witch, vill3));
            voting.FinishVoting(room);
            room.Continue(true);
        }

        // the werewolf victim, their lover at once, then the witch's victim
        IsFalse(vill1.Enabled);
        IsFalse(vill2.Enabled);
        IsFalse(vill3.Enabled);
        AreEqual((1L, 2L, 3L), (OrderOf(vill1), OrderOf(vill2), OrderOf(vill3)));
    }
}
