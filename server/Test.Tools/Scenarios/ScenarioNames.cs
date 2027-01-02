using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Test.Tools.Scenarios;

/// <summary>
/// Checks every name in a scenario (modes, roles, votings, scenes, phases, labels,
/// notifications, factions, wins) against the info JSON that the build of the mode group writes
/// (<c>modes/&lt;group&gt;/obj/w5logic/&lt;group&gt;.json</c>). A typo is reported before the
/// game runs, with the line and the known names.
/// </summary>
public static class ScenarioNames
{
    public static List<string> Validate(Scenario scenario, JsonElement info)
    {
        var problems = new List<string>();
        HashSet<string> Names(string key)
        {
            if (!info.TryGetProperty(key, out var value))
                return [];
            return value.ValueKind == JsonValueKind.Object
                ? [.. value.EnumerateObject().Select(x => x.Name)]
                : [.. value.EnumerateArray().Select(x => x.GetString() ?? "")];
        }
        var modes = Names("Modes");
        var characters = Names("Characters");
        var votings = Names("Votings");
        var scenes = Names("Scenes");
        var phases = Names("Phases");
        var labels = Names("Labels");
        var notifications = Names("PlayerNotification");
        var options = Names("Options");
        // the option of a multi_each voting that submits the choice
        _ = options.Add("stop-voting");
        var factions = Names("Factions");
        // the engine's own win can end a game of a group without factions
        var wins = Names("Wins").Append(Werewolf.Theme.WinCondition.OnlyOneFactionId).ToHashSet();
        var players = scenario.Setup.Players.Select(x => x.Name).ToHashSet();

        void Check(int line, string what, string name, HashSet<string> known)
        {
            if (!known.Contains(name))
                problems.Add($"line {line}: unknown {what} '{name}'; known: {string.Join(", ", known.Order(StringComparer.Ordinal))}");
        }

        // a role choice (a spare card) is named role:<Name>
        bool IsRoleChoice(int line, string name)
        {
            if (!name.StartsWith("role:", StringComparison.Ordinal))
                return false;
            Check(line, "role", name["role:".Length..], characters);
            return true;
        }

        foreach (var mode in scenario.Modes)
            Check(scenario.ModesLine, "mode", mode, modes);
        foreach (var player in scenario.Setup.Players)
        {
            Check(player.Line, "role", player.Role, characters);
            foreach (var spare in player.Spares)
                Check(player.Line, "role", spare, characters);
            // a vote target is a player or an option
            if (options.Contains(player.Name))
                problems.Add($"line {player.Line}: the player name {player.Name} is also the name of a vote option");
        }
        foreach (var role in scenario.Setup.Unused)
            Check(scenario.Setup.UnusedLine, "role", role, characters);
        foreach (var step in scenario.Steps)
        {
            switch (step.Action)
            {
                case VoteAction vote:
                    Check(step.Line, "voting", vote.Voting, votings);
                    foreach (var voter in vote.By)
                        Check(step.Line, "player", voter, players);
                    if (!players.Contains(vote.Target) && !IsRoleChoice(step.Line, vote.Target))
                        Check(step.Line, "player or option", vote.Target, options);
                    break;
                case FinishAction finish:
                    Check(step.Line, "voting", finish.Voting, votings);
                    break;
                case ContinueUntilAction { Kind: UntilKind.Phase } until:
                    Check(step.Line, "phase", until.Name, phases);
                    break;
                case ContinueUntilAction { Kind: UntilKind.Scene } until:
                    Check(step.Line, "scene", until.Name, scenes);
                    break;
                case ContinueUntilAction { Kind: UntilKind.Voting } until:
                    Check(step.Line, "voting", until.Name, votings);
                    break;
            }
            foreach (var expect in step.Expect)
            {
                var parts = expect.Path.Split('.');
                switch (parts[0])
                {
                    case "phase" when expect.Value is not null:
                        Check(expect.Line, "phase", expect.Value, phases);
                        break;
                    case "scene" when expect.Value is not null:
                        Check(expect.Line, "scene", expect.Value, scenes);
                        break;
                    case "win" when expect.Value is not null:
                        Check(expect.Line, "win", expect.Value, wins);
                        break;
                    case "votings":
                        Check(expect.Line, "voting", parts[1], votings);
                        if (parts.Length == 3 && expect.Value is not null)
                            foreach (var name in expect.Value.Split(", "))
                            {
                                if (parts[2] == "voters" || !(options.Contains(name) || IsRoleChoice(expect.Line, name)))
                                    Check(expect.Line, "player", name, players);
                            }
                        break;
                    case "alive" or "role" or "faction" or "labels" or "seat":
                        Check(expect.Line, "player", parts[1], players);
                        break;
                    case "seen":
                        Check(expect.Line, "player", parts[1], players);
                        Check(expect.Line, "player", parts[2], players);
                        break;
                    case "notifications":
                        Check(expect.Line, "notification", parts[1], notifications);
                        break;
                }
                if (parts[0] is "role" or "seen" && expect.Value is not null)
                    Check(expect.Line, "role", expect.Value, characters);
                if (parts[0] == "faction" && expect.Value is not null)
                    Check(expect.Line, "faction", expect.Value, factions);
                if (parts[0] == "labels" && expect.Value is not null)
                    foreach (var label in expect.Value.Split(", "))
                        Check(expect.Line, "label", label, labels);
                if (parts[0] is "winner" or "notifications" or "role_hidden" && expect.Value is not (null or "[]"))
                    foreach (var player in expect.Value.Split(", "))
                        Check(expect.Line, "player", player, players);
            }
        }
        return problems;
    }
}
