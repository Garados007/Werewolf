using Test.Logic.Basic.Seating.Mode;
using Test.Tools;
using Test.Tools.Scenarios;
using Werewolf.Theme;

namespace Test.Logic.Basic.Seating;

/// <summary>
/// <c>left_of</c>, <c>right_of</c> and <c>neighbours</c>: the nearest enabled characters in the
/// seating order, which is a circle (left = the next lower seat). The scene <c>Look</c> writes
/// them into the labels <c>Left</c>, <c>Right</c> and <c>Near</c> each time it starts.
/// </summary>
[TestClass]
public class SeatingTest
{
    /// <summary>A game of five players; returns the characters in the order of their seats.</summary>
    private static async Task<(GameRoom Game, Character[] Seats)> Start()
    {
        var runner = new Runner<Mode_Mode>().InitChars<Character_User>(5);
        var game = runner.GameRoom;
        await game.StartGameAsync();
        var seats = game.GameSeats.Select(x => game.TryGetRole(x)!).ToArray();
        AreEqual(5, seats.Length);
        return (game, seats);
    }

    private static Character? Left(Character character)
        => character.Labels.GetEffects<Label_Left>().SingleOrDefault()?.Member_who.Character;

    private static Character? Right(Character character)
        => character.Labels.GetEffects<Label_Right>().SingleOrDefault()?.Member_who.Character;

    private static long Near(Character character)
        => character.Labels.GetEffects<Label_Near>().Single().Member_count;

    /// <summary>
    /// Looks at the neighbours again: the next start of the phase runs <c>Look</c> (a single
    /// survivor ends the game right after it).
    /// </summary>
    private static void LookAgain(GameRoom game)
    {
        game.ClearVotings();
        game.NextScene();
    }

    [TestMethod]
    public void WithoutAGameNobodyHasASeat()
    {
        var runner = new Runner<Mode_Mode>().InitChars<Character_User>(3);
        var game = runner.GameRoom;
        var user = game.GetCharacter<Character_User>(0);
        IsTrue(Werewolf.Theme.Tools.LeftOf(game, user).IsT1);
        IsTrue(Werewolf.Theme.Tools.RightOf(game, user).IsT1);
        AreEqual(0, Werewolf.Theme.Tools.Neighbours(game, user).Count);
    }

    [TestMethod]
    public async Task TheSeatsFormACircle()
    {
        var (_, seats) = await Start();
        AreSame(seats[4], Left(seats[0]));
        AreSame(seats[1], Right(seats[0]));
        AreSame(seats[3], Left(seats[4]));
        AreSame(seats[0], Right(seats[4]));
        AreEqual(2L, Near(seats[2]));
    }

    [TestMethod]
    public async Task DisabledPlayersAreSkippedOnBothSides()
    {
        var (game, seats) = await Start();
        seats[1].Enabled = false;
        seats[4].Enabled = false;
        LookAgain(game);
        AreSame(seats[3], Left(seats[0]));
        AreSame(seats[2], Right(seats[0]));
        // a disabled character still has neighbours
        AreSame(seats[0], Left(seats[1]));
        AreSame(seats[2], Right(seats[1]));
        AreEqual(2L, Near(seats[1]));
    }

    [TestMethod]
    public async Task TwoLivingPlayersAreEachOthersOnlyNeighbour()
    {
        var (game, seats) = await Start();
        seats[2].Enabled = false;
        seats[3].Enabled = false;
        seats[4].Enabled = false;
        LookAgain(game);
        AreSame(seats[1], Left(seats[0]));
        AreSame(seats[1], Right(seats[0]));
        AreEqual(1L, Near(seats[0]));
        AreSame(seats[0], Left(seats[1]));
    }

    [TestMethod]
    public async Task TheLastLivingPlayerHasNoNeighbour()
    {
        var (game, seats) = await Start();
        for (var i = 1; i < seats.Length; i++)
            seats[i].Enabled = false;
        LookAgain(game);
        IsNull(Left(seats[0]));
        IsNull(Right(seats[0]));
        AreEqual(0L, Near(seats[0]));
        // a dead player looks past the others to the last one alive
        AreSame(seats[0], Left(seats[2]));
        AreSame(seats[0], Right(seats[2]));
        AreEqual(1L, Near(seats[2]));
    }

    private const string Scenario = """
        name: seating
        mode: Mode
        setup:
          config: { leader-plays: LEADER }
          players:
            - { name: alice, role: User }
            - { name: bob, role: User }
            - { name: carol, role: User }
        steps:
          - do: start
            expect:
              scene: Look
              votings: { Wait: open }
              seat: { alice: 1, bob: 2, carol: 3 }
              labels: { alice: [Left, Near, Right], bob: [Left, Near, Right], carol: [Left, Near, Right] }

        """;

    /// <summary>The order of <c>setup.players</c> is the seating order, with or without the leader.</summary>
    [TestMethod]
    [DataRow("true")]
    [DataRow("false")]
    public async Task TheScenarioPlayersSitInTheirOrder(string leaderPlays)
        => await new ScenarioRunner(ScenarioParser.Parse("seating.yml", Scenario.Replace("LEADER", leaderPlays)), typeof(Mode_Mode)).RunAsync();

    [TestMethod]
    public async Task AWrongSeatFailsTheScenario()
    {
        var e = await ThrowsAsync<ScenarioFailedException>(() => new ScenarioRunner(
            ScenarioParser.Parse("seating.yml", Scenario.Replace("LEADER", "true").Replace("bob: 2, carol: 3", "bob: 3, carol: 2")),
            typeof(Mode_Mode)).RunAsync());
        StringAssert.Contains(e.Message, "expected seat.bob = 3, actual 2");
    }
}
