using System.Collections.Generic;

namespace Test.Tools.Scenarios;

/// <summary>
/// One scenario test file (<c>modes/&lt;group&gt;/tests/**/*.test.yml</c>). The format is
/// described in <c>modes/scenario.schema.json</c> and in <c>server/Test.Logic/Readme.md</c>.
/// </summary>
/// <param name="Path">the file path, used in failure messages</param>
/// <param name="Name">a short description of the scenario</param>
/// <param name="Modes">the real modes of the group the scenario runs in (each one separately)</param>
/// <param name="ModesLine">1-based line of <c>mode</c>/<c>modes</c></param>
/// <param name="Setup">the room before the game starts</param>
/// <param name="Steps">the actions with their expectations</param>
public sealed record Scenario(
    string Path,
    string Name,
    IReadOnlyList<string> Modes,
    int ModesLine,
    ScenarioSetup Setup,
    IReadOnlyList<ScenarioStep> Steps
);

/// <param name="Config">room options by their YAML name (e.g. <c>dead-see-all-roles</c>)</param>
/// <param name="Seed">seed of the random number generator of the game</param>
/// <param name="Players">the players in order; the first one is the leader, unless the option
/// <c>leader-plays</c> is off (then the leader is an extra user who doesn't play)</param>
/// <param name="Settings">the mode settings by name; the runner reads each value with the type of
/// its declaration</param>
/// <param name="Unused">the cards nobody got at the deal (roles), for the end screen</param>
/// <param name="UnusedLine">1-based line of <c>unused</c>, or the line of <c>setup</c></param>
public sealed record ScenarioSetup(
    IReadOnlyDictionary<string, bool> Config,
    int Seed,
    IReadOnlyList<ScenarioPlayer> Players,
    IReadOnlyDictionary<string, ScenarioSetting> Settings,
    IReadOnlyList<string> Unused,
    int UnusedLine
);

/// <param name="Value">the value as written: true/false, a number, a text or option id, a player
/// name or <c>none</c> for a character setting</param>
public sealed record ScenarioSetting(string Value, int Line);

/// <param name="Spares">the spare cards of a role with <c>spare N;</c> (roles); the runner deals
/// no cards</param>
public sealed record ScenarioPlayer(string Name, string Role, IReadOnlyList<string> Spares, int Line);

/// <param name="Number">1-based number of the step in the file</param>
/// <param name="Line">1-based line of the step in the file</param>
/// <param name="Action">what the step does</param>
/// <param name="Expect">the expected state changes (paths of <see cref="GameSnapshot"/>)</param>
public sealed record ScenarioStep(
    int Number,
    int Line,
    ScenarioAction Action,
    IReadOnlyList<Expectation> Expect
);

/// <summary>
/// One expected value of the state after a step.
/// </summary>
/// <param name="Path">a path of <see cref="GameSnapshot"/>, e.g. <c>alive.dora</c></param>
/// <param name="Value">the expected value; <c>null</c> means the path doesn't exist (e.g. a
/// closed voting, no winner yet)</param>
/// <param name="Line">1-based line in the file</param>
public sealed record Expectation(string Path, string? Value, int Line);

public abstract record ScenarioAction
{
    /// <summary>
    /// Short text of the action for failure messages.
    /// </summary>
    public abstract string Describe();
}

/// <summary>
/// Start the game.
/// </summary>
public sealed record StartAction : ScenarioAction
{
    public override string Describe() => "start";
}

/// <summary>
/// Let time pass: every open voting is finished as if its timeout ran out (with the votes it
/// has); finishing a voting continues the game. Without open votings the game just continues.
/// </summary>
public sealed record ContinueAction : ScenarioAction
{
    public override string Describe() => "continue";
}

/// <summary>
/// Drop the open votings without a result and continue (a forced continue of the leader).
/// </summary>
public sealed record SkipAction : ScenarioAction
{
    public override string Describe() => "skip";
}

/// <summary>
/// Finish one open voting with the votes it has.
/// </summary>
public sealed record FinishAction(string Voting) : ScenarioAction
{
    public override string Describe() => $"finish {Voting}";
}

/// <summary>
/// One or more players vote in an open voting.
/// </summary>
/// <param name="Voting">the name of the voting</param>
/// <param name="By">the voting players</param>
/// <param name="Target">a player name or the name of a vote option (e.g. <c>None</c>)</param>
/// <param name="Error">if set, the vote must be rejected with this message</param>
public sealed record VoteAction(string Voting, IReadOnlyList<string> By, string Target, string? Error) : ScenarioAction
{
    public override string Describe() => $"vote {Voting} by {string.Join(", ", By)} for {Target}";
}

public enum UntilKind
{
    Phase,
    Scene,
    Voting,
    GameEnd,
}

/// <summary>
/// Repeat <see cref="ContinueAction"/> until the condition holds; at least once, so the condition
/// must not hold before.
/// </summary>
/// <param name="Kind">what to wait for</param>
/// <param name="Name">the phase, scene or voting name (empty for the game end)</param>
public sealed record ContinueUntilAction(UntilKind Kind, string Name) : ScenarioAction
{
    /// <summary>
    /// The most continue steps before the action fails.
    /// </summary>
    public const int MaxSteps = 100;

    public override string Describe()
        => Kind == UntilKind.GameEnd ? "continue until game end" : $"continue until {Kind.ToString().ToLowerInvariant()} {Name}";
}
