using System.Text.Json;
using Test.Logic.Basic.Spares.Mode;
using Test.Tools;
using Test.Tools.Scenarios;
using Werewolf.Theme;
using Werewolf.User;

namespace Test.Logic.Basic.Spares;

/// <summary>
/// Spare cards: <c>spare N;</c>, the deal in the engine (the owner's four steps),
/// <c>func select_spares</c> with <c>@pool</c>, <c>spares($c)</c>, <c>has_faction</c> on role
/// values and role values as voting choices (<c>@chosen_role</c>).
/// </summary>
[TestClass]
public class SparesTest
{
    [TestCleanup]
    public void Cleanup() => Werewolf.Theme.Tools.ResetSeed();

    /// <summary>A lobby with <paramref name="players"/> players and the given cards.</summary>
    private static Runner<Mode_Mode> Lobby(int players, int thieves, int wolves, int villagers)
    {
        var runner = new Runner<Mode_Mode>();
        runner.GameRoom.LeaderIsPlayer = true;
        runner.GameRoom.AutoFinishRounds = false;
        runner.InitUser(players);
        var config = runner.GameRoom.RoleConfiguration;
        config["Thief"] = thieves;
        config["Wolf"] = wolves;
        config["Villager"] = villagers;
        return runner;
    }

    private static List<Character> Roles(GameRoom game)
        => [.. game.Seats.Select(x => game.Users[x].Character!)];

    [TestMethod]
    public void ARoleWithSparesNeedsMoreCards()
    {
        var game = Lobby(4, 1, 1, 3).GameRoom;
        AreEqual(2, game.Theme!.GetSpareCount("Thief"));
        AreEqual(0, game.Theme.GetSpareCount("Wolf"));
        // 4 players + 2 spare cards
        AreEqual(6, game.CardCount);
        IsFalse(game.FullConfiguration);
        game.RoleConfiguration["Villager"] = 4;
        IsTrue(game.FullConfiguration);
    }

    [TestMethod]
    public void EveryDealUsesEachCardOnce()
    {
        var dealt = 0;
        var notDealt = 0;
        for (var seed = 0; seed < 60; seed++)
        {
            var game = Lobby(4, 1, 1, 4).GameRoom;
            Werewolf.Theme.Tools.SetSeed(seed);
            IsNull(game.DealRoles(), $"seed {seed}");
            var roles = Roles(game);
            var spares = roles.SelectMany(x => x.Spares).ToList();
            var all = roles.Select(x => x.GetType()).Concat(spares).Concat(game.UnusedCards).ToList();
            // the deck: 1 thief, 1 wolf, 4 villagers
            AreEqual(6, all.Count, $"seed {seed}");
            AreEqual(1, all.Count(x => x == typeof(Character_Thief)));
            AreEqual(1, all.Count(x => x == typeof(Character_Wolf)));
            if (roles.OfType<Character_Thief>().SingleOrDefault() is { } thief)
            {
                dealt++;
                // two spare cards, never a wolf (select_spares), nothing unused
                AreEqual(2, thief.Spares.Count);
                IsFalse(thief.Spares.Contains(typeof(Character_Wolf)));
                AreEqual(0, game.UnusedCards.Count);
            }
            else
            {
                notDealt++;
                // the undealt thief and one other card are unused
                CollectionAssert.Contains(game.UnusedCards.ToList(), typeof(Character_Thief));
                AreEqual(2, game.UnusedCards.Count);
                IsTrue(roles.All(x => x.Spares.Count == 0));
            }
        }
        // the thief card lies at a random one of 6 positions: 4 of them are seats
        IsTrue(dealt > 0 && notDealt > 0, $"dealt {dealt}, not dealt {notDealt}");
    }

    [TestMethod]
    public void ARoleWithSparesIsNeverDealtInTheLastStep()
    {
        // two thieves: a thief is dealt in step 2 or becomes a spare card of the other one
        for (var seed = 0; seed < 60; seed++)
        {
            var game = Lobby(4, 2, 1, 5).GameRoom;
            Werewolf.Theme.Tools.SetSeed(seed);
            IsNull(game.DealRoles(), $"seed {seed}");
            var roles = Roles(game);
            var all = roles.Select(x => x.GetType())
                .Concat(roles.SelectMany(x => x.Spares))
                .Concat(game.UnusedCards)
                .ToList();
            AreEqual(8, all.Count, $"seed {seed}");
            AreEqual(2, all.Count(x => x == typeof(Character_Thief)));
        }
    }

    [TestMethod]
    public void ALeaderWhoDoesNotPlayGetsNoCard()
    {
        // 5 users, the leader doesn't play: 4 players + 2 spare cards of the thief
        var runner = Lobby(5, 1, 1, 4);
        var game = runner.GameRoom;
        game.LeaderIsPlayer = false;
        AreEqual(6, game.CardCount);
        IsTrue(game.FullConfiguration);
        for (var seed = 0; seed < 20; seed++)
        {
            Werewolf.Theme.Tools.SetSeed(seed);
            IsNull(game.DealRoles(), $"seed {seed}");
            IsNull(game.Users[game.Leader].Character);
            var roles = Roles(game);
            AreEqual(4, roles.Count);
            var all = roles.Select(x => x.GetType())
                .Concat(roles.SelectMany(x => x.Spares))
                .Concat(game.UnusedCards)
                .ToList();
            AreEqual(6, all.Count, $"seed {seed}");
            AreEqual(1, all.Count(x => x == typeof(Character_Thief)));
            AreEqual(1, all.Count(x => x == typeof(Character_Wolf)));
        }
    }

    [TestMethod]
    public void TooFewCardsAfterTheFilterIsAnError()
    {
        // every card besides the thief is a wolf: a dealt thief finds no spare cards
        string? error = null;
        for (var seed = 0; seed < 40 && error is null; seed++)
        {
            var game = Lobby(3, 1, 4, 0).GameRoom;
            Werewolf.Theme.Tools.SetSeed(seed);
            error = game.DealRoles();
            if (error is null)
                IsFalse(Roles(game).OfType<Character_Thief>().Any());
        }
        IsNotNull(error);
        StringAssert.Contains(error, "Thief");
    }

    [TestMethod]
    public async Task TheThiefTakesASpareCard()
    {
        var runner = new Runner<Mode_Mode>().InitChars<Character_Thief>(1).InitChars<Character_Villager>(2);
        var game = runner.GameRoom;
        game.AutoFinishRounds = false;
        var thief = game.GetCharacter<Character_Thief>(0);
        thief.Spares = [typeof(Character_Wolf), typeof(Character_Villager)];
        var player = thief.Player!;
        await game.StartGameAsync();

        // a wolf card was seen by its default faction
        IsNotNull(thief.Labels.GetEffect<Label_SawWolfCard>());
        var voting = game.ExpectVoting<Voting_ThiefChoice>();
        var options = voting.Options.Select(x => x.option).OfType<RoleOption>().ToList();
        CollectionAssert.AreEqual(new[] { typeof(Character_Wolf), typeof(Character_Villager) }, options.Select(x => x.Role).ToArray());
        AreEqual("Wolf", options[0].Vars["role"]);
        var wolfId = voting.Options.Single(x => x.option is RoleOption { Role: var r } && r == typeof(Character_Wolf)).id;
        IsNull(voting.Vote(game, thief, wolfId));
        voting.FinishVoting(game);

        // the new role has no spare cards: they stay with the thief card
        var wolf = IsInstanceOfType<Character_Wolf>(player.Character);
        AreEqual(0L, wolf.Labels.GetEffect<Label_Took>()!.Member_count);
        AreEqual(2, thief.Spares.Count);
        CollectionAssert.AreEqual(new[] { typeof(Character_Thief), typeof(Character_Wolf) }, game.Users[player.Id].RolePath.ToArray());
    }

    [TestMethod]
    public async Task TheEndShowsTheSpareAndUnusedCards()
    {
        var runner = new Runner<Mode_Mode>().InitChars<Character_Thief>(1).InitChars<Character_Villager>(2);
        var game = runner.GameRoom;
        game.AutoFinishRounds = false;
        var thief = game.GetCharacter<Character_Thief>(0);
        thief.Spares = [typeof(Character_Villager), typeof(Character_Villager)];
        game.UnusedCards = [typeof(Character_Wolf)];
        var id = thief.Player!.Id;
        await game.StartGameAsync();
        AreEqual(0, game.UnusedCards.Count);
        await game.StopGameAsync(new Player[] { thief.Player! });

        AreEqual("Villager,Villager", string.Join(",", game.FinalSpares[id]));
        AreEqual("Wolf", string.Join(",", game.FinalUnused));
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            new Werewolf.Theme.Events.GameEnd().WriteContent(writer, game, game.Users[id].User);
            writer.WriteEndObject();
        }
        using var json = JsonDocument.Parse(stream.ToArray());
        AreEqual("Villager,Villager", string.Join(",", json.RootElement.GetProperty("spares").GetProperty(id.ToString()).EnumerateArray().Select(x => x.GetString())));
        AreEqual("Wolf", string.Join(",", json.RootElement.GetProperty("unused").EnumerateArray().Select(x => x.GetString())));
        // the next game starts without them
        await game.StartGameAsync();
        AreEqual(0, game.FinalSpares.Count);
    }

    private const string Scenario = """
        name: spares
        mode: Mode
        setup:
          players:
            - { name: thief, role: Thief, spares: [Villager, Wolf] }
            - { name: anna, role: Villager }
            - { name: ben, role: Villager }
          unused: Wolf
        steps:
          - do: start
            expect:
              scene: Steal
              votings: { ThiefChoice: open }
              labels: { thief: [SawWolfCard] }
          - do: { vote: ThiefChoice, by: thief, target: "role:Wolf" }
            expect:
              role: { thief: Wolf }
              faction: { thief: Wolves }
              # Hunt belongs to the game now: the wolf card came in this phase
              labels: { thief: [Hunts, SawWolfCard, Took] }
              seen: { anna: { thief: Wolf }, ben: { thief: Wolf } }
              votings: { ThiefChoice: closed }
              scene: none
              phase: none

        """;

    /// <summary>A scenario sets the spare and unused cards and votes for a role choice.</summary>
    [TestMethod]
    public async Task AScenarioSetsTheSpareCards()
        => await new ScenarioRunner(ScenarioParser.Parse("spares.yml", Scenario), typeof(Mode_Mode)).RunAsync();

    /// <summary>A player has no spare cards or as many as the role brings.</summary>
    [TestMethod]
    public async Task AWrongNumberOfSpareCardsFailsTheScenario()
    {
        var scenario = ScenarioParser.Parse("spares.yml", Scenario.Replace("spares: [Villager, Wolf]", "spares: [Villager]"));
        var error = await ThrowsAsync<ScenarioFailedException>(() => new ScenarioRunner(scenario, typeof(Mode_Mode)).RunAsync());
        StringAssert.Contains(error.Message, "thief has 1 spare cards, the role Thief brings 2");
    }

    /// <summary>A spare card must be a role of the mode.</summary>
    [TestMethod]
    public async Task AnUnknownSpareCardFailsTheScenario()
    {
        var scenario = ScenarioParser.Parse("spares.yml", Scenario.Replace("spares: [Villager, Wolf]", "spares: [Villager, Seer]"));
        var error = await ThrowsAsync<ScenarioFailedException>(() => new ScenarioRunner(scenario, typeof(Mode_Mode)).RunAsync());
        StringAssert.Contains(error.Message, "spare card of thief: role Seer doesn't exist");
    }
}
