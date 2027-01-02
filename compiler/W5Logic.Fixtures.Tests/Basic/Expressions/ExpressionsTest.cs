using Test.Logic.Basic.Expressions.Mode;
using Test.Tools;

namespace Test.Logic.Basic.Expressions;

/// <summary>The operators: their precedence, grouping and results at runtime.</summary>
[TestClass]
public class ExpressionsTest
{
    private static async Task<(Dictionary<string, long> Ints, Dictionary<string, bool> Bools)> Run()
    {
        var runner = new Runner<Mode_Mode>().InitChars<Character_User>(2);
        var game = runner.GameRoom;
        await game.StartGameAsync();
        IsInstanceOfType<Scene_Check>(game.Phase?.CurrentScene);
        var labels = game.Labels.GetEffects().ToList();
        return (
            labels.OfType<Label_Int>().ToDictionary(x => x.Member_name, x => x.Member_value),
            labels.OfType<Label_Bool>().ToDictionary(x => x.Member_name, x => x.Member_value));
    }

    [TestMethod]
    public async Task PrecedenceAndGrouping()
    {
        var (ints, bools) = await Run();
        long a = 2, b = 3, c = 4;
        bool t = true, f = false;
        AreEqual((a + b) * c, ints["(a+b)*c"]);
        AreEqual(a + b * c, ints["a+b*c"]);
        AreEqual(a - (b - c), ints["a-(b-c)"]);
        AreEqual(a - b - c, ints["a-b-c"]);
        AreEqual(c / a * b, ints["c/a*b"]);
        AreEqual(c / (a * b), ints["c/(a*b)"]);
        AreEqual(!(t && f), bools["!(t&&f)"]);
        AreEqual(!f && t, bools["!f&&t"]);
        AreEqual(f && f || t, bools["f&&f||t"]);
        AreEqual(t || t && f, bools["t||t&&f"]);
        AreEqual((t || t) && f, bools["(t||t)&&f"]);
        AreEqual(a < b && b < c, bools["a<b&&b<c"]);
        AreEqual(a + b == 5 && c > a, bools["a+b==5&&c>a"]);
        // the game has label A, but not B
        AreEqual(false, bools["has(A,B)&&f"]);
        AreEqual(true, bools["f||has(B,A)"]);
    }

    [TestMethod]
    public async Task UnaryMinusAndRemainder()
    {
        var (ints, _) = await Run();
        long a = 2, b = 3, c = 4;
        AreEqual(-a, ints["-a"]);
        AreEqual(-3 + b, ints["-3+b"]);
        AreEqual(a - -b, ints["a- -b"]);
        AreEqual(-(a + b), ints["-(a+b)"]);
        AreEqual(- -a, ints["- -a"]);
        AreEqual(a * -b, ints["a*-b"]);
        AreEqual(c % 3, ints["c%3"]);
        AreEqual(-7 % 3, ints["-7%3"]);
        AreEqual(7 % -3, ints["7%-3"]);
        AreEqual(a + c % b * a, ints["a+c%b*a"]);
        AreEqual(long.MinValue, ints["-9223372036854775808"]);
        AreEqual(3000000000L, ints["big"]);
        AreEqual(4000000000L, ints["a*2000000000"]);
    }

    [TestMethod]
    public async Task Membership()
    {
        var (_, bools) = await Run();
        IsTrue(bools["a in {1,2,3}"]);
        IsFalse(bools["c in {1,2,3}"]);
        IsFalse(bools["b in {}"]);
        IsTrue(bools["\"y\" in {\"x\",\"y\"}"]);
        IsTrue(bools["a+1 in {b}&&t"]);
        IsTrue(bools["!(a in {b})"]);
        IsTrue(bools["user in @character"]);
        IsFalse(bools["user in {}"]);
    }

    [TestMethod]
    public async Task LiteralsElseIfAndTrailingCommas()
    {
        var (ints, bools) = await Run();
        IsTrue(bools["true&&!false"]);
        AreEqual(2L, ints["else if"]);
        AreEqual(2L, ints["{a,b,}"]);
    }

    [TestMethod]
    public async Task IfWithoutElseIsOptional()
    {
        var (ints, bools) = await Run();
        IsTrue(bools["if without else: true"]);
        IsTrue(bools["if without else: false"]);
        IsTrue(bools["if let without else: some"]);
        IsTrue(bools["if let without else: none"]);
        AreEqual(8L, ints["nested if let: some"]);
        IsTrue(bools["nested if let: none"]);
        AreEqual(2L, ints["if without else: collection"]);
        IsTrue(bools["if without else: no collection"]);
        AreEqual(2L, ints["if without else: numbers"]);
    }

    [TestMethod]
    public async Task MinAndMax()
    {
        var (ints, bools) = await Run();
        AreEqual(4L, ints["max({a,c,b})"]);
        AreEqual(2L, ints["{a,c,b}|min()"]);
        AreEqual(-2L, ints["-a|max()"]);
        IsTrue(bools["max({})"]);
        AreEqual(3L, ints["filter|max()"]);
    }
}
