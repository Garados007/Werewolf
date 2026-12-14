using Test.Logic.Basic.Inheritance.Mode;
using Test.Tools;

namespace Test.Logic.Basic.Inheritance;

[TestClass]
public class InheritanceTest
{
    [TestMethod]
    public async Task TheFuncOfTheBaseRunsFirst()
    {
        var runner = new Runner<Mode_Mode>().InitChars<Character_User>(2);
        var game = runner.GameRoom;
        await game.StartGameAsync();
        IsInstanceOfType<Scene_Check>(game.Phase?.CurrentScene);
        var labels = game.Labels.GetEffects().ToList();
        AreEqual(1L, labels.OfType<Label_FromBase>().Single().Member_value);
        AreEqual(2L, labels.OfType<Label_AfterBase>().Single().Member_value);
    }
}
