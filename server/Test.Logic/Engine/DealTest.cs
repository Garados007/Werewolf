using System.Linq;
using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme;

namespace Test.Logic.Engine;

/// <summary>
/// The engine deals the roles of the room configuration in the seat order with the seeded random
/// numbers of <see cref="Werewolf.Theme.Tools"/>. The spare cards are tested with the fixture <c>Basic/Spares</c>.
/// </summary>
[TestClass]
public class DealTest
{
    [TestCleanup]
    public void Cleanup() => Werewolf.Theme.Tools.ResetSeed();

    private static Runner<Mode_BasicWerewolf> Lobby(int players)
    {
        var runner = new Runner<Mode_BasicWerewolf>();
        runner.GameRoom.LeaderIsPlayer = true;
        runner.InitUser(players);
        var config = runner.GameRoom.RoleConfiguration;
        config["Werewolf"] = 2;
        config["Witch"] = 1;
        config["Villager"] = players - 3;
        return runner;
    }

    private static string[] Roles(GameRoom game)
        => [.. game.Seats.Select(x => game.Users[x].Character?.GetType().Name ?? "-")];

    [TestMethod]
    public void EveryPlayerGetsOneCardOfTheConfiguration()
    {
        var game = Lobby(7).GameRoom;
        IsTrue(game.FullConfiguration);
        AreEqual(7, game.CardCount);
        IsNull(game.DealRoles());
        var roles = Roles(game);
        AreEqual(2, roles.Count(x => x == nameof(Character_Werewolf)));
        AreEqual(1, roles.Count(x => x == nameof(Character_Witch)));
        AreEqual(4, roles.Count(x => x == nameof(Character_Villager)));
        AreEqual(0, game.UnusedCards.Count);
        IsTrue(game.Seats.All(x => game.Users[x].Character!.Spares.Count == 0));
    }

    [TestMethod]
    public void TheSameSeedDealsTheSameRoles()
    {
        var game = Lobby(8).GameRoom;
        Werewolf.Theme.Tools.SetSeed(42);
        IsNull(game.DealRoles());
        var first = Roles(game);
        Werewolf.Theme.Tools.SetSeed(42);
        IsNull(game.DealRoles());
        CollectionAssert.AreEqual(first, Roles(game));
        // another seed deals differently at some point
        var differs = Enumerable.Range(0, 20).Any(seed =>
        {
            Werewolf.Theme.Tools.SetSeed(seed);
            _ = game.DealRoles();
            return !first.SequenceEqual(Roles(game));
        });
        IsTrue(differs);
    }

    [TestMethod]
    public void TheDealFollowsTheSeats()
    {
        var game = Lobby(6).GameRoom;
        Werewolf.Theme.Tools.SetSeed(7);
        IsNull(game.DealRoles());
        var first = Roles(game);
        // the first player moves to the end: the same seed gives the same cards per seat
        var seats = game.Seats;
        AreEqual(MoveSeatResult.Moved, game.MoveSeat(game.Leader, seats[0], null));
        Werewolf.Theme.Tools.SetSeed(7);
        IsNull(game.DealRoles());
        CollectionAssert.AreEqual(first, Roles(game));
        AreEqual(first[0], game.Users[seats[1]].Character!.GetType().Name);
    }

    [TestMethod]
    public void AWrongNumberOfCardsIsAnError()
    {
        var game = Lobby(6).GameRoom;
        game.RoleConfiguration["Villager"] = 2;
        IsFalse(game.FullConfiguration);
        IsNotNull(game.DealRoles());
        IsTrue(game.Seats.All(x => game.Users[x].Character is null));
    }
}
