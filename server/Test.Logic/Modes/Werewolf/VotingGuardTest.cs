using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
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
    public async Task VotingWithoutOptionsIsSkipped()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(3)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        await room.StartGameAsync();
        room.ClearVotings();
        runner.ClearEvents();

        room.AddVoting(new Voting_Werewolf_SelectTarget(room, choices: []));

        room.ExpectNoVoting<Voting_Werewolf_SelectTarget>();
        IsTrue(runner.HasCapturedEvents<ErrorMessage>(x => x.Message.Contains("no options")));
    }

    [TestMethod]
    public async Task VotingWithoutVotersIsSkipped()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(3)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        await room.StartGameAsync();
        room.ClearVotings();
        runner.ClearEvents();

        room.AddVoting(new Voting_Werewolf_SelectTarget(room, eligable: []));

        room.ExpectNoVoting<Voting_Werewolf_SelectTarget>();
        IsTrue(runner.HasCapturedEvents<ErrorMessage>(x => x.Message.Contains("no voters")));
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
