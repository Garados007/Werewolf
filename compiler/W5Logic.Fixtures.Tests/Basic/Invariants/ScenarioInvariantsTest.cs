using Test.Tools.Scenarios;

namespace Test.Logic.Basic.Invariants;

/// <summary>
/// The scenario runner runs the invariants of the mode at every stable point: the deliberately
/// wrong invariant <c>NobodySkips</c> fails the step whose vote breaks it.
/// </summary>
[TestClass]
public class ScenarioInvariantsTest
{
    private const string Setup = """
        name: test
        mode: Main
        setup:
          players:
            - { name: alice, role: Villager }
            - { name: bob, role: Wolf }
            - { name: carol, role: Elder }
            - { name: dave, role: Villager }
        steps:
          - do: start
            expect: { scene: Choose, labels: { bob: [Leader, Pair] }, votings: { Choose: open, Wait: open } }

        """;

    private static Task Run(string steps)
        => new ScenarioRunner(ScenarioParser.Parse("invariants.yml", Setup + steps), typeof(Mode_Main)).RunAsync();

    [TestMethod]
    public async Task TheInvariantsHoldWithoutTheBrokenRule()
        => await Run("""
              - do: { vote: Choose, by: carol, target: bob }
                expect: { votings: { Choose: closed } }
            """);

    [TestMethod]
    public async Task ABrokenInvariantFailsTheStepWithItsArguments()
    {
        var e = await ThrowsAsync<ScenarioFailedException>(() => Run("""
              - do: { vote: Wait, by: alice, target: Skip }
            """));
        StringAssert.Contains(e.Message, "invariants.yml(12): step 2 (");
        StringAssert.Contains(e.Message,
            "  - after the vote of alice in Wait: invariant NobodySkips (invariants.w5logic:185): nobody skips\n"
            + "      voting = Wait (voters: alice, dave; votes: alice → Skip)\n"
            + "      voter = alice (Villager, enabled, labels: [])\n");
        // the failure is the only problem of the step: the vote itself changes no state
        AreEqual(1, e.Message.Split("\n  - ").Length - 1, e.Message);
    }
}
