using System.Collections;
using System.Globalization;
using System.Text;
using OneOf;
using OneOf.Types;
using Werewolf.Theme.Labels;

namespace Werewolf.Theme;

/// <summary>
/// An extra argument of an <c>assert</c> in a w5logic invariant: <c>name = value</c> or just a
/// value (<see cref="Name"/> is <c>null</c>).
/// </summary>
public sealed record InvariantArgument(string? Name, object? Value);

/// <summary>
/// A failed <c>assert</c> of a w5logic invariant.
/// </summary>
/// <param name="Invariant">the name of the invariant</param>
/// <param name="Location">the place of the <c>assert</c>: <c>path:line</c>, the path relative to
/// the folder of the w5logic sources</param>
/// <param name="Message">the message of the <c>assert</c></param>
/// <param name="Arguments">the extra arguments in their debug form (see
/// <see cref="InvariantReport.Format"/>)</param>
public sealed record InvariantFailure(
    string Invariant,
    string Location,
    string Message,
    IReadOnlyList<(string? Name, string Value)> Arguments)
{
    /// <summary>
    /// <c>invariant Name (path:line): message</c>, then one line per argument
    /// (<c>name = value</c>, or the value of an argument without a name).
    /// </summary>
    public override string ToString()
    {
        var sb = new StringBuilder();
        _ = sb.Append(CultureInfo.InvariantCulture, $"invariant {Invariant} ({Location}): {Message}");
        foreach (var (name, value) in Arguments)
            _ = sb.Append("\n    ").Append(name is null ? value : $"{name} = {value}");
        return sb.ToString();
    }
}

/// <summary>
/// Collects the failed asserts of one check of the w5logic invariants (see
/// <see cref="GameMode.CheckInvariants"/>). The tests run the invariants; the server never does.
/// </summary>
/// <param name="playerName">the name of the player of a character in the messages; by default
/// the user name</param>
public sealed class InvariantReport(Func<GameRoom, Character, string>? playerName = null)
{
    private readonly List<InvariantFailure> failures = [];

    public IReadOnlyList<InvariantFailure> Failures => failures;

    /// <summary>
    /// The <c>assert</c> of an invariant: adds a failure if <paramref name="condition"/> is false.
    /// The arguments are only computed for a failure; if that throws, the failure names the
    /// exception instead of the arguments.
    /// </summary>
    public void Assert(GameRoom game, bool condition, string invariant, string location, string message,
        Func<InvariantArgument[]>? arguments = null)
    {
        if (condition)
            return;
        List<(string? Name, string Value)> args;
        try
        {
            args = [.. (arguments?.Invoke() ?? []).Select(x => (x.Name, Format(game, x.Value)))];
        }
        catch (Exception e)
        {
            args = [(null, $"the arguments threw {Describe(e)}")];
        }
        failures.Add(new InvariantFailure(invariant, location, message, args));
    }

    /// <summary>
    /// Runs one invariant. An exception ends only this invariant: it becomes a failure with the
    /// exception and the first line of its stack trace, and the next invariant runs.
    /// </summary>
    /// <param name="invariant">the name of the invariant</param>
    /// <param name="location">the place of the invariant: <c>path:line</c></param>
    /// <param name="check">the generated method of the invariant</param>
    public void Run(string invariant, string location, Action check)
    {
        try
        {
            check();
        }
        catch (Exception e)
        {
            var at = e.StackTrace?.Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0);
            failures.Add(new InvariantFailure(invariant, location, $"threw {Describe(e)}",
                at is null ? [] : [("at", at)]));
        }
    }

    private static string Describe(Exception e)
        => $"{e.GetType().Name}: {e.Message}";

    /// <summary>
    /// The debug form of a value of the logic:
    /// <list type="bullet">
    /// <item>character: <c>Alice (Werewolf, enabled, labels: [Major, LovedOne {partner = Bob}])</c></item>
    /// <item>label: <c>LovedOne {partner = Bob}</c> (a character in it by its player name)</item>
    /// <item>voting: <c>DailyVote (voters: Alice, Bob; votes: Alice → Bob)</c></item>
    /// <item>option: <c>option None</c>; the option of a character is the character</item>
    /// <item>type and element: kind and name, e.g. <c>phase Night</c>, <c>character Werewolf</c></item>
    /// <item>the game: <c>game</c></item>
    /// <item>collection: <c>[a, b]</c>, characters sorted; optional: <c>none</c> or the value</item>
    /// <item>number, bool: as written; string: in quotes</item>
    /// </list>
    /// </summary>
    public string Format(GameRoom game, object? value)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        return value switch
        {
            null or None => "none",
            IOneOf oneOf => Format(game, oneOf.Value),
            string text => Quote(text),
            bool flag => flag ? "true" : "false",
            long number => number.ToString(CultureInfo.InvariantCulture),
            int number => number.ToString(CultureInfo.InvariantCulture),
            Player player => FormatCharacter(game, player.Character),
            Character character => FormatCharacter(game, character),
            ILabel label => FormatLabel(game, label),
            Voting voting => FormatVoting(game, voting),
            CharacterOption option => FormatCharacter(game, option.Player.Character),
            VoteOption option => $"option {OptionName(option)}",
            Type type => TypeName(type),
            GameRoom => "game",
            Phase or Scene or Sequence or Event => TypeName(value.GetType()),
            IEnumerable items => FormatCollection(game, [.. items.Cast<object?>()]),
            _ => value.ToString() ?? "",
        };
    }

    /// <summary>
    /// <c>[a, b]</c>. Characters (and their options) are sorted: their order comes from the
    /// players of the room, which have no fixed order. Other values keep their order.
    /// </summary>
    private string FormatCollection(GameRoom game, List<object?> items)
    {
        var formatted = items.Select(x => Format(game, x));
        if (items.Count > 0 && items.All(x => x is Player or Character or CharacterOption))
            formatted = formatted.Order(StringComparer.Ordinal);
        return $"[{string.Join(", ", formatted)}]";
    }

    private string Name(GameRoom game, Character character)
        => playerName?.Invoke(game, character) ?? DefaultName(game, character);

    private static string DefaultName(GameRoom game, Character character)
        => game.TryGetId(character) is { } id && game.Users.TryGetValue(id, out var entry)
            ? entry.User.Config.Username
            : "?";

    private string FormatCharacter(GameRoom game, Character character)
        => $"{Name(game, character)} ({character.Name}, {(character.Enabled ? "enabled" : "disabled")}, "
            + $"labels: [{string.Join(", ", character.Labels.Select(x => FormatLabel(game, x)))}])";

    /// <summary>The name of the label and its <c>with</c> fields (<c>Member_*</c> of the generated class).</summary>
    private string FormatLabel(GameRoom game, ILabel label)
    {
        var fields = label.GetType().GetProperties()
            .Where(x => x.Name.StartsWith("Member_", StringComparison.Ordinal) && x.GetIndexParameters().Length == 0)
            .Select(x => $"{x.Name["Member_".Length..]} = {FormatShort(game, x.GetValue(label))}")
            .ToList();
        var name = ShortName(label.GetType());
        return fields.Count == 0 ? name : $"{name} {{{string.Join(", ", fields)}}}";
    }

    /// <summary>A value inside another one: a character by its player name.</summary>
    private string FormatShort(GameRoom game, object? value)
        => value switch
        {
            Player player => Name(game, player.Character),
            Character character => Name(game, character),
            CharacterOption option => Name(game, option.Player.Character),
            VoteOption option => OptionName(option),
            _ => Format(game, value),
        };

    /// <summary>The voters and the votes sorted by name: they are sets.</summary>
    private string FormatVoting(GameRoom game, Voting voting)
    {
        var voters = voting.GetVoter(game).Select(x => Name(game, x.Character)).ToList();
        var votes = new List<string>();
        foreach (var (_, option) in voting.Options)
            foreach (var user in option.Users)
            {
                var voter = game.TryGetRole(user) is { } character ? Name(game, character) : "?";
                votes.Add($"{voter} → {FormatShort(game, option)}");
            }
        return $"{voting.LanguageId} (voters: {List(voters)}; votes: {List(votes)})";
    }

    private static string List(List<string> items)
        => items.Count == 0 ? "none" : string.Join(", ", items.Order(StringComparer.Ordinal));

    private static string OptionName(VoteOption option)
        => option.GetType().Name.StartsWith("Option_", StringComparison.Ordinal)
            ? ShortName(option.GetType())
            : option.LangId;

    private static readonly (string Prefix, string Kind)[] Kinds =
    [
        ("Mode_", "mode"), ("Phase_", "phase"), ("Scene_", "scene"), ("Label_", "label"),
        ("Character_", "character"), ("Voting_", "voting"), ("Option_", "option"), ("Win_", "win"),
        ("Sequence_", "sequence"), ("Event_", "event"),
    ];

    /// <summary><c>Phase_Night</c> → <c>phase Night</c>; another type by its name.</summary>
    private static string TypeName(Type type)
    {
        foreach (var (prefix, kind) in Kinds)
            if (type.Name.StartsWith(prefix, StringComparison.Ordinal))
                return $"{kind} {type.Name[prefix.Length..]}";
        return type.Name;
    }

    /// <summary>The name of a generated class without its prefix (<c>Label_Major</c> → <c>Major</c>).</summary>
    private static string ShortName(Type type)
    {
        var index = type.Name.IndexOf('_');
        return index >= 0 ? type.Name[(index + 1)..] : type.Name;
    }

    private static string Quote(string text)
        => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r") + "\"";
}

/// <summary>
/// The values the built-ins of the w5logic invariants read (<c>@phase</c>, <c>seen_role</c>,
/// <c>voters</c>, ...). They only read the game.
/// </summary>
public static class InvariantTools
{
    /// <summary><c>@phase</c>: the current phase; none before the start and after the end.</summary>
    public static OneOf<Phase, None> CurrentPhase(GameRoom game)
        => game.Phase is { } phase ? phase : new None();

    /// <summary><c>@scene</c>: the current scene; none without a phase or between two scenes.</summary>
    public static OneOf<Scene, None> CurrentScene(GameRoom game)
        => game.Phase?.CurrentScene is { } scene ? scene : new None();

    /// <summary>
    /// <c>@game_running</c>: a game runs. It has a phase; false before the first start and after
    /// the end.
    /// </summary>
    public static bool IsGameRunning(GameRoom game)
        => game.Phase is not null;

    /// <summary>
    /// <c>@game_over</c>: the results of a finished game are available. A game was started
    /// (every start and stop counts the <see cref="GameRoom.ExecutionRound"/> up) and doesn't run
    /// any more; false before the first start and while a game runs.
    /// </summary>
    public static bool IsGameOver(GameRoom game)
        => game.ExecutionRound > 0 && !IsGameRunning(game);

    /// <summary><c>@winner</c>: the characters of the winners; empty while the game runs.</summary>
    public static IEnumerable<Player> Winners(GameRoom game)
        => game.Winner is { } winner
            ? winner.winner.ToArray().Select(game.TryGetPlayer).OfType<Player>().ToList()
            : [];

    /// <summary>
    /// <c>@win</c>: the name of the win condition that ended the game; null while the game runs
    /// and after a game without one. The generated code maps it to the type of the win.
    /// </summary>
    public static string? Win(GameRoom game)
        => game.Winner?.win;

    /// <summary>
    /// <c>seen_role(@viewer, @target)</c>: the role the player of <paramref name="viewer"/> sees
    /// for <paramref name="target"/>, like the server shows it (the game rules, then the
    /// <c>view</c> func of the target).
    /// </summary>
    public static Type SeenRole(GameRoom game, Player viewer, Player target)
    {
        if (game.TryGetId(viewer) is { } viewerId && game.Users.TryGetValue(viewerId, out var entry)
            && game.TryGetId(target) is { } targetId
            && Character.GetSeenRole(game, game.Winner?.round, entry.User, targetId, target.Character) is { } seen)
            return seen;
        return viewer == target ? target.Character.GetType() : target.Character.ViewRole(game, viewer);
    }

    /// <summary><c>voters($v)</c>: the characters that may vote in the voting.</summary>
    public static IEnumerable<Player> Voters(GameRoom game, Voting voting)
        => voting.GetVoter(game).ToList();

    /// <summary>
    /// <c>in_voter_scope($v, $c)</c>: whether the player belongs to the players who may vote in the
    /// voting at all (<c>voters</c>), without <c>can_vote</c>.
    /// </summary>
    public static bool InVoterScope(GameRoom game, Voting voting, Player character)
        => voting.InVoterScope(character.Character);

    /// <summary>
    /// <c>choice($v, $c)</c>: the option the player of the character voted for; none if they
    /// didn't vote. With several options (<c>target multi_each</c>) the first one.
    /// </summary>
    public static OneOf<VoteOption, None> Choice(GameRoom game, Voting voting, Player character)
    {
        if (game.TryGetId(character) is not { } id)
            return new None();
        foreach (var (_, option) in voting.Options)
            if (option.Users.Contains(id))
                return option;
        return new None();
    }

    /// <summary><c>options($v)</c>: the options of the voting.</summary>
    public static IEnumerable<VoteOption> Options(Voting voting)
        => voting.Options.Select(x => x.option).ToList();
}
