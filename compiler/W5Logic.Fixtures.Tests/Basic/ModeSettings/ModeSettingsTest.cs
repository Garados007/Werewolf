using MongoDB.Bson;
using Test.Logic.Basic.ModeSettings;
using Test.Tools;
using Werewolf.Theme;
using Werewolf.Theme.Labels;
using Werewolf.User;
using Changed = Test.Logic.Basic.ModeSettings.Changed;
using Plain = Test.Logic.Basic.ModeSettings.Plain;

namespace Test.Logic.Basic.ModeSettings;

[TestClass]
public class ModeSettingsTest
{
    private static Runner<Mode_Plain> Plain(int players = 2)
        => new Runner<Mode_Plain>().InitChars<Plain.Character_Player>(players);

    private static UserId UserOf(GameRoom game, Character character)
        => game.Users.Values.First(x => x.Character == character).User.Id;

    [TestMethod]
    public void TheModesListTheirSettingsWithTheInheritedOnesAndTheirDefaults()
    {
        var plain = new Runner<Mode_Plain>().GameRoom;
        CollectionAssert.AreEqual(
            new[] { "greet", "rounds", "offset", "title", "length", "chosen", "extra" },
            plain.Theme!.GetSettings().Select(x => x.Name).ToArray());
        var rounds = plain.Theme.GetSettings().First(x => x.Name == "rounds");
        AreEqual(ModeSettingType.Int, rounds.Type);
        AreEqual(1L, rounds.Min);
        AreEqual(10L, rounds.Max);
        var offset = plain.Theme.GetSettings().First(x => x.Name == "offset");
        IsNull(offset.Min);
        AreEqual(5L, offset.Max);
        CollectionAssert.AreEqual(new[] { "Short", "Long" }, plain.Theme.GetSettings().First(x => x.Name == "length").Options.ToArray());
        CollectionAssert.AreEqual(new[] { "^[A-Z]", "[a-z]$" }, plain.Theme.GetSettings().First(x => x.Name == "title").Patterns.ToArray());

        // a new lobby has the defaults
        AreEqual(true, plain.ModeSettings["greet"]);
        AreEqual(3L, plain.ModeSettings["rounds"]);
        AreEqual(-2L, plain.ModeSettings["offset"]);
        AreEqual("Abc", plain.ModeSettings["title"]);
        AreEqual("Short", plain.ModeSettings["length"]);
        IsNull(plain.ModeSettings["chosen"]);
        AreEqual(false, plain.ModeSettings["extra"]);

        // a derived mode changes defaults and has no setting `extra`
        var changed = new Runner<Mode_Changed>().GameRoom;
        AreEqual(5L, changed.ModeSettings["rounds"]);
        AreEqual("Long", changed.ModeSettings["length"]);
        IsFalse(changed.ModeSettings.ContainsKey("extra"));
    }

    [TestMethod]
    public async Task TheLogicReadsTheDefaults()
    {
        var runner = Plain();
        await runner.GameRoom.StartGameAsync();
        foreach (var character in runner.GameRoom.AllCharacters)
        {
            character.ExpectLabel<ICharacterLabel, Plain.Label_Greeted>();
            character.ExpectLabel<ICharacterLabel, Plain.Label_Values>(filter: x => x.Member_rounds == 3 && x.Member_offset == -2 && x.Member_title == "Abc");
            character.ExpectNoLabel<ICharacterLabel, Plain.Label_LongGame>();
            character.ExpectNoLabel<ICharacterLabel, Plain.Label_Extra>();
            character.ExpectNoLabel<ICharacterLabel, Plain.Label_Chosen>();
        }
    }

    [TestMethod]
    public async Task TheLogicReadsTheChosenValues()
    {
        var runner = Plain();
        var game = runner.GameRoom;
        var chosen = game.Users.Values.First(x => x.Character is not null);
        game.SetModeSetting("greet", false);
        game.SetModeSetting("rounds", 7L);
        game.SetModeSetting("offset", -100L);
        game.SetModeSetting("title", "Xyz");
        game.SetModeSetting("length", "Long");
        game.SetModeSetting("extra", true);
        game.SetModeSetting("chosen", chosen.User.Id);
        AreEqual(0, game.Theme!.ValidateSettings(game.ModeSettings, game).Count());

        await game.StartGameAsync();
        foreach (var character in game.AllCharacters)
        {
            character.ExpectNoLabel<ICharacterLabel, Plain.Label_Greeted>();
            character.ExpectLabel<ICharacterLabel, Plain.Label_Values>(filter: x => x.Member_rounds == 7 && x.Member_offset == -100 && x.Member_title == "Xyz");
            character.ExpectLabel<ICharacterLabel, Plain.Label_LongGame>();
            character.ExpectLabel<ICharacterLabel, Plain.Label_Extra>();
            if (UserOf(game, character) == chosen.User.Id)
                character.ExpectLabel<ICharacterLabel, Plain.Label_Chosen>();
            else character.ExpectNoLabel<ICharacterLabel, Plain.Label_Chosen>();
        }
    }

    [TestMethod]
    public async Task TheRunnerSetsCheckedSettings()
    {
        var runner = new Runner<Mode_Changed>().InitChars<Changed.Character_Player>(2)
            .Setting("rounds", 4)
            .Setting("greet", false);
        _ = Throws<AssertFailedException>(() => runner.Setting("rounds", 11));
        _ = Throws<AssertFailedException>(() => runner.Setting("color", "red"));
        await runner.GameRoom.StartGameAsync();
        foreach (var character in runner.GameRoom.AllCharacters)
        {
            character.ExpectLabel<ICharacterLabel, Changed.Label_Values>(filter: x => x.Member_rounds == 4);
            character.ExpectNoLabel<ICharacterLabel, Changed.Label_Greeted>();
        }
    }

    [TestMethod]
    public async Task ADerivedModeUsesItsOwnDefaults()
    {
        var runner = new Runner<Mode_Changed>().InitChars<Changed.Character_Player>(2);
        await runner.GameRoom.StartGameAsync();
        foreach (var character in runner.GameRoom.AllCharacters)
        {
            character.ExpectLabel<ICharacterLabel, Changed.Label_Values>(filter: x => x.Member_rounds == 5);
            character.ExpectLabel<ICharacterLabel, Changed.Label_LongGame>();
        }
    }

    [TestMethod]
    public void AValueFunctionReadsTheSettings()
    {
        var runner = Plain();
        var game = runner.GameRoom;
        var (viewer, viewed) = (game.AllCharacters.First(), game.AllCharacters.Last());
        AreEqual(typeof(Plain.Character_Player), viewed.ViewRole(game, viewer));
        game.SetModeSetting("greet", false);
        AreEqual(typeof(Plain.Character_Unknown), viewed.ViewRole(game, viewer));
    }

    [TestMethod]
    public void ValidUsageReadsTheSettings()
    {
        var game = new Runner<Mode_Plain>().GameRoom;
        var count = 4;
        IsFalse(game.Theme!.CheckRoleUsage("Limited", ref count, 0, out _));
        AreEqual(0, count);
        game.SetModeSetting("rounds", 5L);
        count = 4;
        IsTrue(game.Theme.CheckRoleUsage("Limited", ref count, 0, out var error), error);
        AreEqual(4, count);
    }

    [TestMethod]
    public void TheValuesAreValidated()
    {
        var runner = Plain();
        var game = runner.GameRoom;
        string[] Errors(string name, object? value)
        {
            var values = game.Theme!.DefaultSettings();
            values[name] = value;
            return [.. game.Theme.ValidateSettings(values, game)];
        }
        AreEqual(0, Errors("rounds", 10L).Length);
        AreEqual(1, Errors("rounds", 11L).Length);
        AreEqual(1, Errors("rounds", 0L).Length);
        AreEqual(1, Errors("rounds", "3").Length);
        AreEqual(0, Errors("offset", long.MinValue).Length);
        AreEqual(1, Errors("offset", 6L).Length);
        AreEqual(1, Errors("greet", 1L).Length);
        // every pattern must match
        AreEqual(0, Errors("title", "Ab").Length);
        AreEqual(1, Errors("title", "abc").Length);
        AreEqual(1, Errors("title", "ABC").Length);
        AreEqual(1, Errors("title", "A" + new string('b', ModeSetting.MaxTextLength)).Length);
        AreEqual(1, Errors("length", "Medium").Length);
        AreEqual(1, Errors("length", null).Length);
        // a character setting names a playing member of the group
        AreEqual(0, Errors("chosen", null).Length);
        AreEqual(0, Errors("chosen", game.Users.Keys.First(x => x != game.Leader)).Length);
        AreEqual(1, Errors("chosen", new UserId(ObjectId.GenerateNewId())).Length);
        AreEqual(1, Errors("chosen", game.Leader).Length);
        AreEqual(1, Errors("chosen", "someone").Length);

        var missing = game.Theme!.DefaultSettings();
        _ = missing.Remove("greet");
        missing["unknown"] = true;
        AreEqual(2, game.Theme.ValidateSettings(missing, game).Count());
    }

    [TestMethod]
    public void ANewModeResetsTheSettings()
    {
        var runner = Plain();
        var game = runner.GameRoom;
        game.SetModeSetting("rounds", 9L);
        game.Theme = new Mode_Changed(game, game.Theme!.Users);
        AreEqual(5L, game.ModeSettings["rounds"]);
        IsFalse(game.ModeSettings.ContainsKey("extra"));
        game.Theme = null;
        AreEqual(0, game.ModeSettings.Count);
    }
}
