using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme;
using Werewolf.Theme.Events;

namespace Test.Logic.Engine;

/// <summary>
/// The end of a game tells every player the winners, the name of the win and the faction of each
/// player at the end, so the end screen can show the win text and color the players.
/// </summary>
[TestClass]
public class GameEndEventTest
{
    private static JsonElement Write(GameRoom game)
    {
        using var m = new MemoryStream();
        using (var writer = new Utf8JsonWriter(m))
        {
            writer.WriteStartObject();
            new GameEnd().WriteContent(writer, game, game.Users.First().Value.User);
            writer.WriteEndObject();
        }
        using var json = JsonDocument.Parse(m.ToArray());
        return json.RootElement.Clone();
    }

    [TestMethod]
    public async Task TheEndOfAGameSendsTheWinAndTheFactions()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill = room.GetCharacter<Character_Villager>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);
        var villId = room.TryGetId(vill)!.Value;
        var wolfId = room.TryGetId(wolf)!.Value;

        await room.StartGameAsync();
        // while the game runs there is no result
        var running = Write(room);
        AreEqual(JsonValueKind.Null, running.GetProperty("winner").ValueKind);
        AreEqual(JsonValueKind.Null, running.GetProperty("win").ValueKind);
        AreEqual(0, running.GetProperty("factions").EnumerateObject().Count());

        var voting = room.ExpectVoting<Voting_Werewolf_SelectTarget>();
        IsNull(voting.Vote(room, wolf, vill));
        voting.FinishVoting(room);
        room.Continue();
        room.ExpectWinner(wolf);

        var end = Write(room);
        CollectionAssert.AreEqual(new[] { (string)wolfId },
            end.GetProperty("winner").EnumerateArray().Select(x => x.GetString()).ToArray());
        AreEqual("OnlyWolves", end.GetProperty("win").GetString());
        var factions = end.GetProperty("factions");
        AreEqual("Village", factions.GetProperty(villId).GetString());
        AreEqual("Wolves", factions.GetProperty(wolfId).GetString());
    }

    [TestMethod]
    public async Task TheFactionsOfTheNextGameStaySecretUntilItStarts()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        var vill = room.GetCharacter<Character_Villager>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);
        var villId = room.TryGetId(vill)!.Value;
        var wolfId = room.TryGetId(wolf)!.Value;
        await room.StartGameAsync();
        var voting = room.ExpectVoting<Voting_Werewolf_SelectTarget>();
        IsNull(voting.Vote(room, wolf, vill));
        voting.FinishVoting(room);
        room.Continue();
        room.ExpectWinner(wolf);

        // the roles of the next game are dealt (swapped), but the game doesn't start
        room.Users[villId].Character = room.Theme!.CreateCharacter("Werewolf");
        room.Users[wolfId].Character = room.Theme.CreateCharacter("Villager");
        var factions = Write(room).GetProperty("factions");
        AreEqual("Village", factions.GetProperty(villId).GetString());
        AreEqual("Wolves", factions.GetProperty(wolfId).GetString());

        // a new game clears the result
        await room.StartGameAsync();
        AreEqual(0, Write(room).GetProperty("factions").EnumerateObject().Count());
    }

    [TestMethod]
    public async Task AStoppedGameHasNoResult()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        await room.StartGameAsync();
        await room.StopGameAsync(null);
        var end = Write(room);
        AreEqual(JsonValueKind.Null, end.GetProperty("winner").ValueKind);
        AreEqual(JsonValueKind.Null, end.GetProperty("win").ValueKind);
        AreEqual(0, end.GetProperty("factions").EnumerateObject().Count());
    }
}
