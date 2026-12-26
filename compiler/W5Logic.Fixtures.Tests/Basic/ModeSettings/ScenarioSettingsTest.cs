using Test.Tools.Scenarios;

namespace Test.Logic.Basic.ModeSettings;

/// <summary>
/// <c>setup.settings</c> of a scenario: the runner reads each value with the type of its
/// declaration and checks it as the lobby does.
/// </summary>
[TestClass]
public class ScenarioSettingsTest
{
    private static Task Run(string settings, string expect)
        => new ScenarioRunner(ScenarioParser.Parse("settings.yml", $$"""
            name: test
            mode: Changed
            setup:
              settings: {{{settings}}}
              players:
                - { name: alice, role: Player }
                - { name: bob, role: Player }
            steps:
              - do: start
                expect: {{{expect}}}

            """), typeof(Mode_Changed)).RunAsync();

    [TestMethod]
    public async Task TheDefaultsOfTheModeWithoutSettings()
        => await Run("", "labels: { alice: [Greeted, Values, LongGame], bob: [Greeted, Values, LongGame] }");

    [TestMethod]
    public async Task EveryTypeIsRead()
        => await Run("greet: false, length: Short, chosen: bob, rounds: 4, title: Xyz",
            "labels: { alice: [Values], bob: [Values, Chosen] }");

    [TestMethod]
    public async Task NoneIsACharacterSettingWithoutAPlayer()
        => await Run("chosen: none", "labels: { alice: [Greeted, Values, LongGame], bob: [Greeted, Values, LongGame] }");

    [TestMethod]
    [DataRow("color: red", "Changed has no setting color; it has: greet, rounds, offset, title, length, chosen")]
    [DataRow("greet: yes", "the setting greet is true or false, not 'yes'")]
    [DataRow("rounds: many", "the setting rounds is a number, not 'many'")]
    [DataRow("rounds: 11", "rounds")]
    [DataRow("title: abc", "title")]
    [DataRow("length: Medium", "length")]
    [DataRow("chosen: zoe", "the setting chosen names a player or none, not 'zoe'")]
    public async Task AWrongSettingFailsTheSetup(string settings, string message)
    {
        var e = await ThrowsAsync<ScenarioFailedException>(() => Run(settings, "labels: { alice: [Values] }"));
        StringAssert.Contains(e.Message, "settings.yml(4): setup");
        StringAssert.Contains(e.Message, message);
    }
}
