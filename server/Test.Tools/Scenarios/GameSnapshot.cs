using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Werewolf.Theme;
using Werewolf.Theme.Events;
using Werewolf.User;

namespace Test.Tools.Scenarios;

/// <summary>
/// The state of a game that scenario tests compare, as flat paths with text values:
/// <list type="bullet">
/// <item><c>phase</c>, <c>scene</c>: the current names (missing after the game end)</item>
/// <item><c>votings.&lt;name&gt;</c> = <c>open</c> for every open voting, with the details
/// <c>votings.&lt;name&gt;.voters</c> and <c>.options</c></item>
/// <item><c>alive.&lt;player&gt;</c> = <c>true</c>/<c>false</c>, <c>role.&lt;player&gt;</c>,
/// <c>faction.&lt;player&gt;</c> (in a mode with factions)</item>
/// <item><c>labels.&lt;player&gt;</c>: the labels of the character (missing if none)</item>
/// <item><c>role_hidden</c>: the players whose role is hidden (<c>hide_role</c>; missing if
/// none)</item>
/// <item><c>seat.&lt;player&gt;</c>: the seat number (1…n) in the running game; the order of
/// <c>setup.players</c> is the seating order</item>
/// <item><c>seen.&lt;viewer&gt;.&lt;target&gt;</c>: the role a living player sees for another
/// player (dead players see what the room options allow, that is engine behavior)</item>
/// <item>who voted for what is not part of the state; a vote step checks that the vote is
/// accepted</item>
/// <item><c>winner</c>: the winners after the game end (<c>[]</c> if nobody won), <c>win</c>: the name of the win that
/// ended it</item>
/// <item><c>notifications.&lt;id&gt;</c>: the players of each notification sent during the
/// step (<c>[]</c> if it names nobody)</item>
/// </list>
/// Lists are sorted and joined with <c>", "</c>.
/// </summary>
public sealed class GameSnapshot
{
    private readonly SortedDictionary<string, string> values;

    private GameSnapshot(SortedDictionary<string, string> values) => this.values = values;

    public static GameSnapshot Empty { get; } = new(new(StringComparer.Ordinal));

    public IReadOnlyDictionary<string, string> Values => values;

    public string? this[string path] => values.TryGetValue(path, out var value) ? value : null;

    /// <summary>
    /// Detail paths (voters and options of a voting, the seats) are only checked when a test
    /// lists them; they are not part of the strict diff.
    /// </summary>
    public static bool IsDetail(string path)
        => (path.StartsWith("votings.", StringComparison.Ordinal) && path.Count(x => x == '.') >= 2)
            || path.StartsWith("seat.", StringComparison.Ordinal);

    public static string Join(IEnumerable<string> values)
        => string.Join(", ", values.Order(StringComparer.Ordinal));

    /// <summary>
    /// The name of a generated type without its prefix (<c>Label_Major</c> → <c>Major</c>).
    /// </summary>
    public static string TypeName(Type type)
    {
        var name = type.Name;
        var index = name.IndexOf('_');
        return index >= 0 ? name[(index + 1)..] : name;
    }

    public static GameSnapshot Take(GameRoom game, IReadOnlyDictionary<UserId, string> players, IEnumerable<GameEvent> stepEvents)
    {
        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        string Player(UserId id) => players.TryGetValue(id, out var name) ? name : $"<{id}>";

        if (game.Phase is { } phase)
        {
            values["phase"] = phase.LanguageId;
            if (phase.CurrentScene is { } scene)
                values["scene"] = scene.LanguageId;
        }

        foreach (var voting in game.Votings.Where(x => !x.Finished))
        {
            var prefix = $"votings.{voting.LanguageId}";
            values[prefix] = "open";
            values[$"{prefix}.voters"] = Join(voting.GetVoter(game)
                .Select(x => game.TryGetId(x) is { } id ? Player(id) : x.Name));
            values[$"{prefix}.options"] = Join(voting.Options.Select(x => OptionName(game, x.option, players)));
        }

        var characters = players
            .Select(x => (name: x.Value, character: game.TryGetRole(x.Key)))
            .Where(x => x.character is not null)
            .ToList();
        foreach (var (name, character) in characters)
        {
            values[$"alive.{name}"] = character!.Enabled ? "true" : "false";
            values[$"role.{name}"] = CharacterName(game, character.GetType());
            if (character.Faction is { } faction)
                values[$"faction.{name}"] = faction.Name;
            if (game.Phase is not null && game.SeatOf(players.First(x => x.Value == name).Key) is int seat)
                values[$"seat.{name}"] = seat.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var labels = character.Labels.GetEffects<Werewolf.Theme.Labels.ICharacterLabel>()
                .Select(x => TypeName(x.GetType()))
                .ToList();
            if (labels.Count > 0)
                values[$"labels.{name}"] = Join(labels);
        }

        var hidden = characters.Where(x => x.character!.RoleHidden).Select(x => x.name).ToList();
        if (hidden.Count > 0)
            values["role_hidden"] = Join(hidden);

        foreach (var (viewerName, viewer) in characters.Where(x => x.character!.Enabled))
        {
            var viewerId = game.TryGetId(viewer!);
            if (viewerId is null || !game.Users.TryGetValue(viewerId.Value, out var viewerEntry))
                continue;
            foreach (var (targetName, target) in characters)
            {
                if (ReferenceEquals(viewer, target) || game.TryGetId(target!) is not { } targetId)
                    continue;
                var seen = Character.GetSeenRole(game, null, viewerEntry.User, targetId, target!);
                if (seen is not null)
                    values[$"seen.{viewerName}.{targetName}"] = CharacterName(game, seen);
            }
        }

        if (game.Winner is { } winner)
        {
            // [] = the game ended without winners
            values["winner"] = Join(winner.winner.ToArray().Select(Player)) is { Length: > 0 } list ? list : "[]";
            if (winner.win is { } win)
                values["win"] = win;
        }

        foreach (var group in stepEvents.OfType<PlayerNotification>().GroupBy(x => x.NotificationId))
            values[$"notifications.{group.Key}"] = Join(group.SelectMany(x => x.Player.ToArray()).Select(Player)) is { Length: > 0 } list ? list : "[]";

        return new GameSnapshot(values);
    }

    /// <summary>
    /// The name of a vote option in a scenario: the player for a character option, <c>role:&lt;Name&gt;</c>
    /// for a role option, otherwise the option's language id (e.g. <c>None</c>).
    /// </summary>
    public static string OptionName(GameRoom game, VoteOption option, IReadOnlyDictionary<UserId, string> players)
        => option is CharacterOption { Player: var player } && game.TryGetId(player) is { } id
            && players.TryGetValue(id, out var name)
            ? name
            : option is RoleOption { Role: var role }
            ? $"role:{CharacterName(game, role)}"
            : option.LangId;

    private static string CharacterName(GameRoom game, Type type)
        => game.Theme?.GetCharacterName(type) ?? TypeName(type);

    /// <summary>
    /// The same state without the notifications, which belong to one step only.
    /// </summary>
    public GameSnapshot WithoutNotifications()
        => new(new SortedDictionary<string, string>(
            values.Where(x => !x.Key.StartsWith("notifications.", StringComparison.Ordinal)).ToDictionary(),
            StringComparer.Ordinal));

    public override string ToString()
    {
        var sb = new StringBuilder();
        foreach (var (path, value) in values)
            _ = sb.Append("  ").Append(path).Append(": ").Append(value).Append('\n');
        return sb.ToString();
    }
}
