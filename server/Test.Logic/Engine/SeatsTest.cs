using System.Linq;
using System.Threading.Tasks;
using Test.Tools;
using Test.Tools.User;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme;
using Werewolf.Theme.Events;
using Werewolf.User;

namespace Test.Logic.Engine;

/// <summary>
/// The seating order of a room (<see cref="GameRoom.Seats"/>): users sit in the order they
/// joined, the leader who doesn't play has no seat, <see cref="GameRoom.MoveSeat"/> changes the
/// order only in the lobby, and the start of a game freezes the seat numbers.
/// </summary>
[TestClass]
public class SeatsTest
{
    private static (Runner<Mode_BasicWerewolf> Runner, UserId Leader, UserId A, UserId B, UserId C) Lobby()
    {
        var runner = new Runner<Mode_BasicWerewolf>().DefaultConfig();
        var game = runner.GameRoom;
        game.LeaderIsPlayer = false;
        return (runner, game.Leader, runner.AddUser().Id, runner.AddUser().Id, runner.AddUser().Id);
    }

    [TestMethod]
    public void UsersSitInTheOrderTheyJoined()
    {
        var (runner, leader, a, b, c) = Lobby();
        var game = runner.GameRoom;
        CollectionAssert.AreEqual(new[] { a, b, c }, game.Seats.ToArray());
        // the leader who plays sits where they joined: first
        game.LeaderIsPlayer = true;
        CollectionAssert.AreEqual(new[] { leader, a, b, c }, game.Seats.ToArray());
        game.LeaderIsPlayer = false;
        CollectionAssert.AreEqual(new[] { a, b, c }, game.Seats.ToArray());
    }

    [TestMethod]
    public void TheLeaderMovesEveryPlayer()
    {
        var (runner, leader, a, b, c) = Lobby();
        var game = runner.GameRoom;
        runner.CollectEvent<SeatsChanged>();
        AreEqual(MoveSeatResult.Moved, game.MoveSeat(leader, c, a));
        CollectionAssert.AreEqual(new[] { c, a, b }, game.Seats.ToArray());
        IsTrue(runner.HasCapturedEvents<SeatsChanged>());
        AreEqual(MoveSeatResult.Moved, game.MoveSeat(leader, c, null));
        CollectionAssert.AreEqual(new[] { a, b, c }, game.Seats.ToArray());
        AreEqual(MoveSeatResult.Moved, game.MoveSeat(leader, a, c));
        CollectionAssert.AreEqual(new[] { b, a, c }, game.Seats.ToArray());
        // moving before oneself changes nothing
        AreEqual(MoveSeatResult.Moved, game.MoveSeat(leader, a, a));
        CollectionAssert.AreEqual(new[] { b, a, c }, game.Seats.ToArray());
    }

    [TestMethod]
    public void APlayerMovesOnlyThemself()
    {
        var (runner, _, a, b, c) = Lobby();
        var game = runner.GameRoom;
        AreEqual(MoveSeatResult.Moved, game.MoveSeat(b, b, a));
        CollectionAssert.AreEqual(new[] { b, a, c }, game.Seats.ToArray());
        AreEqual(MoveSeatResult.NotYourSeat, game.MoveSeat(b, c, a));
        CollectionAssert.AreEqual(new[] { b, a, c }, game.Seats.ToArray());
    }

    [TestMethod]
    public void ALeaderWhoPlaysMovesTheirOwnSeat()
    {
        var (runner, leader, a, b, c) = Lobby();
        var game = runner.GameRoom;
        game.LeaderIsPlayer = true;
        AreEqual(MoveSeatResult.Moved, game.MoveSeat(leader, leader, null));
        CollectionAssert.AreEqual(new[] { a, b, c, leader }, game.Seats.ToArray());
        // the leader keeps that place when they stop and start playing again
        game.LeaderIsPlayer = false;
        AreEqual(MoveSeatResult.Moved, game.MoveSeat(leader, c, a));
        game.LeaderIsPlayer = true;
        CollectionAssert.AreEqual(new[] { c, a, b, leader }, game.Seats.ToArray());
    }

    [TestMethod]
    public void UnknownUsersAndTheLeaderWithoutASeatAreRejected()
    {
        var (runner, leader, a, _, _) = Lobby();
        var game = runner.GameRoom;
        var stranger = new TestUserFactory().NewUser().Id;
        AreEqual(MoveSeatResult.NoSeat, game.MoveSeat(leader, stranger, null));
        AreEqual(MoveSeatResult.TargetHasNoSeat, game.MoveSeat(leader, a, stranger));
        // the leader who doesn't play has no seat, neither to move nor as a target
        AreEqual(MoveSeatResult.NoSeat, game.MoveSeat(leader, leader, a));
        AreEqual(MoveSeatResult.TargetHasNoSeat, game.MoveSeat(leader, a, leader));
    }

    [TestMethod]
    public void ALeavingUserFreesTheSeat()
    {
        var (runner, _, a, b, c) = Lobby();
        var game = runner.GameRoom;
        IsTrue(game.RemoveParticipant(game.Users[b].User));
        CollectionAssert.AreEqual(new[] { a, c }, game.Seats.ToArray());
        var d = runner.AddUser().Id;
        CollectionAssert.AreEqual(new[] { a, c, d }, game.Seats.ToArray());
    }

    [TestMethod]
    public void ANewLeaderWhoDoesNotPlayLeavesTheSeats()
    {
        var (runner, leader, a, b, c) = Lobby();
        var game = runner.GameRoom;
        game.Leader = b;
        // the old leader plays now and keeps the seat they got when the room was created
        CollectionAssert.AreEqual(new[] { leader, a, c }, game.Seats.ToArray());
    }

    [TestMethod]
    public async Task TheSeatsAreFrozenDuringTheGame()
    {
        var runner = new Runner<Mode_BasicWerewolf>().DefaultConfig();
        var game = runner.GameRoom;
        game.LeaderIsPlayer = false;
        _ = runner.InitChars<Character_Villager>(3).InitChars<Character_Werewolf>(1);
        var seats = game.Seats.ToArray();
        AreEqual(4, seats.Length);
        AreEqual(MoveSeatResult.Moved, game.MoveSeat(game.Leader, seats[3], seats[0]));
        seats = game.Seats.ToArray();

        await game.StartGameAsync();
        CollectionAssert.AreEqual(seats, game.GameSeats.ToArray());
        CollectionAssert.AreEqual(seats, game.Seats.ToArray());
        for (var i = 0; i < seats.Length; i++)
            AreEqual(i + 1, game.SeatOf(seats[i]));
        IsNull(game.SeatOf(game.Leader));
        AreEqual(MoveSeatResult.NotInLobby, game.MoveSeat(game.Leader, seats[0], null));
        CollectionAssert.AreEqual(seats, game.Seats.ToArray());

        // a player who leaves keeps the seat for the rest of the game; a new user gets none
        IsTrue(game.RemoveParticipant(game.Users[seats[1]].User));
        var late = runner.AddUser().Id;
        CollectionAssert.AreEqual(seats, game.Seats.ToArray());
        IsNull(game.SeatOf(late));

        // the game data and SeatsChanged send the frozen order
        using (var stream = new System.IO.MemoryStream())
        {
            using (var writer = new System.Text.Json.Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                new SeatsChanged().WriteContent(writer, game, game.Users[game.Leader].User);
                writer.WriteEndObject();
            }
            using var json = System.Text.Json.JsonDocument.Parse(stream.ToArray());
            CollectionAssert.AreEqual(seats.Select(x => x.ToString()).ToArray(),
                json.RootElement.GetProperty("seats").EnumerateArray().Select(x => x.GetString()).ToArray());
        }

        // after the game the lobby order is back, and the numbers of the last game stay
        await game.StopGameAsync(null);
        CollectionAssert.AreEqual(new[] { seats[0], seats[2], seats[3], late }, game.Seats.ToArray());
        AreEqual(3, game.SeatOf(seats[2]));
    }
}
