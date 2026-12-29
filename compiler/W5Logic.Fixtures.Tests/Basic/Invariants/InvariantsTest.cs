using Test.Tools;
using Werewolf.Theme;

namespace Test.Logic.Basic.Invariants;

/// <summary>
/// The invariants of a mode: the built-ins that only an invariant may use (<c>role</c>,
/// <c>seen_role</c>, <c>voters</c>, <c>choice</c>, <c>options</c>, <c>$phase</c>, <c>$scene</c>,
/// <c>$game_running</c>, <c>$game_over</c>, <c>@winner</c>, <c>$win</c>), the debug form of the
/// arguments of a failed <c>assert</c>, and an invariant that <c>#if</c> limits to a real mode.
/// </summary>
[TestClass]
public class InvariantsTest
{
    /// <summary>
    /// Alice (Villager), Bob (Wolf) and Carol (Elder) in the scene Choose: Bob is the leader
    /// with a pair label for Carol, Carol may vote in Choose, Alice in Wait.
    /// </summary>
    private static async Task<(GameRoom Game, InvariantReport Report)> StartMain()
    {
        var runner = new Runner<Mode_Main>()
            .InitChars<Main.Character_Villager>(1)
            .InitChars<Main.Character_Wolf>(1)
            .InitChars<Main.Character_Elder>(1);
        var game = runner.GameRoom;
        await game.StartGameAsync();
        IsInstanceOfType<Main.Scene_Choose>(game.Phase?.CurrentScene);
        return (game, new InvariantReport((_, character) => character switch
        {
            Main.Character_Villager => "Alice",
            Main.Character_Wolf => "Bob",
            Main.Character_Elder => "Carol",
            _ => "?",
        }));
    }

    /// <summary>The failures of one check, sorted (the players are not in a fixed order).</summary>
    private static List<string> Check(GameRoom game, InvariantReport report)
    {
        game.Theme!.CheckInvariants(game, report);
        return [.. report.Failures.Select(x => x.ToString()).Order(StringComparer.Ordinal)];
    }

    private static void AreSame(IEnumerable<string> expected, List<string> actual)
        => AreEqual(
            string.Join("\n", expected.Order(StringComparer.Ordinal)),
            string.Join("\n", actual));

    [TestMethod]
    public async Task TheInvariantsHoldInARunningGame()
    {
        var (game, report) = await StartMain();
        AreSame([], Check(game, report));

        var choose = game.ExpectVoting<Main.Voting_Choose>();
        choose.Started = true;
        IsNull(choose.Vote(game, game.GetCharacter<Main.Character_Elder>(), game.GetCharacter<Main.Character_Wolf>()));
        AreSame([], Check(game, report));
    }

    [TestMethod]
    public async Task EveryFailedAssertIsReported()
    {
        var (game, report) = await StartMain();
        var alice = game.GetCharacter<Main.Character_Villager>();
        var carol = game.GetCharacter<Main.Character_Elder>();
        var choose = game.ExpectVoting<Main.Voting_Choose>();
        choose.Started = true;
        IsNull(choose.Vote(game, carol, game.GetCharacter<Main.Character_Wolf>()));
        // broken rules: a second leader, and a disabled player with a vote
        _ = alice.Labels.Add(new Main.Label_Leader());
        carol.Enabled = false;

        AreSame(
            [
                "invariant OneLeader (invariants.w5logic:89): at most one leader\n"
                    + "    leaders = [Alice (Villager, enabled, labels: [Leader]), Bob (Wolf, enabled, labels: [Leader, Pair {partner = Carol, rank = 2, note = \"a \\\"note\\\"\", open = true}])]",
                "invariant EnabledVoters (invariants.w5logic:111): a disabled player doesn't vote\n"
                    + "    voting = Choose (voters: none; votes: Carol → Bob)\n"
                    + "    voter = Carol (Elder, disabled, labels: [])\n"
                    + "    choice = Bob (Wolf, enabled, labels: [Leader, Pair {partner = Carol, rank = 2, note = \"a \\\"note\\\"\", open = true}])",
            ],
            Check(game, report));
    }

    [TestMethod]
    public async Task AnExceptionEndsOnlyItsInvariant()
    {
        var (game, report) = await StartMain();
        var alice = game.GetCharacter<Main.Character_Villager>();
        _ = alice.Labels.Add(new Main.Label_Leader());
        _ = game.GetCharacter<Main.Character_Wolf>().Labels.Add(new Main.Label_Crash());
        // NobodySkips runs after Crash
        var wait = game.ExpectVoting<Main.Voting_Wait>();
        wait.Started = true;
        var skip = wait.Options.Single(x => x.option is Main.Option_Skip).id;
        IsNull(wait.Vote(game, game.TryGetId(alice)!.Value, skip));

        var failures = Check(game, report);
        AreEqual(4, failures.Count, string.Join("\n", failures));
        StringAssert.StartsWith(failures[1], "invariant Crash (invariants.w5logic:176): the arguments throw\n    the arguments threw DivideByZeroException: ");
        StringAssert.StartsWith(failures[0], "invariant Crash (invariants.w5logic:173): threw DivideByZeroException: ");
        StringAssert.Contains(failures[0], "\n    at = at ");
        StringAssert.Contains(failures[0], "Invariant_Crash");
        StringAssert.StartsWith(failures[2], "invariant NobodySkips (invariants.w5logic:188): nobody skips\n");
        StringAssert.StartsWith(failures[3], "invariant OneLeader (invariants.w5logic:89): at most one leader\n");
    }

    [TestMethod]
    public void BeforeTheStartTheGameNeitherRunsNorIsOver()
    {
        var runner = new Runner<Mode_Main>()
            .InitChars<Main.Character_Villager>(1)
            .InitChars<Main.Character_Wolf>(1);
        var game = runner.GameRoom;
        IsFalse(InvariantTools.IsGameRunning(game));
        IsFalse(InvariantTools.IsGameOver(game));
        AreSame([], Check(game, new InvariantReport()));
    }

    [TestMethod]
    public async Task TheDebugFormShowsEveryKindOfValue()
    {
        var (game, report) = await StartMain();
        var bob = game.GetCharacter<Main.Character_Wolf>();
        var choose = game.ExpectVoting<Main.Voting_Choose>();
        choose.Started = true;
        IsNull(choose.Vote(game, game.GetCharacter<Main.Character_Elder>(), bob));
        _ = bob.Labels.Add(new Main.Label_Debug());

        const string Bob = "Bob (Wolf, enabled, labels: [Leader, Pair {partner = Carol, rank = 2, note = \"a \\\"note\\\"\", open = true}, Debug])";
        AreSame(
            [
                "invariant Show (invariants.w5logic:135): roles\n"
                    + $"    character = {Bob}\n"
                    + "    role = character Wolf\n"
                    + "    viewer = Alice (Villager, enabled, labels: [])\n"
                    + "    seen = character Hidden",
                "invariant Show (invariants.w5logic:135): roles\n"
                    + $"    character = {Bob}\n"
                    + "    role = character Wolf\n"
                    + "    viewer = Carol (Elder, enabled, labels: [])\n"
                    + "    seen = character Hidden",
                "invariant Show (invariants.w5logic:139): voting\n"
                    + "    voting = Choose (voters: Carol; votes: Carol → Bob)\n"
                    + "    voters = [Carol (Elder, enabled, labels: [])]\n"
                    + $"    options = [{Bob}]\n"
                    + "    choice = none",
                "invariant Show (invariants.w5logic:139): voting\n"
                    + "    voting = Wait (voters: Alice; votes: none)\n"
                    + "    voters = [Alice (Villager, enabled, labels: [])]\n"
                    + "    options = [option Skip]\n"
                    + "    choice = none",
                "invariant Show (invariants.w5logic:145): the option of the player\n"
                    + $"    option = {Bob}",
                "invariant Show (invariants.w5logic:142): the option Skip\n"
                    + "    option = option Skip",
                "invariant Show (invariants.w5logic:150): values\n"
                    + "    labels = [Leader, Pair {partner = Carol, rank = 2, note = \"a \\\"note\\\"\", open = true}, Debug]\n"
                    + "    phase = phase Day\n"
                    + "    scene = scene Choose\n"
                    + "    running = true\n"
                    + "    over = false\n"
                    + "    winner = []\n"
                    + "    win = none\n"
                    + "    number = -42\n"
                    + "    text = \"a \\\"quoted\\\" text\"\n"
                    + "    flag = true\n"
                    + "    1\n"
                    + "    [1, 2]",
                "invariant ModeName (invariants.w5logic:159): only in Main\n"
                    + $"    character = {Bob}",
            ],
            Check(game, report));
    }

    [TestMethod]
    public async Task AfterTheEndTheGameHasNoPhaseAndItsWinners()
    {
        var (game, report) = await StartMain();
        var bob = game.GetCharacter<Main.Character_Wolf>();
        await game.StopGameAsync(new[] { (Character)bob }, "Never");
        AreSame([], Check(game, report));

        _ = bob.Labels.Add(new Main.Label_Debug());
        var values = Check(game, report).Single(x => x.Contains(": values", StringComparison.Ordinal));
        StringAssert.Contains(values, "phase = none\n    scene = none\n    running = false\n    over = true\n    winner = [Bob (Wolf, enabled");
        StringAssert.Contains(values, "]\n    win = win Never\n");
    }

    [TestMethod]
    public async Task AnInvariantInAnIfRunsOnlyInTheModesThatTakeIt()
    {
        var runner = new Runner<Mode_Lite>()
            .InitChars<Lite.Character_Villager>(1)
            .InitChars<Lite.Character_Wolf>(1);
        var game = runner.GameRoom;
        await game.StartGameAsync();
        var report = new InvariantReport();
        _ = game.GetCharacter<Lite.Character_Wolf>().Labels.Add(new Lite.Label_Debug());
        var failures = Check(game, report);
        IsTrue(failures.Any(x => x.StartsWith("invariant ModeName (invariants.w5logic:161): only in Lite\n", StringComparison.Ordinal)),
            string.Join("\n", failures));
        IsFalse(failures.Any(x => x.Contains("only in Main", StringComparison.Ordinal)), string.Join("\n", failures));
    }
}
