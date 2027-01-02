using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Test.Tools.Scenarios;

/// <summary>
/// Reads a scenario file. Every mistake is reported with its line; the parser stops at the
/// first one (a scenario file is small, the next run shows the next mistake).
/// </summary>
public static class ScenarioParser
{
    public sealed class ScenarioFormatException(string path, int line, string message)
        : Exception($"{path}({line}): {message}")
    {
        public int Line { get; } = line;
    }

    /// <param name="path">the file to read</param>
    /// <param name="displayPath">the path in messages (default: <paramref name="path"/>)</param>
    public static Scenario Load(string path, string? displayPath = null)
        => Parse(displayPath ?? path, File.ReadAllText(path));

    public static Scenario Parse(string path, string text)
    {
        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(text));
        }
        catch (YamlException e)
        {
            throw new ScenarioFormatException(path, (int)e.Start.Line, e.Message);
        }
        if (stream.Documents.Count != 1)
            throw new ScenarioFormatException(path, 1, "expected exactly one YAML document");
        return new Reader(path).Read(stream.Documents[0].RootNode);
    }

    private sealed class Reader(string path)
    {
        private ScenarioFormatException Error(YamlNode node, string message)
            => new(path, Line(node), message);

        private static int Line(YamlNode node) => (int)node.Start.Line;

        private YamlMappingNode Map(YamlNode node, string what)
            => node as YamlMappingNode ?? throw Error(node, $"{what} must be a mapping");

        private string Scalar(YamlNode node, string what)
            => node is YamlScalarNode { Value: { } value } && value.Length > 0
                ? value
                : throw Error(node, $"{what} must be a non-empty value");

        private List<string> ScalarOrList(YamlNode node, string what)
            => node switch
            {
                YamlSequenceNode seq => [.. seq.Children.Select(x => Scalar(x, what))],
                _ => [Scalar(node, what)],
            };

        private bool Bool(YamlNode node, string what)
            => Scalar(node, what) switch
            {
                "true" => true,
                "false" => false,
                var other => throw Error(node, $"{what} must be true or false, not '{other}'"),
            };

        private string Key(KeyValuePair<YamlNode, YamlNode> entry)
            => entry.Key is YamlScalarNode { Value: { } key }
                ? key
                : throw Error(entry.Key, "keys must be plain names");

        private void OnlyKeys(YamlMappingNode map, string what, params string[] allowed)
        {
            foreach (var entry in map.Children)
                if (!allowed.Contains(Key(entry)))
                    throw Error(entry.Key, $"unknown key '{Key(entry)}' in {what}; allowed: {string.Join(", ", allowed)}");
        }

        private static YamlNode? Get(YamlMappingNode map, string key)
            => map.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

        private YamlNode Require(YamlMappingNode map, string key, string what)
            => Get(map, key) ?? throw Error(map, $"{what} needs '{key}'");

        public Scenario Read(YamlNode root)
        {
            var map = Map(root, "the file");
            OnlyKeys(map, "the file", "name", "mode", "modes", "setup", "steps");
            var name = Scalar(Require(map, "name", "the file"), "name");
            List<string> modes;
            YamlNode modesNode;
            if (Get(map, "mode") is { } mode)
            {
                if (Get(map, "modes") is not null)
                    throw Error(mode, "use either 'mode' or 'modes'");
                modes = [Scalar(mode, "mode")];
                modesNode = mode;
            }
            else
            {
                modesNode = Require(map, "modes", "the file");
                modes = ScalarOrList(modesNode, "modes");
            }
            var setup = ReadSetup(Map(Require(map, "setup", "the file"), "setup"));
            var stepsNode = Require(map, "steps", "the file") as YamlSequenceNode
                ?? throw Error(map, "steps must be a list");
            var steps = new List<ScenarioStep>();
            foreach (var step in stepsNode.Children)
                steps.Add(ReadStep(step, steps.Count + 1));
            if (steps.Count == 0)
                throw Error(stepsNode, "steps must not be empty");
            return new Scenario(path, name, modes, Line(modesNode), setup, steps);
        }

        private static readonly string[] configKeys = [.. RoomOptions.Options.Keys];

        private ScenarioSetup ReadSetup(YamlMappingNode map)
        {
            OnlyKeys(map, "setup", "seed", "config", "settings", "players", "unused");
            var seed = 0;
            if (Get(map, "seed") is { } seedNode && !int.TryParse(Scalar(seedNode, "seed"), out seed))
                throw Error(seedNode, "seed must be a number");
            var config = new Dictionary<string, bool>();
            if (Get(map, "config") is { } configNode)
            {
                var configMap = Map(configNode, "config");
                OnlyKeys(configMap, "config", configKeys);
                foreach (var entry in configMap.Children)
                    config[Key(entry)] = Bool(entry.Value, Key(entry));
            }
            var settings = new Dictionary<string, ScenarioSetting>();
            if (Get(map, "settings") is { } settingsNode)
            {
                // the declarations are in the mode; the runner checks names and values
                foreach (var entry in Map(settingsNode, "settings").Children)
                    settings[Key(entry)] = new(Scalar(entry.Value, Key(entry)), Line(entry.Value));
            }
            var playersNode = Require(map, "players", "setup") as YamlSequenceNode
                ?? throw Error(map, "players must be a list");
            var players = new List<ScenarioPlayer>();
            foreach (var playerNode in playersNode.Children)
            {
                var player = Map(playerNode, "a player");
                OnlyKeys(player, "a player", "name", "role", "spares");
                var nameNode = Require(player, "name", "a player");
                var name = Scalar(nameNode, "name");
                // names are parts of state paths (alive.<name>) and of lists ("a, b")
                if (!name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
                    throw Error(nameNode, $"a player name has only letters, digits, _ and -, not '{name}'");
                if (players.Any(x => x.Name == name))
                    throw Error(player, $"player {name} is defined twice");
                var spares = Get(player, "spares") is { } sparesNode ? ScalarOrList(sparesNode, "spares") : [];
                players.Add(new ScenarioPlayer(name, Scalar(Require(player, "role", "a player"), "role"), spares, Line(player)));
            }
            if (players.Count == 0)
                throw Error(playersNode, "players must not be empty");
            var unusedNode = Get(map, "unused");
            var unused = unusedNode is not null ? ScalarOrList(unusedNode, "unused") : [];
            return new ScenarioSetup(config, seed, players, settings, unused, Line(unusedNode ?? map));
        }

        private ScenarioStep ReadStep(YamlNode node, int number)
        {
            var map = Map(node, "a step");
            OnlyKeys(map, "a step", "do", "expect");
            var action = ReadAction(Require(map, "do", "a step"));
            var expect = new List<Expectation>();
            if (Get(map, "expect") is { } expectNode)
                ReadExpect(Map(expectNode, "expect"), expect);
            return new ScenarioStep(number, Line(map), action, expect);
        }

        private ScenarioAction ReadAction(YamlNode node)
        {
            if (node is YamlScalarNode)
            {
                return Scalar(node, "do") switch
                {
                    "start" => new StartAction(),
                    "continue" => new ContinueAction(),
                    "skip" => new SkipAction(),
                    var other => throw Error(node, $"unknown action '{other}'; allowed: start, continue, skip, vote, finish, continue-until"),
                };
            }
            var map = Map(node, "do");
            if (Get(map, "vote") is { } vote)
            {
                OnlyKeys(map, "vote", "vote", "by", "target", "error");
                return new VoteAction(
                    Scalar(vote, "vote"),
                    ScalarOrList(Require(map, "by", "vote"), "by"),
                    Scalar(Require(map, "target", "vote"), "target"),
                    Get(map, "error") is { } error ? Scalar(error, "error") : null
                );
            }
            if (Get(map, "finish") is { } finish)
            {
                OnlyKeys(map, "finish", "finish");
                return new FinishAction(Scalar(finish, "finish"));
            }
            if (Get(map, "continue-until") is { } until)
            {
                OnlyKeys(map, "continue-until", "continue-until");
                if (until is YamlScalarNode)
                {
                    return Scalar(until, "continue-until") == "game-end"
                        ? new ContinueUntilAction(UntilKind.GameEnd, "")
                        : throw Error(until, "continue-until needs 'game-end' or one of phase, scene, voting");
                }
                var untilMap = Map(until, "continue-until");
                OnlyKeys(untilMap, "continue-until", "phase", "scene", "voting");
                if (untilMap.Children.Count != 1)
                    throw Error(untilMap, "continue-until needs exactly one of phase, scene, voting");
                var (key, value) = (Key(untilMap.Children.First()), untilMap.Children.First().Value);
                var kind = key switch
                {
                    "phase" => UntilKind.Phase,
                    "scene" => UntilKind.Scene,
                    _ => UntilKind.Voting,
                };
                return new ContinueUntilAction(kind, Scalar(value, key));
            }
            throw Error(map, "unknown action; allowed: start, continue, skip, vote, finish, continue-until");
        }

        private static string? JoinSorted(IEnumerable<string> values)
        {
            var list = values.Order(StringComparer.Ordinal).ToList();
            return list.Count == 0 ? null : string.Join(", ", list);
        }

        /// <summary>
        /// A list, or <c>none</c> for no value (the path doesn't exist).
        /// </summary>
        private List<string>? ListOrNone(YamlNode node, string what)
            => node switch
            {
                YamlSequenceNode seq => [.. seq.Children.Select(x => Scalar(x, what))],
                YamlScalarNode { Value: "none" } => null,
                _ => throw Error(node, $"{what} must be a list or none"),
            };

        private string? JoinOrNone(YamlNode node, string what)
            => ListOrNone(node, what) is { } list ? JoinSorted(list) : null;

        private string? NameOrNone(YamlNode node, string what)
            => Scalar(node, what) is var value && value == "none" ? null : value;

        private void ReadExpect(YamlMappingNode map, List<Expectation> result)
        {
            OnlyKeys(map, "expect", "phase", "scene", "votings", "alive", "role", "faction", "labels", "role_hidden", "seat", "seen", "winner", "win", "notifications");
            foreach (var entry in map.Children)
            {
                var key = Key(entry);
                var value = entry.Value;
                switch (key)
                {
                    case "phase":
                    case "scene":
                    case "win":
                        result.Add(new(key, NameOrNone(value, key), Line(value)));
                        break;
                    case "role_hidden":
                        // [] and none: no hidden role
                        result.Add(new(key, JoinOrNone(value, key) is { Length: > 0 } hidden ? hidden : null, Line(value)));
                        break;
                    case "winner":
                        // [] = the game ended without winners, none = it didn't end
                        result.Add(new(key, ListOrNone(value, key) is { } winners ? JoinSorted(winners) ?? "[]" : null, Line(value)));
                        break;
                    case "votings":
                        foreach (var voting in Map(value, key).Children)
                        {
                            var name = Key(voting);
                            if (voting.Value is YamlScalarNode)
                            {
                                var state = Scalar(voting.Value, name);
                                if (state is not ("open" or "closed"))
                                    throw Error(voting.Value, $"a voting is open, closed or a mapping with voters/options, not '{state}'");
                                result.Add(new($"votings.{name}", state == "open" ? "open" : null, Line(voting.Value)));
                                continue;
                            }
                            var details = Map(voting.Value, name);
                            OnlyKeys(details, name, "voters", "options");
                            result.Add(new($"votings.{name}", "open", Line(details)));
                            foreach (var detail in details.Children)
                                result.Add(new($"votings.{name}.{Key(detail)}", JoinOrNone(detail.Value, Key(detail)), Line(detail.Value)));
                        }
                        break;
                    case "alive":
                        foreach (var player in Map(value, key).Children)
                            result.Add(new($"alive.{Key(player)}", Bool(player.Value, Key(player)) ? "true" : "false", Line(player.Value)));
                        break;
                    case "role":
                    case "faction":
                        foreach (var player in Map(value, key).Children)
                            result.Add(new($"{key}.{Key(player)}", Scalar(player.Value, Key(player)), Line(player.Value)));
                        break;
                    case "seat":
                        foreach (var player in Map(value, key).Children)
                            result.Add(new($"seat.{Key(player)}", Scalar(player.Value, Key(player)), Line(player.Value)));
                        break;
                    case "labels":
                        foreach (var player in Map(value, key).Children)
                            result.Add(new($"labels.{Key(player)}", JoinOrNone(player.Value, Key(player)), Line(player.Value)));
                        break;
                    case "notifications":
                        // [] = sent without players, none = not sent
                        foreach (var notification in Map(value, key).Children)
                            result.Add(new($"notifications.{Key(notification)}",
                                ListOrNone(notification.Value, Key(notification)) is { } players ? JoinSorted(players) ?? "[]" : null,
                                Line(notification.Value)));
                        break;
                    case "seen":
                        foreach (var viewer in Map(value, key).Children)
                            foreach (var target in Map(viewer.Value, Key(viewer)).Children)
                                result.Add(new($"seen.{Key(viewer)}.{Key(target)}", Scalar(target.Value, Key(target)), Line(target.Value)));
                        break;
                }
            }
        }
    }
}
