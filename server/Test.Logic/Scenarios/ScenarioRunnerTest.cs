using System.Text.Json;
using Test.Tools.Scenarios;
using Theme.werewolf;

namespace Test.Logic.Scenarios;

/// <summary>
/// Tests of the scenario runner itself: broken files and failing scenarios must fail with a
/// message that names the line and the problem.
/// </summary>
[TestClass]
public class ScenarioRunnerTest
{
    private const string Setup = """
        name: test
        mode: BasicWerewolf
        setup:
          players:
            - { name: anna, role: Villager }
            - { name: ben, role: Villager }
            - { name: wolf, role: Werewolf }
        steps:

        """;

    private static Scenario Parse(string steps)
        => ScenarioParser.Parse("test.yml", Setup + steps);

    private static async Task<string> RunFailing(string steps, ScenarioRunner? runner = null)
    {
        runner ??= new ScenarioRunner(Parse(steps), typeof(Mode_BasicWerewolf));
        var e = await ThrowsAsync<ScenarioFailedException>(runner.RunAsync);
        return e.Message;
    }

    private static Task Run(string steps)
        => new ScenarioRunner(Parse(steps), typeof(Mode_BasicWerewolf)).RunAsync();

    [TestMethod]
    public void UnknownKeyIsReportedWithItsLine()
    {
        var e = Throws<ScenarioParser.ScenarioFormatException>(() => Parse("""
              - do: start
                expect: { scene: Werewolf, sceen: Witch }
            """));
        AreEqual(10, e.Line);
        StringAssert.Contains(e.Message, "unknown key 'sceen'");
    }

    [TestMethod]
    public void UnknownActionIsReported()
    {
        var e = Throws<ScenarioParser.ScenarioFormatException>(() => Parse("  - do: jump\n"));
        StringAssert.Contains(e.Message, "unknown action 'jump'");
    }

    [TestMethod]
    public void UnknownNamesAreReportedBeforeTheGameRuns()
    {
        var scenario = Parse("""
              - do: { vote: Werewolf_SelectTarget, by: wolf, target: dora }
                expect: { scene: Wtich, labels: { anna: [Major] } }
            """);
        using var info = JsonDocument.Parse("""
            { "Modes": ["BasicWerewolf"], "Characters": ["Villager", "Werewolf"],
              "Votings": { "Werewolf_SelectTarget": {} }, "Scenes": ["Werewolf", "Witch"],
              "Phases": [], "Labels": { "Major": {} }, "PlayerNotification": [], "Options": [] }
            """);
        var problems = ScenarioNames.Validate(scenario, info.RootElement);
        AreEqual(2, problems.Count, string.Join("\n", problems));
        StringAssert.Contains(problems[0], "unknown player or option 'dora'");
        StringAssert.Contains(problems[1], "line 10: unknown scene 'Wtich'");
    }

    [TestMethod]
    public async Task PassingScenario()
    {
        await Run("""
              - do: start
                expect:
                  scene: Werewolf
                  votings: { Werewolf_SelectTarget: { voters: [wolf], options: [anna, ben] } }
            """);
    }

    [TestMethod]
    public async Task UnexpectedChangeFails()
    {
        var message = await RunFailing("  - do: start\n");
        StringAssert.Contains(message, "test.yml(9): step 1 (start) failed");
        StringAssert.Contains(message, "unexpected change: votings.Werewolf_SelectTarget: (none) -> open");
        StringAssert.Contains(message, "state after the step:");
        // the start implies the first scene
        IsFalse(message.Contains("unexpected change: scene"), message);
    }

    [TestMethod]
    public async Task WrongExpectationFails()
    {
        var message = await RunFailing("""
              - do: start
                expect:
                  scene: Witch
                  votings: { Werewolf_SelectTarget: open }
            """);
        StringAssert.Contains(message, "line 11: expected scene = Witch, actual Werewolf");
    }

    [TestMethod]
    public async Task UnreachableTargetFails()
    {
        var message = await RunFailing("""
              - do: start
                expect: { scene: Werewolf, votings: { Werewolf_SelectTarget: open } }
              - do: { continue-until: { scene: Witch } }
            """);
        StringAssert.Contains(message, "not reached after 100 continue steps");
    }

    [TestMethod]
    public async Task RejectedVoteFails()
    {
        var message = await RunFailing("""
              - do: start
                expect: { scene: Werewolf, votings: { Werewolf_SelectTarget: open } }
              - do: { vote: Werewolf_SelectTarget, by: anna, target: ben }
            """);
        StringAssert.Contains(message, "the vote of anna was rejected: you are not allowed to vote");
    }

    [TestMethod]
    public async Task StepChecksRunAfterEveryStep()
    {
        var steps = """
              - do: start
                expect: { scene: Werewolf, votings: { Werewolf_SelectTarget: open } }
            """;
        var runner = new ScenarioRunner(Parse(steps), typeof(Mode_BasicWerewolf));
        runner.StepChecks.Add(game => game.Phase is null ? [] : ["the check found something"]);
        var message = await RunFailing(steps, runner);
        StringAssert.Contains(message, "the check found something");
    }

    private const string StartStep = """
          - do: start
            expect: { scene: Werewolf, votings: { Werewolf_SelectTarget: open } }

        """;

    [TestMethod]
    public async Task ExpectedRejectionPasses()
    {
        await Run(StartStep + """
              - do: { vote: Werewolf_SelectTarget, by: anna, target: ben, error: you are not allowed to vote }
            """);
    }

    [TestMethod]
    public async Task UnexpectedAcceptanceFails()
    {
        var message = await RunFailing(StartStep + """
              - do: { vote: Werewolf_SelectTarget, by: wolf, target: ben, error: already voted }
            """);
        StringAssert.Contains(message, "should be rejected with 'already voted', got no error");
    }

    [TestMethod]
    public async Task FinishOfAClosedVotingFails()
    {
        var message = await RunFailing(StartStep + "  - do: { finish: MajorSelection }\n");
        StringAssert.Contains(message, "voting MajorSelection is not open; open: Werewolf_SelectTarget");
    }

    /// <summary>
    /// One villager against the werewolf: the werewolf's vote ends the game.
    /// </summary>
    private const string Duel = """
        name: duel
        mode: BasicWerewolf
        setup:
          players:
            - { name: anna, role: Villager }
            - { name: wolf, role: Werewolf }
        steps:
          - do: start
            expect: { scene: Werewolf, votings: { Werewolf_SelectTarget: open } }

        """;

    private const string DuelEnd = """
          - do: { vote: Werewolf_SelectTarget, by: wolf, target: anna }
            expect:
              phase: none
              scene: none
              alive: { anna: false }
              labels: { anna: [Killed] }
              notifications: { KilledAtNight: [anna] }
              votings: { Werewolf_SelectTarget: closed }

        """;

    private static Task<string> RunDuelFailing(string steps)
        => RunFailing("", new ScenarioRunner(ScenarioParser.Parse("duel.yml", Duel + steps), typeof(Mode_BasicWerewolf)));

    [TestMethod]
    public async Task ContinueUntilAfterTheGameEndFails()
    {
        var message = await RunDuelFailing(DuelEnd + "      winner: [wolf]\n      win: OnlyWolves\n  - do: { continue-until: { scene: Witch } }\n");
        StringAssert.Contains(message, "step 3 (continue until scene Witch) failed");
        StringAssert.Contains(message, "the game ended before reaching it");
    }

    [TestMethod]
    public async Task ContinueUntilAReachedTargetFails()
    {
        var message = await RunFailing(StartStep + "  - do: { continue-until: { scene: Werewolf } }\n");
        StringAssert.Contains(message, "already reached before the step");
    }

    [TestMethod]
    public async Task GameEndNeedsTheWinner()
    {
        var message = await RunDuelFailing(DuelEnd);
        StringAssert.Contains(message, "unexpected change: winner: (none) -> wolf");
        StringAssert.Contains(message, "unexpected change: win: (none) -> OnlyWolves");
    }

    [TestMethod]
    public async Task TheWinAndTheFactionsAreChecked()
    {
        var message = await RunDuelFailing(DuelEnd + "      winner: [wolf]\n      win: OnlyVillager\n      faction: { anna: Wolves }\n");
        StringAssert.Contains(message, "expected win = OnlyVillager, actual OnlyWolves");
        StringAssert.Contains(message, "expected faction.anna = Wolves, actual Village");
    }

    [TestMethod]
    public async Task ExplicitExpectationOverridesTheImpliedOne()
    {
        var message = await RunFailing(StartStep + """
              - do: skip
                expect: { scene: Major, notifications: { KilledAtNight: [] }, votings: { Werewolf_SelectTarget: closed, MajorSelection: open } }
              - do: { continue-until: { scene: DailyVote } }
                expect: { scene: Werewolf }
            """);
        StringAssert.Contains(message, "expected scene = Werewolf, actual DailyVote");
    }

    [TestMethod]
    public async Task DyingViewerLosesTheSeenRolesImplicitly()
    {
        await Run(StartStep + """
              - do: { vote: Werewolf_SelectTarget, by: wolf, target: anna }
                expect:
                  scene: Major
                  alive: { anna: false }
                  labels: { anna: [Killed] }
                  notifications: { KilledAtNight: [anna] }
                  votings: { Werewolf_SelectTarget: closed, MajorSelection: open }
            """);
    }

    [TestMethod]
    public async Task ConfigChangesTheGame()
    {
        // all players see the role of the dead
        var steps = StartStep + """
              - do: { vote: Werewolf_SelectTarget, by: wolf, target: anna }
                expect:
                  scene: Major
                  alive: { anna: false }
                  labels: { anna: [Killed] }
                  notifications: { KilledAtNight: [anna] }
                  seen: { ben: { anna: Villager }, wolf: { anna: Villager } }
                  votings: { Werewolf_SelectTarget: closed, MajorSelection: open }
            """;
        var scenario = Parse(steps);
        scenario = scenario with
        {
            Setup = scenario.Setup with { Config = new Dictionary<string, bool> { ["all-see-role-of-dead"] = true } },
        };
        await new ScenarioRunner(scenario, typeof(Mode_BasicWerewolf)).RunAsync();
    }

    [TestMethod]
    [DataRow("mode: BasicWerewolf\nmodes: [BasicWerewolf]\n", "use either 'mode' or 'modes'")]
    [DataRow("mode: BasicWerewolf\nsetup: { seed: abc, players: [ { name: a, role: Villager } ] }\nsteps: [ { do: start } ]\n", "seed must be a number")]
    [DataRow("mode: BasicWerewolf\nsetup: { config: { fast: true }, players: [ { name: a, role: Villager } ] }\nsteps: [ { do: start } ]\n", "unknown key 'fast' in config")]
    [DataRow("mode: BasicWerewolf\nsetup: { players: [ { name: a.b, role: Villager } ] }\nsteps: [ { do: start } ]\n", "a player name has only letters")]
    [DataRow("? [a]\n: b\n", "keys must be plain names")]
    public void FormatErrors(string text, string message)
    {
        var e = Throws<ScenarioParser.ScenarioFormatException>(() => ScenarioParser.Parse("test.yml", "name: test\n" + text));
        StringAssert.Contains(e.Message, message);
    }

    [TestMethod]
    public void NamesInSeenWinnerNotificationsFactionsAndWinsAreChecked()
    {
        var scenario = Parse("""
              - do: start
                expect:
                  seen: { anna: { bob: Wolf } }
                  winner: [carl]
                  notifications: { KilledAtDawn: [anna] }
                  faction: { anna: Wolfs, bob: Village }
                  win: OnlyWolfs
            """);
        using var info = JsonDocument.Parse("""
            { "Modes": ["BasicWerewolf"], "Characters": ["Villager", "Werewolf"],
              "PlayerNotification": ["KilledAtNight"], "Options": ["None"],
              "Factions": { "Village": { "Characters": ["Villager"] } }, "Wins": ["OnlyVillager"] }
            """);
        var problems = string.Join("\n", ScenarioNames.Validate(scenario, info.RootElement));
        StringAssert.Contains(problems, "unknown player 'bob'");
        StringAssert.Contains(problems, "unknown role 'Wolf'");
        StringAssert.Contains(problems, "unknown player 'carl'");
        StringAssert.Contains(problems, "unknown notification 'KilledAtDawn'");
        StringAssert.Contains(problems, "unknown faction 'Wolfs'");
        StringAssert.Contains(problems, "unknown win 'OnlyWolfs'");
    }
}
