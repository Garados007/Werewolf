using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;

namespace Test.Logic.Modes.Werewolf;

[TestClass]
public class ThiefTest
{
    [TestMethod]
    public void TheThiefBringsTwoSpareCards()
    {
        var runner = new Runner<Mode_BasicWerewolf>();
        runner.GameRoom.LeaderIsPlayer = true;
        runner.InitUser(4);
        var room = runner.GameRoom;
        room.RoleConfiguration["Thief"] = 1;
        room.RoleConfiguration["Werewolf"] = 1;
        room.RoleConfiguration["Villager"] = 4;
        AreEqual(2, room.Theme!.GetSpareCount("Thief"));
        AreEqual(6, room.CardCount);
        IsTrue(room.FullConfiguration);
        IsNull(room.DealRoles());
    }

    /// <summary>
    /// The spare cards never split the sisters, and they may be both werewolf cards: with every
    /// seed, a dealt Thief sees no sister, and with some seed both werewolves.
    /// </summary>
    [TestMethod]
    public void TheSpareCardsNeverSplitTheSisters()
    {
        var dealt = 0;
        var bothWolves = 0;
        for (var seed = 0; seed < 80; seed++)
        {
            var runner = new Runner<Mode_BasicWerewolf>();
            runner.GameRoom.LeaderIsPlayer = true;
            runner.InitUser(6);
            var room = runner.GameRoom;
            room.RoleConfiguration["Thief"] = 1;
            room.RoleConfiguration["Werewolf"] = 2;
            room.RoleConfiguration["TwoSisters"] = 2;
            room.RoleConfiguration["Villager"] = 3;
            global::Werewolf.Theme.Tools.SetSeed(seed);
            IsNull(room.DealRoles(), $"seed {seed}");
            var roles = room.Seats.Select(x => room.Users[x].Character!).ToList();
            if (roles.OfType<Character_Thief>().SingleOrDefault() is not { } thief)
                continue;
            dealt++;
            AreEqual(2, thief.Spares.Count, $"seed {seed}");
            IsFalse(thief.Spares.Contains(typeof(Character_TwoSisters)), $"seed {seed}");
            if (thief.Spares.All(x => x == typeof(Character_Werewolf)))
                bothWolves++;
        }
        IsTrue(dealt > 0);
        IsTrue(bothWolves > 0);
        global::Werewolf.Theme.Tools.ResetSeed();
    }

    /// <summary>
    /// Every werewolf card is a spare card: nobody wins while the Thief still chooses.
    /// </summary>
    [TestMethod]
    public async Task NobodyWinsBeforeTheThiefChose()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Thief>(1);
        var room = runner.GameRoom;
        var thief = room.GetCharacter<Character_Thief>(0);
        thief.Spares = [typeof(Character_Werewolf), typeof(Character_Villager)];

        await room.StartGameAsync();
        IsInstanceOfType<Scene_Thief>(room.Phase?.CurrentScene);
        IsTrue(room.WinLocked);
        room.ExpectVoting<Voting_ThiefChoice>();
    }

    /// <summary>
    /// The game ends while the werewolves still vote: their voting closes with the game.
    /// </summary>
    [TestMethod]
    public async Task AGameThatEndsDuringAVotingClosesIt()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Thief>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var thief = room.GetCharacter<Character_Thief>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);
        thief.Spares = [typeof(Character_Villager), typeof(Character_Villager)];

        await room.StartGameAsync();
        room.ExpectVoting<Voting_ThiefChoice>().FinishVoting(room);
        room.NextScene();
        IsInstanceOfType<Scene_GameStart>(room.Phase?.CurrentScene);
        room.NextScene();
        IsInstanceOfType<Scene_Werewolf>(room.Phase?.CurrentScene);
        IsFalse(room.WinLocked);
        room.ExpectVoting<Voting_Werewolf_SelectTarget>();

        wolf.Enabled = false;
        room.Continue();
        IsNull(room.Phase);
        AreEqual(0, room.Votings.Count);
    }

    [TestMethod]
    public async Task CheckVisibility()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .InitChars<Character_Villager>(1)
            .InitChars<Character_Thief>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill = room.GetCharacter<Character_Villager>(0);
        var thief = room.GetCharacter<Character_Thief>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);
        thief.Spares = [typeof(Character_Villager), typeof(Character_Villager)];

        await room.StartGameAsync();
        AreSame(typeof(Character_Unknown), thief.GetSeenRole(room, wolf));
        AreSame(typeof(Character_Unknown), thief.GetSeenRole(room, vill));
        AreSame(typeof(Character_Unknown), wolf.GetSeenRole(room, thief));
        AreSame(typeof(Character_Unknown), vill.GetSeenRole(room, thief));
    }

    [TestMethod]
    public async Task TheWitchCardHasBothPotionsAndTheThiefCardNone()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Thief>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var thief = room.GetCharacter<Character_Thief>(0);
        thief.Spares = [typeof(Character_Witch), typeof(Character_Villager)];
        var player = thief.Player!;

        await room.StartGameAsync();
        IsInstanceOfType<Scene_Thief>(room.Phase?.CurrentScene);
        var voting = room.ExpectVoting<Voting_ThiefChoice>();
        var witchId = voting.Options.Single(x => x.option is global::Werewolf.Theme.RoleOption { Role: var role } && role == typeof(Character_Witch)).id;
        IsNull(voting.Vote(room, thief, witchId));
        voting.FinishVoting(room);

        var witch = IsInstanceOfType<Character_Witch>(player.Character);
        IsNotNull(witch.Labels.GetEffect<Label_HasHealPotion>());
        IsNotNull(witch.Labels.GetEffect<Label_HasDeathPotion>());
        IsNull(thief.Labels.GetEffect<Label_HasHealPotion>());
        IsNull(thief.Labels.GetEffect<Label_HasDeathPotion>());
        // the right to swap stays with the thief card, which nobody has now
        IsNull(witch.Labels.GetEffect<Label_ThiefVoteRight>());
    }
}
