using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Test.Tools.User;
using Werewolf.Theme;
using Werewolf.Theme.Events;
using Werewolf.User;

namespace Test.Tools.Scenarios;

/// <summary>
/// Thrown when a scenario fails; the message says which step, what was expected and the state
/// after the step.
/// </summary>
public sealed class ScenarioFailedException(string message) : Exception(message);

/// <summary>
/// Runs a <see cref="Scenario"/> in one real mode.
/// <para>
/// After every step the state (<see cref="GameSnapshot"/>) is compared with the state after the
/// previous step. Every change must be expected: listed in the step's <c>expect</c> or implied
/// by its action (e.g. <c>continue-until: { scene: X }</c> implies the scene and allows the phase
/// to change). An expected scene also allows the phase to change, since every scene belongs to
/// one phase. Values listed in <c>expect</c> are checked even if they didn't change.
/// </para>
/// <para>
/// The game runs without background timers (<see cref="GameRoom.BackgroundTimers"/>): the state
/// changes only through the steps, and the random numbers come from the seeded generator of the
/// test thread.
/// </para>
/// <para>
/// The invariants of the mode (<see cref="GameMode.CheckInvariants"/>) run at every stable point.
/// A stable point is a moment when the runner has no call into the game in progress and the
/// game waits for the next input:
/// <list type="bullet">
/// <item>after the setup, before the first step;</item>
/// <item>after <c>start</c>, <c>skip</c> and <c>finish</c>;</item>
/// <item>after each single vote of a <c>vote</c> step (one per player in <c>by</c>);</item>
/// <item>after each <c>continue</c>, also each one that <c>continue-until</c> makes: the game
/// continued once, or all open votings were finished (the end of the last one continues
/// the game).</item>
/// </list>
/// The moments inside a call into the game are no stable points: while a scene or phase starts,
/// between the votings one <c>continue</c> finishes, while a sequence or event runs. A step fails
/// with every failed assert of its stable points, each with the point it first failed at.
/// </para>
/// </summary>
/// <param name="scenario">the scenario to run</param>
/// <param name="modeType">the generated mode class, e.g. <c>Theme.werewolf.Mode_BasicWerewolf</c></param>
public sealed class ScenarioRunner(Scenario scenario, Type modeType)
{
    /// <summary>
    /// Checks that run after every step. Each returns the failures it found; an empty result
    /// means everything is fine.
    /// </summary>
    public List<Func<GameRoom, IEnumerable<string>>> StepChecks { get; } = [];

    private readonly List<GameEvent> events = [];
    private readonly Dictionary<string, UserId> playerIds = [];
    private readonly Dictionary<UserId, string> playerNames = [];
    private GameRoom game = null!;
    private GameSnapshot last = GameSnapshot.Empty;
    /// <summary>The failed invariants of the current step, in the order they were found.</summary>
    private readonly List<string> invariantFailures = [];
    private readonly HashSet<string> invariantFailuresSeen = [];

    public async Task RunAsync()
    {
        Setup();
        last = Snapshot(TakeEvents());
        CheckInvariants("after the setup");
        foreach (var step in scenario.Steps)
            await RunStepAsync(step);
    }

    private void Setup()
    {
        var factory = new TestUserFactory();
        var leader = factory.NewUser();
        game = new GameRoom(0, leader) { BackgroundTimers = false };
        if (Activator.CreateInstance(modeType, game, factory) is not GameMode mode)
            throw new ScenarioFailedException($"{modeType.FullName} is not a game mode");
        game.Theme = mode;
        RoomOptions.ApplyDefaults(game);
        foreach (var (key, value) in scenario.Setup.Config)
            RoomOptions.Options[key].Set(game, value);
        game.OnEvent += (_, e) =>
        {
            lock (events)
                events.Add(e);
        };

        foreach (var player in scenario.Setup.Players)
        {
            var user = game.LeaderIsPlayer && playerIds.Count == 0 ? leader : factory.NewUser();
            if (user != leader)
                _ = game.AddParticipant(user);
            playerIds[player.Name] = user.Id;
            playerNames[user.Id] = player.Name;
            var character = mode.CreateCharacter(player.Role)
                ?? throw Failure(player.Line, "setup", [$"role {player.Role} of {player.Name} doesn't exist in {GameSnapshot.TypeName(modeType)}"]);
            if (player.Spares.Count > 0 && player.Spares.Count != mode.GetSpareCount(player.Role))
                throw Failure(player.Line, "setup", [$"{player.Name} has {player.Spares.Count} spare cards, the role {player.Role} brings {mode.GetSpareCount(player.Role)}"]);
            character.Spares = [.. player.Spares.Select(x => RoleType(mode, x, player.Line, $"spare card of {player.Name}"))];
            game.Users[user.Id].Character = character;
            _ = game.RoleConfiguration.AddOrUpdate(player.Role, 1, (_, old) => old + 1);
        }
        game.UnusedCards = [.. scenario.Setup.Unused.Select(x => RoleType(mode, x, scenario.Setup.UnusedLine, "unused card"))];
        game.SetModeSettings(ReadSettings(mode));
        Werewolf.Theme.Tools.SetSeed(scenario.Setup.Seed);
    }

    /// <summary>The class of the role <paramref name="role"/> of the mode.</summary>
    private Type RoleType(GameMode mode, string role, int line, string what)
        => mode.CreateCharacter(role)?.GetType()
            ?? throw Failure(line, "setup", [$"{what}: role {role} doesn't exist in {GameSnapshot.TypeName(mode.GetType())}"]);

    /// <summary>
    /// The values of <c>setup.settings</c> with the types of the declarations in the mode, checked
    /// as the lobby checks them.
    /// </summary>
    private List<KeyValuePair<string, object?>> ReadSettings(GameMode mode)
    {
        var declarations = mode.GetSettings();
        var values = new List<KeyValuePair<string, object?>>();
        foreach (var (name, setting) in scenario.Setup.Settings)
        {
            var declaration = declarations.FirstOrDefault(x => x.Name == name)
                ?? throw Failure(setting.Line, "setup", [$"{GameSnapshot.TypeName(modeType)} has no setting {name}; it has: {string.Join(", ", declarations.Select(x => x.Name))}"]);
            object? value = declaration.Type switch
            {
                ModeSettingType.Bool => setting.Value switch
                {
                    "true" => true,
                    "false" => false,
                    _ => throw Failure(setting.Line, "setup", [$"the setting {name} is true or false, not '{setting.Value}'"]),
                },
                ModeSettingType.Int => long.TryParse(setting.Value, out var number)
                    ? number
                    : throw Failure(setting.Line, "setup", [$"the setting {name} is a number, not '{setting.Value}'"]),
                ModeSettingType.Character => setting.Value == "none"
                    ? null
                    : playerIds.TryGetValue(setting.Value, out var id)
                        ? id
                        : throw Failure(setting.Line, "setup", [$"the setting {name} names a player or none, not '{setting.Value}'"]),
                _ => setting.Value,
            };
            if (declaration.Validate(value, game) is { } error)
                throw Failure(setting.Line, "setup", [error]);
            values.Add(new(name, value));
        }
        return values;
    }

    private List<GameEvent> TakeEvents()
    {
        lock (events)
        {
            List<GameEvent> taken = [.. events];
            events.Clear();
            return taken;
        }
    }

    private GameSnapshot Snapshot(IEnumerable<GameEvent> stepEvents)
        => GameSnapshot.Take(game, playerNames, stepEvents);

    /// <summary>
    /// Runs the invariants of the mode at a stable point (see the class) and keeps the failures
    /// that are new in this step. An invariant that throws is a failure of its own (see
    /// <see cref="InvariantReport.Run"/>); an exception outside of them keeps the failures found
    /// before it.
    /// </summary>
    /// <param name="point">the stable point, e.g. <c>after the vote of anna</c></param>
    private void CheckInvariants(string point)
    {
        var report = new InvariantReport((_, character)
            => game.TryGetId(character) is { } id && playerNames.TryGetValue(id, out var name) ? name : "?");
        List<string> failures;
        try
        {
            game.Theme!.CheckInvariants(game, report);
            game.CheckEngineInvariants(report);
            failures = [.. report.Failures.Select(x => x.ToString())];
        }
        catch (Exception e)
        {
            failures = [.. report.Failures.Select(x => x.ToString()), $"the invariants threw {e.GetType().Name}: {e.Message}"];
        }
        foreach (var failure in failures)
            if (invariantFailuresSeen.Add(failure))
                invariantFailures.Add($"{point}: {failure.Replace("\n", "\n  ", StringComparison.Ordinal)}");
    }

    private ScenarioFailedException Failure(int line, string action, IEnumerable<string> problems, GameSnapshot? state = null)
    {
        var sb = new StringBuilder();
        _ = sb.Append($"{scenario.Path}({line}): {action} failed ({GameSnapshot.TypeName(modeType)}):\n");
        foreach (var problem in problems)
            _ = sb.Append("  - ").Append(problem).Append('\n');
        if (state is not null)
            _ = sb.Append("state after the step:\n").Append(state);
        return new ScenarioFailedException(sb.ToString());
    }

    private async Task RunStepAsync(ScenarioStep step)
    {
        var problems = new List<string>();
        var implied = new Dictionary<string, string?>();
        var allowed = new HashSet<string>();
        try
        {
            await ExecuteAsync(step.Action, problems, implied, allowed);
        }
        catch (Exception e) when (e is not ScenarioFailedException)
        {
            problems.Add($"the game threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
        }
        var stepEvents = TakeEvents();
        var current = Snapshot(stepEvents);
        problems.AddRange(stepEvents.OfType<ErrorMessage>().Select(x => $"the game reported an error: {x.Message}"));
        problems.AddRange(Compare(step, current, implied, allowed));
        foreach (var check in StepChecks)
        {
            try
            {
                problems.AddRange(check(game));
            }
            catch (Exception e)
            {
                problems.Add($"a step check threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
        }
        problems.AddRange(invariantFailures);
        invariantFailures.Clear();
        invariantFailuresSeen.Clear();
        if (problems.Count > 0)
            throw Failure(step.Line, $"step {step.Number} ({step.Action.Describe()})", problems, current);
        // notifications belong to one step only
        last = current.WithoutNotifications();
    }

    private List<string> Compare(ScenarioStep step, GameSnapshot current, Dictionary<string, string?> implied, HashSet<string> allowed)
    {
        var problems = new List<string>();
        var expected = new Dictionary<string, string?>(implied);
        foreach (var expectation in step.Expect)
            expected[expectation.Path] = expectation.Value;
        if (expected.ContainsKey("scene"))
            _ = allowed.Add("phase");

        foreach (var (path, value) in expected)
        {
            var actual = current[path];
            if (actual != value)
            {
                var line = step.Expect.FirstOrDefault(x => x.Path == path)?.Line ?? step.Line;
                problems.Add($"line {line}: expected {path} = {value ?? "(none)"}, actual {actual ?? "(none)"}");
            }
        }

        var paths = last.Values.Keys.Union(current.Values.Keys).Where(x => !GameSnapshot.IsDetail(x));
        foreach (var path in paths.Order(StringComparer.Ordinal))
        {
            var before = last[path];
            var after = current[path];
            if (before == after || expected.ContainsKey(path) || IsAllowed(path, allowed))
                continue;
            // a dead viewer has no seen roles any more; that follows from alive.<viewer>
            if (path.StartsWith("seen.", StringComparison.Ordinal) && after is null
                && current[$"alive.{path.Split('.')[1]}"] == "false")
                continue;
            problems.Add($"unexpected change: {path}: {before ?? "(none)"} -> {after ?? "(none)"}");
        }
        return problems;
    }

    /// <summary>
    /// A path is allowed to change if it or one of its parents (e.g. <c>votings</c>) is in the set.
    /// </summary>
    private static bool IsAllowed(string path, HashSet<string> allowed)
    {
        for (var prefix = path; ; prefix = prefix[..prefix.LastIndexOf('.')])
        {
            if (allowed.Contains(prefix))
                return true;
            if (!prefix.Contains('.'))
                return false;
        }
    }

    private async Task ExecuteAsync(ScenarioAction action, List<string> problems, Dictionary<string, string?> implied, HashSet<string> allowed)
    {
        switch (action)
        {
            case StartAction:
                await game.StartGameAsync();
                CheckInvariants("after start");
                // the game starts in its first scene
                _ = allowed.Add("phase");
                _ = allowed.Add("scene");
                break;
            case ContinueAction:
                Continue();
                break;
            case SkipAction:
                game.Continue(true);
                CheckInvariants("after skip");
                break;
            case FinishAction finish:
                if (FindVoting(finish.Voting, problems) is { } toFinish)
                {
                    toFinish.FinishVoting(game);
                    CheckInvariants($"after finish {finish.Voting}");
                }
                break;
            case VoteAction vote:
                Vote(vote, problems);
                break;
            case ContinueUntilAction until:
                ContinueUntil(until, problems);
                switch (until.Kind)
                {
                    case UntilKind.Phase:
                        implied["phase"] = until.Name;
                        _ = allowed.Add("scene");
                        break;
                    case UntilKind.Scene:
                        implied["scene"] = until.Name;
                        break;
                    case UntilKind.Voting:
                        implied[$"votings.{until.Name}"] = "open";
                        _ = allowed.Add("phase");
                        _ = allowed.Add("scene");
                        break;
                    case UntilKind.GameEnd:
                        // the game end clears the phase, the scene and the votings; the winner
                        // is the point of the step and must be listed
                        _ = allowed.Add("phase");
                        _ = allowed.Add("scene");
                        _ = allowed.Add("votings");
                        break;
                }
                break;
        }
    }

    private List<Voting> OpenVotings()
        => [.. game.Votings.Where(x => !x.Finished)];

    private void Continue()
    {
        var open = OpenVotings();
        var where = game.Phase?.CurrentScene?.LanguageId ?? game.Phase?.LanguageId ?? "(no phase)";
        if (open.Count == 0)
            game.Continue();
        else
        {
            // finishing a voting continues the game
            foreach (var voting in open)
                voting.FinishVoting(game);
        }
        CheckInvariants($"after continue from {where}");
    }

    private bool Reached(ContinueUntilAction until)
        => until.Kind switch
        {
            UntilKind.Phase => game.Phase?.LanguageId == until.Name,
            UntilKind.Scene => game.Phase?.CurrentScene?.LanguageId == until.Name,
            UntilKind.Voting => OpenVotings().Any(x => x.LanguageId == until.Name),
            _ => game.Phase is null && game.Winner is not null,
        };

    private void ContinueUntil(ContinueUntilAction until, List<string> problems)
    {
        if (Reached(until))
        {
            problems.Add("already reached before the step; continue-until moves the game at least once");
            return;
        }
        var visited = new List<string>();
        for (int i = 0; i < ContinueUntilAction.MaxSteps; i++)
        {
            if (game.Phase is null)
            {
                problems.Add(game.Winner is null
                    ? $"the game ended without a winner; visited: {string.Join(" -> ", visited)}"
                    : $"the game ended before reaching it; visited: {string.Join(" -> ", visited)}");
                return;
            }
            visited.Add(game.Phase.CurrentScene?.LanguageId ?? game.Phase.LanguageId);
            Continue();
            if (Reached(until))
                return;
        }
        problems.Add($"not reached after {ContinueUntilAction.MaxSteps} continue steps; visited: {string.Join(" -> ", visited.Distinct())}");
    }

    /// <param name="voter">with several open votings of the name, the one this player may vote in
    /// (e.g. the voting of each Healer)</param>
    private Voting? FindVoting(string name, List<string> problems, UserId? voter = null)
    {
        var open = OpenVotings();
        var matches = open.Where(x => x.LanguageId == name).ToList();
        if (matches.Count > 1 && voter is { } id && game.TryGetRole(id) is { } role)
            matches = [.. matches.Where(x => x.CanVote(game, role))];
        if (matches.Count == 1)
            return matches[0];
        var openNames = GameSnapshot.Join(open.Select(x => x.LanguageId));
        problems.Add(matches.Count == 0
            ? $"voting {name} is not open; open: {(openNames.Length > 0 ? openNames : "(none)")}"
            : $"voting {name} is open {matches.Count} times");
        return null;
    }

    private void Vote(VoteAction vote, List<string> problems)
    {
        Voting? previous = null;
        foreach (var voter in vote.By)
        {
            // a vote may finish the voting; the other players can't vote in it any more
            if (previous is { Finished: true } && !OpenVotings().Any(x => x.LanguageId == vote.Voting))
            {
                problems.Add($"the voting {vote.Voting} ended before {voter} voted");
                return;
            }
            if (!playerIds.TryGetValue(voter, out var voterId))
            {
                problems.Add($"unknown player {voter}");
                return;
            }
            if (FindVoting(vote.Voting, problems, voterId) is not { } voting)
                return;
            previous = voting;
            var option = voting.Options
                .Where(x => GameSnapshot.OptionName(game, x.option, playerNames) == vote.Target)
                .Select(x => (int?)x.id)
                .FirstOrDefault();
            if (option is null)
            {
                var options = voting.Options.Select(x => GameSnapshot.OptionName(game, x.option, playerNames));
                problems.Add($"{vote.Target} is no option of {vote.Voting}; options: {GameSnapshot.Join(options)}");
                return;
            }
            // the same checks as the server before a vote
            var error = game.TryGetRole(voterId) is not { } role || !voting.CanVote(game, role)
                ? "you are not allowed to vote"
                : !voting.Started
                ? "voting is not started"
                : voting.Vote(game, voterId, option.Value);
            CheckInvariants($"after the vote of {voter} in {vote.Voting}");
            if (error != vote.Error)
            {
                problems.Add(vote.Error is null
                    ? $"the vote of {voter} was rejected: {error}"
                    : $"the vote of {voter} should be rejected with '{vote.Error}', got {(error is null ? "no error" : $"'{error}'")}");
                return;
            }
        }
    }
}
