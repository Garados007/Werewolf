using Test.Tools;
using Theme.werewolf;
using Werewolf.Theme;
using ErrorMessage = Werewolf.Theme.Events.ErrorMessage;

namespace Test.Logic.Modes.Werewolf;

/// <summary>
/// <see cref="GameRoom.AddVoting"/> ignores votings without options or voters (S-RUN-12). Before,
/// such a voting finished at once and respawned itself until the stack overflowed.
/// </summary>
[TestClass]
public class VotingGuardTest
{
    [TestMethod]
    public async Task HunterMajorKilledAtDayDoesNotCrash()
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
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        await room.StartGameAsync();
        room.Continue(true); // skip the werewolf
        IsInstanceOfType<Scene_Major>(room.Phase?.CurrentScene);

        // the hunter becomes major
        {
            var voting = room.ExpectVoting<Voting_MajorSelection>();
            foreach (var voter in new Character[] { hunter, vill1, vill2, wolf })
                IsNull(voting.Vote(room, voter, hunter));
            voting.FinishVoting(room);
            room.Continue();
            hunter.ExpectLabel<global::Werewolf.Theme.Labels.ICharacterLabel, Label_Major>();
        }

        // the village kills the hunter
        {
            IsInstanceOfType<Scene_DailyVote>(room.Phase?.CurrentScene);
            var voting = room.ExpectVoting<Voting_DailyVoting>();
            foreach (var voter in new Character[] { vill1, vill2, wolf })
                IsNull(voting.Vote(room, voter, hunter));
            voting.FinishVoting(room);
            room.Continue();
        }

        // the hunter shoots; his death step disables him before the major inheritance runs,
        // so InheritMajor has no voter
        {
            room.ExpectSequence<Sequence_HunterKill>();
            var voting = room.ExpectVoting<Voting_HunterKill>();
            IsNull(voting.Vote(room, hunter, vill1));
            runner.ClearEvents();
            voting.FinishVoting(room);
            room.Continue();
        }

        IsFalse(room.Votings.OfType<Voting_InheritMajor>().Any(), "InheritMajor must be skipped");
        IsTrue(runner.HasCapturedEvents<ErrorMessage>(x => x.Message.Contains(nameof(Voting_InheritMajor)
            .Replace("Voting_", ""))), "an ErrorMessage must be sent");
    }

    [TestMethod]
    public async Task NobodyVotesForWerewolfVictim()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(3)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        room.UseVotingTimeouts = false;

        await room.StartGameAsync();
        var voting = room.ExpectVoting<Voting_Werewolf_SelectTarget>();
        runner.ClearEvents();
        voting.FinishVoting(room); // what the timeout does when nobody voted

        // the respawn of the voting has no options and is skipped
        IsFalse(room.Votings.OfType<Voting_Werewolf_SelectTarget>().Any());
        IsTrue(runner.HasCapturedEvents<ErrorMessage>());
    }

    [TestMethod]
    public async Task NormalGameSendsNoErrorMessage()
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
        room.Continue();

        IsFalse(runner.HasCapturedEvents<ErrorMessage>());
    }
}
