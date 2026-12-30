using System.Text.Json;
using Test.Tools;
using Werewolf.Theme;
using Werewolf.User;
using Plain = Test.Logic.Basic.ModeSettings.Plain;

namespace Test.Logic.Basic.ModeSettings;

/// <summary>The settings as the lobby sends and receives them (JSON).</summary>
[TestClass]
public class LobbyTest
{
    private static Dictionary<string, JsonElement> Json(string text)
        => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(text)!;

    [TestMethod]
    public void TheLobbyValuesAreReadWithTheirTypes()
    {
        var runner = new Runner<Mode_Plain>().InitChars<Plain.Character_Player>(2);
        var game = runner.GameRoom;
        var player = game.Users.Keys.First(x => x != game.Leader);
        var error = game.Theme!.ReadSettings(Json($$"""
            { "greet": false, "rounds": 7, "offset": -9, "title": "Xy", "length": "Long", "chosen": "{{player}}" }
            """), game, out var values);
        IsNull(error);
        var dict = values.ToDictionary(x => x.Key, x => x.Value);
        AreEqual(false, dict["greet"]);
        AreEqual(7L, dict["rounds"]);
        AreEqual(-9L, dict["offset"]);
        AreEqual("Xy", dict["title"]);
        AreEqual("Long", dict["length"]);
        AreEqual(player, dict["chosen"]);

        IsNull(game.Theme.ReadSettings(Json("""{ "chosen": null }"""), game, out values));
        IsNull(values.Single().Value);
    }

    [TestMethod]
    [DataRow("""{ "greet": 1 }""")]
    [DataRow("""{ "rounds": true }""")]
    [DataRow("""{ "rounds": 2.5 }""")]
    [DataRow("""{ "rounds": 11 }""")]
    [DataRow("""{ "rounds": "3" }""")]
    [DataRow("""{ "title": "lower" }""")]
    [DataRow("""{ "length": "Medium" }""")]
    [DataRow("""{ "length": null }""")]
    [DataRow("""{ "chosen": "no id" }""")]
    [DataRow("""{ "chosen": "0123456789abcdef01234567" }""")]
    [DataRow("""{ "unknown": true }""")]
    public void AWrongLobbyValueIsAnError(string json)
    {
        var game = new Runner<Mode_Plain>().InitChars<Plain.Character_Player>(2).GameRoom;
        IsNotNull(game.Theme!.ReadSettings(Json(json), game, out _));
    }

    [TestMethod]
    public void TheValuesAreWrittenForTheLobby()
    {
        var runner = new Runner<Mode_Plain>().InitChars<Plain.Character_Player>(2);
        var game = runner.GameRoom;
        var player = game.Users.Keys.First(x => x != game.Leader);
        game.SetModeSetting("chosen", player);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            ModeSetting.WriteValues(writer, game);
            writer.WriteEndObject();
        }
        using var json = JsonDocument.Parse(stream.ToArray());
        var settings = json.RootElement.GetProperty("settings");
        AreEqual(true, settings.GetProperty("greet").GetBoolean());
        AreEqual(3, settings.GetProperty("rounds").GetInt64());
        AreEqual("Abc", settings.GetProperty("title").GetString());
        AreEqual("Short", settings.GetProperty("length").GetString());
        AreEqual(player.ToString(), settings.GetProperty("chosen").GetString());

        // what is written can be read again
        IsNull(game.Theme!.ReadSettings(settings.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.Clone()), game, out _));
    }

    [TestMethod]
    public void ASettingChangeCorrectsTheRoleCounts()
    {
        var game = new Runner<Mode_Plain>().GameRoom;
        game.SetModeSetting("rounds", 5L);
        game.RoleConfiguration["Limited"] = 4;
        IsFalse(game.CorrectRoleCounts());
        AreEqual(4, game.RoleConfiguration["Limited"]);
        game.SetModeSetting("rounds", 3L);
        IsTrue(game.CorrectRoleCounts());
        AreEqual(0, game.RoleConfiguration["Limited"]);
    }

    [TestMethod]
    public void AChosenPlayerWhoStopsPlayingIsCleared()
    {
        var runner = new Runner<Mode_Plain>().InitChars<Plain.Character_Player>(3);
        var game = runner.GameRoom;
        game.LeaderIsPlayer = true;
        game.SetModeSetting("chosen", game.Leader);
        IsFalse(game.ClearInvalidCharacterSettings());
        AreEqual(game.Leader, game.ModeSettings["chosen"]);

        game.LeaderIsPlayer = false;
        IsTrue(game.ClearInvalidCharacterSettings());
        IsNull(game.ModeSettings["chosen"]);

        var other = game.Users.Values.First(x => x.User.Id != game.Leader).User;
        game.SetModeSetting("chosen", other.Id);
        IsTrue(game.RemoveParticipant(other));
        IsNull(game.ModeSettings["chosen"]);
    }
}
