using Test.Logic.Basic.Factions.Mode;
using Test.Tools;
using Werewolf.Theme;
using Werewolf.Theme.Labels;

namespace Test.Logic.Basic.Factions;

[TestClass]
public class FactionsTest
{
    private static async Task<GameRoom> Start()
    {
        var runner = new Runner<Mode_Mode>()
            .InitChars<Character_Villager>(1)
            .InitChars<Character_Turncoat>(1)
            .InitChars<Character_Wolf>(1)
            .InitChars<Character_Hermit>(1);
        await runner.GameRoom.StartGameAsync();
        return runner.GameRoom;
    }

    private static (bool Found, string? Id, Character[] Winner) Check(GameRoom game)
    {
        var found = new WinCondition().Check(game, out var winner, out var id);
        return (found, id, winner?.ToArray().Select(x => x.Character).ToArray() ?? []);
    }

    [TestMethod]
    public async Task ACharacterStartsWithTheFactionOfItsRole()
    {
        var game = await Start();
        var villager = game.GetCharacter<Character_Villager>();
        AreEqual(Faction_Village.Instance, villager.Faction);
        // inherited from the abstract base
        AreEqual(Faction_Village.Instance, game.GetCharacter<Character_Turncoat>().Faction);
        AreEqual(Faction_Wolves.Instance, game.GetCharacter<Character_Wolf>().Faction);
        AreEqual(Faction_Loner.Instance, game.GetCharacter<Character_Hermit>().Faction);
        IsTrue(game.Theme!.HasFactions);
        villager.ExpectLabel<ICharacterLabel, Label_FactionBeforeCreate>();
    }

    [TestMethod]
    public async Task TheBuiltInsReadTheFactions()
    {
        var game = await Start();
        var villager = game.GetCharacter<Character_Villager>();
        villager.ExpectLabel<ICharacterLabel, Label_FactionOfWorks>();
        villager.ExpectLabel<ICharacterLabel, Label_HasFactionWorks>();
        villager.ExpectLabel<ICharacterLabel, Label_FilterWorks>();
        villager.ExpectLabel<ICharacterLabel, Label_InWorks>();
        villager.ExpectLabel<ICharacterLabel, Label_Side>(filter: x => x.Member_side == Faction_Village.Instance);
    }

    [TestMethod]
    public async Task SetFactionChangesTheFaction()
    {
        var game = await Start();
        game.NextScene();
        IsInstanceOfType<Scene_Turn>(game.Phase?.CurrentScene);
        AreEqual(Faction_Wolves.Instance, game.GetCharacter<Character_Turncoat>().Faction);
        // the role stays
        IsInstanceOfType<Character_Turncoat>(game.GetCharacter<Character_Turncoat>());
    }

    [TestMethod]
    public async Task AFactionWinsWhenOnlyItsMembersAreAliveAndTheDeadMembersWinToo()
    {
        var game = await Start();
        var villager = game.GetCharacter<Character_Villager>();
        var turncoat = game.GetCharacter<Character_Turncoat>();
        var wolf = game.GetCharacter<Character_Wolf>();
        var hermit = game.GetCharacter<Character_Hermit>();
        AreEqual(false, Check(game).Found);

        // the hermit (a faction without a win) still blocks the village
        wolf.Enabled = false;
        AreEqual(false, Check(game).Found);

        hermit.Enabled = false;
        var (found, id, winner) = Check(game);
        IsTrue(found);
        AreEqual("VillageWins", id);
        CollectionAssert.AreEquivalent(new Character[] { villager, turncoat }, winner);
    }

    [TestMethod]
    public async Task FuncWinnerChangesTheWinnersOfAShorthand()
    {
        var game = await Start();
        game.NextScene();
        var villager = game.GetCharacter<Character_Villager>();
        var turncoat = game.GetCharacter<Character_Turncoat>();
        var wolf = game.GetCharacter<Character_Wolf>();
        var hermit = game.GetCharacter<Character_Hermit>();
        villager.Enabled = false;
        hermit.Enabled = false;
        // the turncoat joined the wolves; the dead hermit is added by `func winner`
        var (found, id, winner) = Check(game);
        IsTrue(found);
        AreEqual("WolvesWin", id);
        CollectionAssert.AreEquivalent(new Character[] { turncoat, wolf, hermit }, winner);
    }

    [TestMethod]
    public async Task TheEngineFallbackIsOffInAModeWithFactions()
    {
        var game = await Start();
        // only the hermit is alive: without factions the engine would end the game with them as
        // the winner; with factions only the wins of the mode decide
        game.GetCharacter<Character_Villager>().Enabled = false;
        game.GetCharacter<Character_Turncoat>().Enabled = false;
        game.GetCharacter<Character_Wolf>().Enabled = false;
        AreEqual(false, Check(game).Found);
        // nobody alive: only the mode's own win for that ends the game, without a winner
        game.GetCharacter<Character_Hermit>().Enabled = false;
        var (found, id, winner) = Check(game);
        IsTrue(found);
        AreEqual("Empty", id);
        AreEqual(0, winner.Length);
    }

    [TestMethod]
    public async Task TheWinnerOfAGameKeepsTheNameOfTheWin()
    {
        var game = await Start();
        game.GetCharacter<Character_Villager>().Enabled = false;
        game.GetCharacter<Character_Hermit>().Enabled = false;
        // the turncoat joins the wolves when the next scene starts, then the wins are checked
        game.NextScene();
        IsNull(game.Phase);
        AreEqual("WolvesWin", game.Winner?.win);
        game.ExpectWinner(
            game.GetCharacter<Character_Turncoat>(),
            game.GetCharacter<Character_Wolf>(),
            game.GetCharacter<Character_Hermit>());
    }
}
