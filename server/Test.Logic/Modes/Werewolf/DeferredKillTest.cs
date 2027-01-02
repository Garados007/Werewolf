using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme;
using ErrorMessage = Werewolf.Theme.Events.ErrorMessage;

namespace Test.Logic.Modes.Werewolf;

/// <summary>
/// Killed characters are only disabled by the <see cref="Sequence_KillCharacter"/> sequence, after
/// every sequence of their death has run. Before, a mayor who was also the Hunter was disabled by
/// the Hunter's death step and could not name a successor (S-RUN-12).
/// </summary>
[TestClass]
public class DeferredKillTest
{
    [TestMethod]
    public async Task HunterMajorShootsThenNamesSuccessor()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(3)
            .InitChars<Character_Hunter>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var hunter = room.GetCharacter<Character_Hunter>(0);
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var vill2 = room.GetCharacter<Character_Villager>(1);
        var vill3 = room.GetCharacter<Character_Villager>(2);
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        await room.StartGameAsync();
        room.Continue(true); // skip the werewolf
        IsInstanceOfType<Scene_Major>(room.Phase?.CurrentScene);

        // the hunter becomes major
        {
            var voting = room.ExpectVoting<Voting_MajorSelection>();
            foreach (var voter in new Character[] { hunter, vill1, vill2, vill3, wolf })
                IsNull(voting.Vote(room, voter, hunter));
            voting.FinishVoting(room);
            room.Continue();
            hunter.ExpectLabel<global::Werewolf.Theme.Labels.ICharacterLabel, Label_Major>();
        }

        // the village kills the hunter
        {
            IsInstanceOfType<Scene_DailyVote>(room.Phase?.CurrentScene);
            var voting = room.ExpectVoting<Voting_DailyVoting>();
            foreach (var voter in new Character[] { vill1, vill2, vill3, wolf })
                IsNull(voting.Vote(room, voter, hunter));
            voting.FinishVoting(room);
            room.Continue();
        }
        runner.ClearEvents();

        // the hunter shoots first (his sequence was spawned last) and is still alive
        {
            room.ExpectSequence<Sequence_HunterKill>();
            IsTrue(hunter.Enabled);
            var voting = room.ExpectVoting<Voting_HunterKill>();
            IsNull(voting.Vote(room, hunter, vill1));
            voting.FinishVoting(room);
            IsFalse(vill1.Enabled, "the victim of the hunter dies at once");
        }

        // then the hunter names his successor
        {
            IsTrue(hunter.Enabled);
            var voting = room.ExpectVoting<Voting_InheritMajor>();
            IsTrue(voting.CanVote(room, hunter));
            // neither the major nor the dead victim can inherit
            var options = voting.Options
                .Select(x => x.option)
                .OfType<CharacterOption>()
                .Select(x => x.Player.Character)
                .ToList();
            CollectionAssert.AreEquivalent(new Character[] { vill2, vill3, wolf }, options);
            IsNull(voting.Vote(room, hunter, vill2));
            voting.FinishVoting(room);
        }

        // and dies afterwards
        IsFalse(hunter.Enabled);
        IsFalse(hunter.Labels.Contains<Label_Major>());
        vill2.ExpectLabel<global::Werewolf.Theme.Labels.ICharacterLabel, Label_Major>();
        AreEqual(0, room.Sequences.Count);
        IsFalse(runner.HasCapturedEvents<ErrorMessage>());
    }

    /// <summary>
    /// The dying Hunter (mayor) is the last enabled character while his death sequences still
    /// run. The win check must wait for them, otherwise he would win alone although everybody
    /// dies.
    /// </summary>
    [TestMethod]
    public async Task DyingCharacterDoesntWinAlone()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Hunter>(1)
            .InitChars<Character_Witch>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var hunter = room.GetCharacter<Character_Hunter>(0);
        var witch = room.GetCharacter<Character_Witch>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        // first night: the wolf attacks the witch, she heals herself
        await room.StartGameAsync();
        {
            var voting = room.ExpectVoting<Voting_Werewolf_SelectTarget>();
            IsNull(voting.Vote(room, wolf, witch));
            voting.FinishVoting(room);
        }
        {
            var voting = room.ExpectVoting<Voting_Witch_HealPotion>();
            IsNull(voting.Vote(room, witch, witch));
            voting.FinishVoting(room);
        }
        room.ExpectVoting<Voting_Witch_DeathPotion>().FinishVoting(room);

        // the hunter becomes major, nobody dies at day
        {
            var voting = room.ExpectVoting<Voting_MajorSelection>();
            foreach (var voter in new Character[] { hunter, witch, wolf })
                IsNull(voting.Vote(room, voter, hunter));
            voting.FinishVoting(room);
        }
        room.ExpectVoting<Voting_DailyVoting>().FinishVoting(room);

        // second night: the wolf kills the hunter, the witch poisons herself
        {
            var voting = room.ExpectVoting<Voting_Werewolf_SelectTarget>();
            IsNull(voting.Vote(room, wolf, hunter));
            voting.FinishVoting(room);
        }
        {
            var voting = room.ExpectVoting<Voting_Witch_DeathPotion>();
            IsNull(voting.Vote(room, witch, witch));
            voting.FinishVoting(room);
        }

        // the hunter shoots the wolf, now he is the last enabled character
        room.Continue();
        {
            var voting = room.ExpectVoting<Voting_HunterKill>();
            IsNull(voting.Vote(room, hunter, wolf));
            voting.FinishVoting(room);
        }
        room.Continue();
        room.Continue();

        // everybody is dead, nobody wins
        IsTrue(room.AllCharacters.All(x => !x.Enabled));
        IsNull(room.Phase, "the game is over");
        IsNotNull(room.Winner);
        AreEqual(0, room.Winner.Value.winner.Length, "nobody wins");
    }

    [TestMethod]
    public async Task NightVictimDiesWithoutWaiting()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(3)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        await room.StartGameAsync();
        var voting = room.ExpectVoting<Voting_Werewolf_SelectTarget>();
        IsNull(voting.Vote(room, wolf, vill1));
        voting.FinishVoting(room);

        // the KillCharacter sequence only has an auto step: it runs when the morning scene starts,
        // the game doesn't stop there and the sequence is never shown
        IsFalse(vill1.Enabled);
        IsInstanceOfType<Scene_Major>(room.Phase?.CurrentScene);
        AreEqual(0, room.Sequences.Count);
    }

    [TestMethod]
    public async Task GameEndsWhenTheLastWerewolfDies()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(3)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var vill2 = room.GetCharacter<Character_Villager>(1);
        var vill3 = room.GetCharacter<Character_Villager>(2);
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        await room.StartGameAsync();
        room.Continue(true); // skip the werewolf
        room.Continue(true); // skip the major
        IsInstanceOfType<Scene_DailyVote>(room.Phase?.CurrentScene);

        var voting = room.ExpectVoting<Voting_DailyVoting>();
        foreach (var voter in new Character[] { vill1, vill2, vill3 })
            IsNull(voting.Vote(room, voter, wolf));
        voting.FinishVoting(room);

        IsFalse(wolf.Enabled);
        IsNull(room.Phase, "the villagers have won");
    }
}
