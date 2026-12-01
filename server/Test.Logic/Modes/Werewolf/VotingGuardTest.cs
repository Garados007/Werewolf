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
