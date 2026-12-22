using Test.Logic.Basic.Templates.Mode;
using Test.Tools;
using Werewolf.Theme.Events;
using Werewolf.Theme.Labels;

namespace Test.Logic.Basic.Templates;

/// <summary>Template functions: inlined calls, their arguments and where they are looked up.</summary>
[TestClass]
public class TemplatesTest
{
    private static async Task<(Dictionary<string, long> Ints, int Marked, int Looped)> Run()
    {
        var runner = new Runner<Mode_Mode>().InitChars<Character_User>(3);
        var game = runner.GameRoom;
        await game.StartGameAsync();
        IsInstanceOfType<Scene_Check>(game.Phase?.CurrentScene);
        var ints = game.Labels.GetEffects().OfType<Label_Int>().ToDictionary(x => x.Member_name, x => x.Member_value);
        var marked = game.AllCharacters.Count(x => x.Labels.GetEffect<Label_Marked>() is not null);
        var looped = game.AllCharacters.Count(x => x.Labels.GetEffect<Label_Looped>() is not null);
        return (ints, marked, looped);
    }

    [TestMethod]
    public async Task CallsInExpressions()
    {
        var (ints, _, _) = await Run();
        AreEqual(3L, ints["inc"]);
        AreEqual(1002L, ints["Inc"]);
        AreEqual(6L, ints["double"]);
        AreEqual(7L, ints["named"]);
        AreEqual(6L, ints["nested"]);
        AreEqual(10L, ints["block"]);
    }

    [TestMethod]
    public async Task APipeCallsTheTemplateForEachElement()
    {
        var runner = new Runner<Mode_Mode>().InitChars<Character_User>(3);
        var game = runner.GameRoom;
        await game.StartGameAsync();
        var ints = game.Labels.GetEffects().OfType<Label_Int>().ToDictionary(x => x.Member_name, x => x.Member_value);
        // { 2, 5 } | #inc() | #double() is { 6, 12 }
        AreEqual(6L, ints["pipe"]);
        AreEqual(2L, ints["pipe length"]);
        AreEqual(1L, ints["pipe argument"]);
        // one user is marked: the pipe gives a value for each user, the call for one user
        AreEqual(1L, ints["pipe then filter"]);
        AreEqual(1L, ints["single"]);
        // `#tick(label Each)` is computed for each element: it marks a user each time
        AreEqual(3L, ints["per element"]);
        AreEqual(3, game.AllCharacters.Count(x => x.Labels.GetEffect<Label_Each>() is not null));
        // a template without a value: a loop that marks every user
        AreEqual(3, game.AllCharacters.Count(x => x.Labels.GetEffect<Label_Mapped>() is not null));
    }

    [TestMethod]
    public async Task TheVariablesOfATemplateAreItsOwn()
    {
        var (ints, _, _) = await Run();
        AreEqual(4L, ints["hygiene"]);
        // `let $s` of the template doesn't assign `$s` of the caller
        AreEqual(5L, ints["s"]);
        // a variable that the template doesn't declare is the one of the caller
        AreEqual(12L, ints["free"]);
    }

    [TestMethod]
    public async Task TemplatesAreLookedUpInTheElementItsBasesAndTheRoot()
    {
        // the phase starts: `#which()` at the root is 1
        var (ints, _, _) = await Run();
        AreEqual(3L, ints["which"]);
        AreEqual(12L, ints["base_inc"]);
    }

    [TestMethod]
    public async Task AnArgumentUsedTwiceOrInALoopIsComputedOnce()
    {
        var (ints, marked, looped) = await Run();
        AreEqual(1, marked);
        AreEqual(2L, ints["once"]);
        AreEqual(1, looped);
        AreEqual(3L, ints["loop"]);
        AreEqual(2L, ints["label twice"]);
    }

    [TestMethod]
    public async Task ArgumentsWithAnEffectAreComputedOnceInTheOrderOfTheCall()
    {
        var (ints, _, _) = await Run();
        // `$a` is 1 and `$b` is 2, although the body uses `$b` first
        AreEqual(21L, ints["order"]);
        // named arguments: in the order they are written
        AreEqual(12L, ints["order named"]);
        // the argument is computed although the body doesn't use it here
        AreEqual(0L, ints["untaken"]);
    }

    [TestMethod]
    public async Task ABodyWithNotifyOrSpawnCanBeAnExpression()
    {
        var runner = new Runner<Mode_Mode>().InitChars<Character_User>(3);
        var game = runner.GameRoom;
        await game.StartGameAsync();
        var ints = game.Labels.GetEffects().OfType<Label_Int>().ToDictionary(x => x.Member_name, x => x.Member_value);
        // (2 + 1) * 2 and 1 + 1: the values of the bodies
        AreEqual(6L, ints["notify"]);
        AreEqual(2L, ints["spawn"]);
        // the statements before the value ran
        IsTrue(runner.HasCapturedEvents<CoreNotification>(x => x.Message == "TemplateNotified"));
        AreEqual(1, game.Sequences.Count(x => x is Sequence_Spawned));
    }

    [TestMethod]
    public async Task AnArgumentWithAnEffectRunsEvenIfTheBodyDoesNotUseIt()
    {
        var runner = new Runner<Mode_Mode>().InitChars<Character_User>(3);
        var game = runner.GameRoom;
        await game.StartGameAsync();
        AreEqual(1, game.AllCharacters.Count(x => x.Labels.GetEffect<Label_Untaken>() is not null));
        AreEqual(2, game.AllCharacters.Count(x => x.Labels.GetEffect<Label_Order>() is not null));
    }
}
