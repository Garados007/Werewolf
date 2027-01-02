using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme;
using ErrorMessage = Werewolf.Theme.Events.ErrorMessage;

namespace Test.Logic.Modes.Werewolf;

/// <summary>
/// Every voting defines with <c>func empty</c> what happens if nobody voted. Before, most votings
/// respawned themselves with zero options and the game hung (S-RUN-12).
/// <see cref="Voting.FinishVoting"/> without any vote is what the timeout does.
/// </summary>
[TestClass]
public class VotingEmptyTest
{
    [TestMethod]
    public async Task WerewolvesDontVote()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(3)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;

        await room.StartGameAsync();
        runner.ClearEvents();
        room.ExpectVoting<Voting_Werewolf_SelectTarget>().FinishVoting(room);

        // no victim, no new voting, the game continues with the day
        IsInstanceOfType<Scene_Major>(room.Phase?.CurrentScene);
        IsTrue(room.AllCharacters.All(x => x.Enabled));
        IsFalse(runner.HasCapturedEvents<ErrorMessage>());
    }

    [TestMethod]
    public async Task NobodyVotesForMajor()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(3)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;

        await room.StartGameAsync();
        room.Continue(true); // skip the werewolf
        runner.ClearEvents();
        room.ExpectVoting<Voting_MajorSelection>().FinishVoting(room);

        // no major today
        IsInstanceOfType<Scene_DailyVote>(room.Phase?.CurrentScene);
        IsFalse(room.AllCharacters.Any(x => x.Labels.Contains<Label_Major>()));
        IsFalse(runner.HasCapturedEvents<ErrorMessage>());

        // the next day the major is voted again
        room.Continue(true); // skip the daily vote
        room.Continue(true); // skip the werewolf
        IsInstanceOfType<Scene_Major>(room.Phase?.CurrentScene);
        room.ExpectVoting<Voting_MajorSelection>();
    }

    [TestMethod]
    public async Task TieRepeatsTheVotingWithTheTiedOptions()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(3)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var vill2 = room.GetCharacter<Character_Villager>(1);

        await room.StartGameAsync();
        room.Continue(true); // skip the werewolf
        var voting = room.ExpectVoting<Voting_MajorSelection>();
        IsNull(voting.Vote(room, vill1, vill2));
        IsNull(voting.Vote(room, vill2, vill1));
        voting.FinishVoting(room);

        // default `unanimous`: the same voting again with only the two tied characters
        var next = room.ExpectVoting<Voting_MajorSelection>();
        AreNotSame(voting, next);
        var options = next.Options
            .Select(x => x.option)
            .OfType<CharacterOption>()
            .Select(x => x.Player.Character)
            .ToList();
        CollectionAssert.AreEquivalent(new Character[] { vill1, vill2 }, options);
    }

    [TestMethod]
    public async Task MajorDiesWithoutNamingASuccessor()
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
        {
            var voting = room.ExpectVoting<Voting_MajorSelection>();
            IsNull(voting.Vote(room, vill1, vill1));
            voting.FinishVoting(room);
        }
        {
            var voting = room.ExpectVoting<Voting_DailyVoting>();
            foreach (var voter in new Character[] { vill2, vill3, wolf })
                IsNull(voting.Vote(room, voter, vill1));
            voting.FinishVoting(room);
            room.Continue();
        }
        runner.ClearEvents();

        // the dying major doesn't name a successor: the title is lost
        room.ExpectVoting<Voting_InheritMajor>().FinishVoting(room);
        room.ExpectNoVoting<Voting_InheritMajor>();
        IsFalse(vill1.Enabled);
        IsFalse(room.AllCharacters.Any(x => x.Labels.Contains<Label_Major>()));
        IsFalse(runner.HasCapturedEvents<ErrorMessage>());
    }

    [TestMethod]
    public async Task MajorDiesWithEveryoneElse()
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

        // first night: nothing happens
        await room.StartGameAsync();
        room.ExpectVoting<Voting_Werewolf_SelectTarget>().FinishVoting(room);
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
        room.ExpectVoting<Voting_Witch_HealPotion>().FinishVoting(room);
        {
            var voting = room.ExpectVoting<Voting_Witch_DeathPotion>();
            IsNull(voting.Vote(room, witch, witch));
            voting.FinishVoting(room);
        }
        runner.ClearEvents();

        // the hunter shoots the last one alive
        room.Continue();
        {
            var voting = room.ExpectVoting<Voting_HunterKill>();
            IsNull(voting.Vote(room, hunter, wolf));
            voting.FinishVoting(room);
        }
        // nobody is left to inherit the major: no voting, no logic error
        room.ExpectNoVoting<Voting_InheritMajor>();
        room.Continue();
        IsTrue(room.AllCharacters.All(x => !x.Enabled),
            $"hunter={hunter.Enabled} witch={witch.Enabled} wolf={wolf.Enabled} phase={room.Phase?.CurrentScene?.GetType().Name} " +
            $"seq={string.Join(',', room.Sequences.Select(x => x.Name + ':' + x.Step))} votings={string.Join(',', room.Votings.Select(x => x.LanguageId))}");
        IsNull(room.Phase, "the game is over");
        IsFalse(runner.HasCapturedEvents<ErrorMessage>());
    }

    [TestMethod]
    public async Task AmorSelectsOnlyOneLover()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Amor>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var amor = room.GetCharacter<Character_Amor>(0);

        await room.StartGameAsync();
        IsInstanceOfType<Scene_Amor>(room.Phase?.CurrentScene);
        var voting = room.ExpectVoting<Voting_AmorSelection>();
        IsNull(voting.Vote(room, amor, vill1));
        voting.FinishVoting(room); // timeout with only one lover

        // no lovers, and amor isn't asked again
        IsFalse(room.AllCharacters.Any(x => x.Labels.Contains<Label_LovedOne>()));
        IsFalse(amor.Labels.Contains<Label_AmorVoteRight>());
    }

    [TestMethod]
    public async Task AmorDoesntVote()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Amor>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var amor = room.GetCharacter<Character_Amor>(0);

        await room.StartGameAsync();
        room.ExpectVoting<Voting_AmorSelection>().FinishVoting(room);

        IsFalse(room.AllCharacters.Any(x => x.Labels.Contains<Label_LovedOne>()));
        IsFalse(amor.Labels.Contains<Label_AmorVoteRight>());
        IsInstanceOfType<Scene_Werewolf>(room.Phase?.CurrentScene);
    }
}
