using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme.Labels;

namespace Test.Logic.Modes.Werewolf;

[TestClass]
public class GirlTest
{
    // The spying girl draws two random numbers below the number of living players (4 here):
    // a first draw of 0 lets her see the wolf, a second draw of 0 lets the wolf catch her. The
    // seeds below give these draws. The random generator is per thread, so the seed is set right
    // before the voting ends, on the thread that finishes it, and dropped again afterwards.
    private const int SeedNothing = 0;
    private const int SeedCaught = 3;
    private const int SeedSeeWolf = 2;
    private const int SeedSeeWolfAndCaught = 12;

    private static void FinishWithSeed(
        global::Werewolf.Theme.Voting voting, global::Werewolf.Theme.GameRoom room, int seed)
    {
        global::Werewolf.Theme.Tools.SetSeed(seed);
        try
        {
            voting.FinishVoting(room);
        }
        finally
        {
            global::Werewolf.Theme.Tools.ResetSeed();
        }
    }

    [TestMethod]
    public async Task GirlSpyNothingHappens()
    {
        // create runner and fill with data
        var runner = new Runner<Mode_BasicWerewolf>()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Girl>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var vill2 = room.GetCharacter<Character_Villager>(1);
        var girl = room.GetCharacter<Character_Girl>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        // skip phases until we have our desired one
        await room.StartGameAsync();
        // without auto finish rounds the game waits in the start scene
        IsInstanceOfType<Scene_GameStart>(room.Phase?.CurrentScene);
        room.NextScene();
        IsInstanceOfType<Scene_Werewolf>(room.Phase?.CurrentScene);

        // girl vote and select spy
        {
            var voting = room.ExpectVoting<Voting_GirlSpy>();
            IsNull(voting.Vote<Option_Spy>(room, girl));
            FinishWithSeed(voting, room, SeedNothing);
            AreSame(typeof(Character_Unknown), wolf.GetSeenRole(room, girl));
            AreSame(typeof(Character_Unknown), girl.GetSeenRole(room, wolf));
        }
    }

    [TestMethod]
    public async Task GirlSpyAndGotCatched()
    {
        // create runner and fill with data
        var runner = new Runner<Mode_BasicWerewolf>()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Girl>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var vill2 = room.GetCharacter<Character_Villager>(1);
        var girl = room.GetCharacter<Character_Girl>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        // skip phases until we have our desired one
        await room.StartGameAsync();
        // without auto finish rounds the game waits in the start scene
        IsInstanceOfType<Scene_GameStart>(room.Phase?.CurrentScene);
        room.NextScene();
        IsInstanceOfType<Scene_Werewolf>(room.Phase?.CurrentScene);

        // girl vote and select spy
        {
            var voting = room.ExpectVoting<Voting_GirlSpy>();
            IsNull(voting.Vote<Option_Spy>(room, girl));
            FinishWithSeed(voting, room, SeedCaught);
            AreSame(typeof(Character_Unknown), wolf.GetSeenRole(room, girl));
            AreSame(typeof(Character_Girl), girl.GetSeenRole(room, wolf));
        }
    }

    [TestMethod]
    public async Task GirlSpyAndSeeWolf()
    {
        // create runner and fill with data
        var runner = new Runner<Mode_BasicWerewolf>()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Girl>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var vill2 = room.GetCharacter<Character_Villager>(1);
        var girl = room.GetCharacter<Character_Girl>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        // skip phases until we have our desired one
        await room.StartGameAsync();
        // without auto finish rounds the game waits in the start scene
        IsInstanceOfType<Scene_GameStart>(room.Phase?.CurrentScene);
        room.NextScene();
        IsInstanceOfType<Scene_Werewolf>(room.Phase?.CurrentScene);

        // girl vote and select spy
        {
            var voting = room.ExpectVoting<Voting_GirlSpy>();
            IsNull(voting.Vote<Option_Spy>(room, girl));
            FinishWithSeed(voting, room, SeedSeeWolf);
            AreSame(typeof(Character_Werewolf), wolf.GetSeenRole(room, girl));
            AreSame(typeof(Character_Unknown), girl.GetSeenRole(room, wolf));
        }
    }

    [TestMethod]
    public async Task GirlSpyAndGotDetectedAndCanSeeWolf()
    {
        // create runner and fill with data
        var runner = new Runner<Mode_BasicWerewolf>()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Girl>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var vill2 = room.GetCharacter<Character_Villager>(1);
        var girl = room.GetCharacter<Character_Girl>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        // skip phases until we have our desired one
        await room.StartGameAsync();
        // without auto finish rounds the game waits in the start scene
        IsInstanceOfType<Scene_GameStart>(room.Phase?.CurrentScene);
        room.NextScene();
        IsInstanceOfType<Scene_Werewolf>(room.Phase?.CurrentScene);

        // girl vote and select spy
        {
            var voting = room.ExpectVoting<Voting_GirlSpy>();
            IsNull(voting.Vote<Option_Spy>(room, girl));
            FinishWithSeed(voting, room, SeedSeeWolfAndCaught);
            AreSame(typeof(Character_Werewolf), wolf.GetSeenRole(room, girl));
            AreSame(typeof(Character_Girl), girl.GetSeenRole(room, wolf));
        }
    }

    [TestMethod]
    public async Task GirlDoNothing()
    {
        // create runner and fill with data
        var runner = new Runner<Mode_BasicWerewolf>()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Girl>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var vill2 = room.GetCharacter<Character_Villager>(1);
        var girl = room.GetCharacter<Character_Girl>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        // skip phases until we have our desired oneselect spy
        await room.StartGameAsync();
        // without auto finish rounds the game waits in the start scene
        IsInstanceOfType<Scene_GameStart>(room.Phase?.CurrentScene);
        room.NextScene();
        IsInstanceOfType<Scene_Werewolf>(room.Phase?.CurrentScene);

        // girl vote and select do nothing
        {
            var voting = room.ExpectVoting<Voting_GirlSpy>();
            IsNull(voting.Vote<Option_None>(room, girl));
            voting.FinishVoting(room);
            AreSame(typeof(Character_Unknown), wolf.GetSeenRole(room, girl));
            AreSame(typeof(Character_Unknown), girl.GetSeenRole(room, wolf));
        }
    }

    [TestMethod]
    public async Task GirlLostAbilityAfterOldManDiesFromVillage()
    {
        // create runner and fill with data
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Girl>(1)
            .InitChars<Character_OldMan>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var vill2 = room.GetCharacter<Character_Villager>(1);
        var girl = room.GetCharacter<Character_Girl>(0);
        var oldman = room.GetCharacter<Character_OldMan>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        // skip phases until we have our desired one
        await room.StartGameAsync();
        IsInstanceOfType<Scene_Werewolf>(room.Phase?.CurrentScene);
        room.Continue(true);
        IsInstanceOfType<Scene_Major>(room.Phase?.CurrentScene);
        room.Continue(true);
        IsInstanceOfType<Scene_DailyVote>(room.Phase?.CurrentScene);

        // old man dies
        {
            var voting = room.ExpectVoting<Voting_DailyVoting>();
            IsNull(voting.Vote(room, vill1, oldman));
            voting.FinishVoting(room);
            room.Continue();
            IsInstanceOfType<Scene_Werewolf>(room.Phase?.CurrentScene);
            oldman.ExpectLabel<ICharacterLabel, Label_Killed>();
        }

        // girl has no voting abilities
        room.ExpectNoVoting<Voting_GirlSpy>();
    }

    [TestMethod]
    public async Task WatchingGirlSeesTheWerewolfVotingWithoutSpying()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .Setting("girlSpying", "Watch")
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Girl>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill = room.GetCharacter<Character_Villager>(0);
        var girl = room.GetCharacter<Character_Girl>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        await room.StartGameAsync();
        // without auto finish rounds the game waits in the start scene
        IsInstanceOfType<Scene_GameStart>(room.Phase?.CurrentScene);
        room.NextScene();
        IsInstanceOfType<Scene_Werewolf>(room.Phase?.CurrentScene);
        room.ExpectNoVoting<Voting_GirlSpy>();
        var voting = room.ExpectVoting<Voting_Werewolf_SelectTarget>();
        IsTrue(voting.CanView(room, girl));
        IsFalse(voting.CanView(room, vill));
        IsFalse(voting.CanVote(room, girl));
        AreSame(typeof(Character_Werewolf), wolf.GetSeenRole(room, girl));
        AreSame(typeof(Character_Unknown), girl.GetSeenRole(room, wolf));
    }

    [TestMethod]
    public async Task WatchingGirlWithoutPowersSeesNothing()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .Setting("girlSpying", "Watch")
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Girl>(1)
            .InitChars<Character_OldMan>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var girl = room.GetCharacter<Character_Girl>(0);
        var oldman = room.GetCharacter<Character_OldMan>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);
        _ = oldman.Labels.Add(new Label_VillagerPowersLost());

        await room.StartGameAsync();
        // without auto finish rounds the game waits in the start scene
        IsInstanceOfType<Scene_GameStart>(room.Phase?.CurrentScene);
        room.NextScene();
        IsInstanceOfType<Scene_Werewolf>(room.Phase?.CurrentScene);
        room.ExpectNoVoting<Voting_GirlSpy>();
        var voting = room.ExpectVoting<Voting_Werewolf_SelectTarget>();
        IsFalse(voting.CanView(room, girl));
        AreSame(typeof(Character_Unknown), wolf.GetSeenRole(room, girl));
    }

    [TestMethod]
    public async Task CheckVisibility()
    {
        // create runner and fill with data
        var runner = new Runner<Mode_BasicWerewolf>()
            .InitChars<Character_Villager>(1)
            .InitChars<Character_Girl>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill = room.GetCharacter<Character_Villager>(0);
        var girl = room.GetCharacter<Character_Girl>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);

        // verify visibility
        await room.StartGameAsync();
        AreSame(typeof(Character_Unknown), girl.GetSeenRole(room, wolf));
        AreSame(typeof(Character_Unknown), girl.GetSeenRole(room, vill));
        AreSame(typeof(Character_Unknown), wolf.GetSeenRole(room, girl));
        AreSame(typeof(Character_Unknown), vill.GetSeenRole(room, girl));
    }
}
