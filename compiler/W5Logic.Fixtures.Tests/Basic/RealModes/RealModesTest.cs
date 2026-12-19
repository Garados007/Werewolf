using Test.Tools;
using Werewolf.Theme.Events;
using Werewolf.Theme.Labels;

namespace Test.Logic.Basic.RealModes;

/// <summary>
/// Two real modes of one group: each mode has its own class set in its namespace, and the code
/// of a mode is the branch its <c>#if</c> chose (no runtime check of the mode).
/// </summary>
[TestClass]
public class RealModesTest
{
    [TestMethod]
    public void EachModeHasItsOwnClasses()
    {
        AreNotEqual(typeof(Classic.Character_Villager), typeof(Lovers.Character_Villager));
        AreEqual("Test.Logic.Basic.RealModes.Mode_Classic", typeof(Mode_Classic).FullName);
        AreEqual("Test.Logic.Basic.RealModes.Lovers.Character_Lover", typeof(Lovers.Character_Lover).FullName);

        var classic = new Runner<Mode_Classic>().Mode;
        var lovers = new Runner<Mode_Lovers>().Mode;
        AreEqual("Villager Wolf", string.Join(" ", classic.GetCharacterNames()));
        AreEqual("Lover Villager Wolf", string.Join(" ", lovers.GetCharacterNames()));
        IsInstanceOfType<Classic.Character_Villager>(classic.CreateCharacter("Villager"));
        IsInstanceOfType<Lovers.Character_Villager>(lovers.CreateCharacter("Villager"));
        IsNull(classic.CreateCharacter("Lover"));
        AreEqual("Villager", lovers.GetCharacterName(typeof(Lovers.Character_Villager)));
        IsNull(lovers.GetCharacterName(typeof(Classic.Character_Villager)));
        // the scene has the same short id in both modes
        AreEqual(new Classic.Scene_Mark().LanguageId, new Lovers.Scene_Mark().LanguageId);
    }

    [TestMethod]
    public void AModeHasOnlyTheClassesItUses()
    {
        static Type? Find(string name)
            => typeof(Mode_Classic).Assembly.GetType($"Test.Logic.Basic.RealModes.{name}");
        // Classic has no lover and runs only the branch that marks
        IsNotNull(Find("Classic.Label_Marked"));
        IsNull(Find("Classic.Label_Kissed"));
        IsNull(Find("Classic.Character_Lover"));
        // Lovers runs only the branch that kisses
        IsNotNull(Find("Lovers.Label_Kissed"));
        IsNotNull(Find("Lovers.Character_Lover"));
        IsNull(Find("Lovers.Label_Marked"));
        // both use the phase, the scene and the voting
        foreach (var mode in new[] { "Classic", "Lovers" })
            foreach (var name in new[] { "Phase_Day", "Scene_Mark", "Voting_Wait", "Character_Villager", "Character_Wolf" })
                IsNotNull(Find($"{mode}.{name}"), $"{mode}.{name}");
    }

    [TestMethod]
    public async Task TheClassicModeRunsItsBranch()
    {
        var runner = new Runner<Mode_Classic>()
            .InitChars<Classic.Character_Villager>(1)
            .InitChars<Classic.Character_Wolf>(1);
        var game = runner.GameRoom;
        await game.StartGameAsync();
        IsInstanceOfType<Classic.Scene_Mark>(game.Phase?.CurrentScene);
        _ = game.ExpectVoting<Classic.Voting_Wait>();

        game.GetCharacter<Classic.Character_Villager>(0).ExpectLabel<ICharacterLabel, Classic.Label_Marked>();
        game.GetCharacter<Classic.Character_Wolf>(0).ExpectNoLabel<ICharacterLabel, Classic.Label_Marked>();
        IsTrue(runner.HasCapturedEvents<CoreNotification>(x => x.Message == "ClassicOnly"));
    }

    [TestMethod]
    public async Task TheLoversModeRunsItsBranch()
    {
        var runner = new Runner<Mode_Lovers>()
            .InitChars<Lovers.Character_Villager>(1)
            .InitChars<Lovers.Character_Lover>(1)
            .InitChars<Lovers.Character_Wolf>(1);
        var game = runner.GameRoom;
        await game.StartGameAsync();
        IsInstanceOfType<Lovers.Scene_Mark>(game.Phase?.CurrentScene);
        _ = game.ExpectVoting<Lovers.Voting_Wait>();

        game.GetCharacter<Lovers.Character_Villager>(0).ExpectLabel<ICharacterLabel, Lovers.Label_Kissed>();
        game.GetCharacter<Lovers.Character_Lover>(0).ExpectLabel<ICharacterLabel, Lovers.Label_Kissed>();
        game.GetCharacter<Lovers.Character_Wolf>(0).ExpectNoLabel<ICharacterLabel, Lovers.Label_Kissed>();
        IsFalse(runner.HasCapturedEvents<CoreNotification>(x => x.Message == "ClassicOnly"));
    }
}
