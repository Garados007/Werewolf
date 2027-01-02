using System.Runtime.InteropServices;
using OneOf;
using OneOf.Types;
using Werewolf.Theme.Labels;
using Werewolf.User;

namespace Werewolf.Theme;

public static class Tools
{
    private static readonly ThreadLocal<Random> rng = new(() => new Random());

    public static List<T> AsList<T>(this IEnumerable<T> @enum)
    {
        return @enum is List<T> list ? list : @enum.ToList();
    }

    public static void SetSeed(int seed)
    {
        rng.Value = new Random(seed);
    }

    /// <summary>
    /// Gives the current thread an unseeded random generator again, e.g. after a test used
    /// <see cref="SetSeed"/>.
    /// </summary>
    public static void ResetSeed()
    {
        rng.Value = new Random();
    }

    private static object? Setting(GameRoom game, string name)
        => game.ModeSettings.TryGetValue(name, out var value) ? value
            : throw new InvalidOperationException($"the mode setting {name} has no value");

    /// <summary>The value of a bool setting (<c>setting(name)</c>).</summary>
    public static bool SettingBool(GameRoom game, string name) => (bool)Setting(game, name)!;

    /// <summary>The value of an int setting.</summary>
    public static long SettingInt(GameRoom game, string name) => (long)Setting(game, name)!;

    /// <summary>The value of a string setting, or the id of the chosen option of an option setting.</summary>
    public static string SettingString(GameRoom game, string name) => (string)Setting(game, name)!;

    /// <summary>The character of the player a character setting names; none without one.</summary>
    public static OneOf<Player, None> SettingCharacter(GameRoom game, string name)
        => Setting(game, name) is UserId user && game.TryGetPlayer(user) is { } player
            ? player : new None();

    public static long GetRandom(long max)
    {
        return rng.Value!.NextInt64(max);
    }

    public static List<List<T>> Split<T>(long chunks, IEnumerable<T> col)
    {
        if (chunks <= 1)
            return [col.ToList()];
        int size = (int)Math.Min(chunks, int.MaxValue);
        var result = new List<List<T>>(size);
        for (int i = 0; i < size; ++i)
            result.Add([]);
        var offset = 0;
        foreach (var item in col)
        {
            result[offset].Add(item);
            offset = (offset + 1) % size;
        }
        return result;
    }

    public static List<T> Shuffle<T>(IEnumerable<T> col)
    {
        var source = col.ToList();
        rng.Value!.Shuffle(CollectionsMarshal.AsSpan(source));
        return source;
    }

    public static OneOf<TResult, None> GetField<TLabel, TResult>(Labels.ILabel item, Func<TLabel, TResult> accessor)
        where TLabel : Labels.ILabel
        where TResult : notnull
    {
#pragma warning disable IDE0046 // In bedingten Ausdruck konvertieren
        if (item is TLabel value)
            return accessor(value);
        else return new None();
#pragma warning restore IDE0046 // In bedingten Ausdruck konvertieren
    }

    public static List<T> GetCol<T>(int index, List<List<T>> col)
    {
        return index < 0 || index >= col.Count ? [] : col[index];
    }

    public static List<T> GetCol<T>(int index, IEnumerable<List<T>> col)
    {
        if (index < 0)
            return [];
        foreach (var item in col)
        {
            if (index == 0)
                return item;
            index--;
        }
        return [];
    }

    /// <summary><c>min(col)</c>: the smallest number; none if the collection is empty.</summary>
    public static OneOf<long, None> MinOrNone(this IEnumerable<long> col)
    {
        OneOf<long, None> result = new None();
        foreach (var item in col)
            if (!result.TryPickT0(out var current, out _) || item < current)
                result = item;
        return result;
    }

    /// <summary><c>max(col)</c>: the largest number; none if the collection is empty.</summary>
    public static OneOf<long, None> MaxOrNone(this IEnumerable<long> col)
    {
        OneOf<long, None> result = new None();
        foreach (var item in col)
            if (!result.TryPickT0(out var current, out _) || item > current)
                result = item;
        return result;
    }

    public static OneOf<T, None> Get<T>(this List<T> col, long index)
    {
        return index < 0 || index >= col.Count || index >= int.MaxValue ?
            new None() : col[(int)index];
    }

    public static OneOf<T, None> Get<T>(this IEnumerable<T> col, long index)
    {
        if (index < 0)
            return new None();
        foreach (var item in col)
        {
            if (index == 0)
                return item;
            index--;
        }
        return new None();
    }

    /// <summary>
    /// <c>option == character</c> in the logic: the option is the one of the character.
    /// </summary>
    public static bool IsOptionOf(VoteOption option, Player character)
        => option is CharacterOption x && x.Player == character;

    public static List<T> Rewrap<T>(T item)
    {
        return [item];
    }

    public static IEnumerable<List<T>> Rewrap<T>(IEnumerable<T> col)
    {
        foreach (var item in col)
            yield return [item];
    }

    public static IEnumerable<List<T>> Rewrap<T>(List<T> col)
    {
        foreach (var item in col)
            yield return [item];
    }

    public static ICharacterLabel Add(GameRoom game, Player character, ICharacterLabel label)
    {
        if (character.Labels.Contains(label))
            return label;
        _ = character.Labels.Add(label);
        label.OnAttachCharacter(game, label, character);
        return label;
    }

    public static IPhaseLabel Add(GameRoom game, Phase phase, IPhaseLabel label)
    {
        if (phase.Labels.Contains(label))
            return label;
        _ = phase.Labels.Add(label);
        label.OnAttachPhase(game, label, phase);
        return label;
    }

    public static ISceneLabel Add(GameRoom game, Scene scene, ISceneLabel label)
    {
        if (scene.Labels.Contains(label))
            return label;
        _ = scene.Labels.Add(label);
        label.OnAttachScene(game, label, scene);
        return label;
    }

    public static IVotingLabel Add(GameRoom game, Voting voting, IVotingLabel label)
    {
        if (voting.Labels.Contains(label))
            return label;
        _ = voting.Labels.Add(label);
        label.OnAttachVoting(game, label, voting);
        return label;
    }

    public static IGameRoomLabel Add(GameRoom game, IGameRoomLabel label)
    {
        if (game.Labels.Contains(label))
            return label;
        _ = game.Labels.Add(label);
        return label;
    }

    public static void Remove(GameRoom game, Player character, ICharacterLabel label)
    {
        _ = character.Labels.Remove(label);
        label.OnDetachCharacter(game, label, character);
    }

    public static void Remove(GameRoom game, Phase phase, IPhaseLabel label)
    {
        _ = phase.Labels.Remove(label);
        label.OnDetachPhase(game, label, phase);
    }

    public static void Remove(GameRoom game, Scene scene, ISceneLabel label)
    {
        _ = scene.Labels.Remove(label);
        label.OnDetachScene(game, label, scene);
    }

    public static void Remove(GameRoom game, Voting voting, IVotingLabel label)
    {
        _ = voting.Labels.Remove(label);
        label.OnDetachVoting(game, label, voting);
    }

    public static void Remove(GameRoom game, IGameRoomLabel label)
    {
        _ = game.Labels.Remove(label);
    }

    public static void Remove<T>(GameRoom game, Player character)
        where T : ICharacterLabel
    {
        foreach (var label in character.Labels.GetEffects<T>().ToArray())
            Remove(game, character, label);
    }

    public static void Remove<T>(GameRoom game, Phase phase)
        where T : IPhaseLabel
    {
        foreach (var label in phase.Labels.GetEffects<T>().ToArray())
            Remove(game, phase, label);
    }

    public static void Remove<T>(GameRoom game, Scene scene)
        where T : ISceneLabel
    {
        foreach (var label in scene.Labels.GetEffects<T>().ToArray())
            Remove(game, scene, label);
    }

    public static void Remove<T>(GameRoom game, Voting voting)
        where T : IVotingLabel
    {
        foreach (var label in voting.Labels.GetEffects<T>().ToArray())
            Remove(game, voting, label);
    }

    public static void Remove<T>(GameRoom game)
        where T : IGameRoomLabel
    {
        foreach (var label in game.Labels.GetEffects<T>().ToArray())
            Remove(game, label);
    }

    public static void MakeVisible(GameRoom game, ICharacterLabel target, Player viewer)
    {
        target.Visible.Add(viewer);
        foreach (var targetCharacter in game.AllPlayers)
            if (targetCharacter.Labels.Contains(target))
                game.SendEvent(new Events.OnRoleInfoChanged(targetCharacter));
    }

    public static void MakeVisible(GameRoom game, ICharacterLabel target, IEnumerable<Player> viewer)
    {
        foreach (var view in viewer)
            MakeVisible(game, target, view);
    }

    public static void MakeVisible(GameRoom game, Player target, Player viewer)
    {
        target.Visible.Add(viewer);
        game.SendEvent(new Events.OnRoleInfoChanged(target));
    }

    public static void MakeVisible(GameRoom game, Player target, IEnumerable<Player> viewer)
    {
        foreach (var view in viewer)
            MakeVisible(game, target, view);
    }

    public static void MakeInvisible(GameRoom game, ICharacterLabel target, Player viewer)
    {
        _ = target.Visible.Remove(viewer);
        foreach (var targetCharacter in game.AllPlayers)
            if (targetCharacter.Labels.Contains(target))
                game.SendEvent(new Events.OnRoleInfoChanged(targetCharacter));
    }

    public static void MakeInvisible(GameRoom game, ICharacterLabel target, IEnumerable<Player> viewer)
    {
        foreach (var view in viewer)
            MakeInvisible(game, target, view);
    }

    public static void MakeInvisible(GameRoom game, Player target, Player viewer)
    {
        _ = target.Visible.Remove(viewer);
        game.SendEvent(new Events.OnRoleInfoChanged(target));
    }

    public static void MakeInvisible(GameRoom game, Player target, IEnumerable<Player> viewer)
    {
        foreach (var view in viewer)
            MakeInvisible(game, target, view);
    }

    /// <summary><c>faction_of($c)</c>: the current faction of the character.</summary>
    public static Faction FactionOf(Player character)
        => character.Faction
            ?? throw new InvalidOperationException($"The character {character.Name} has no faction");

    /// <summary><c>set_faction($c, faction X)</c></summary>
    public static void SetFaction(Player character, Faction faction)
        => character.Faction = faction;

    /// <summary><c>has_faction($c, ...)</c>: the character is in one of the factions.</summary>
    public static bool HasFaction(Player character, params Faction[] factions)
        => character.Faction is { } faction && factions.Contains(faction);

    /// <summary><c>has_faction(character X, ...)</c>: the default faction of the role is one of the factions.</summary>
    public static bool HasFaction(GameRoom game, Type role, params Faction[] factions)
        => game.Theme?.GetDefaultFaction(role) is { } faction && factions.Contains(faction);

    /// <summary><c>spares($c)</c>: the spare cards of the player's current role instance.</summary>
    public static IEnumerable<Type> Spares(Player player)
        => player.HasCharacter ? player.Character.Spares : [];

    public static void Cancel(GameRoom game, Voting voting)
    {
        voting.Abort();
        game.RemoveVoting(voting);
    }

    /// <summary><c>spawn_chat("name", members)</c>: creates a chat room.</summary>
    public static Chats.ChatId SpawnChat(GameRoom game, string name, IEnumerable<Player> members)
        => game.ChatRooms.Spawn(name, members);

    /// <summary><c>get_chats("name")</c>: the ids of the rooms with this name.</summary>
    public static List<Chats.ChatId> FindChats(GameRoom game, string name)
        => [.. game.ChatRooms.Find(name)];

    /// <summary><c>get_chats()</c>: the ids of all rooms.</summary>
    public static List<Chats.ChatId> GetChats(GameRoom game)
        => [.. game.ChatRooms.All.Select(x => x.Id)];

    /// <summary><c>remove_chat(rooms)</c></summary>
    public static void RemoveChats(GameRoom game, IEnumerable<Chats.ChatId> rooms)
        => game.ChatRooms.Remove(rooms);

    /// <summary><c>add_to_chat(rooms, members)</c>: returns the rooms.</summary>
    public static List<Chats.ChatId> AddToChats(GameRoom game, IEnumerable<Chats.ChatId> rooms, IEnumerable<Player> members)
    {
        List<Chats.ChatId> ids = [.. rooms];
        game.ChatRooms.AddMembers(ids, members);
        return ids;
    }

    /// <summary><c>remove_from_chat(rooms, members)</c>: returns the rooms.</summary>
    public static List<Chats.ChatId> RemoveFromChats(GameRoom game, IEnumerable<Chats.ChatId> rooms, IEnumerable<Player> members)
    {
        List<Chats.ChatId> ids = [.. rooms];
        game.ChatRooms.RemoveMembers(ids, members);
        return ids;
    }

    /// <summary>
    /// <c>pin_chat_to_current_scene(rooms)</c>: returns the rooms. Outside of a scene it does
    /// nothing.
    /// </summary>
    public static List<Chats.ChatId> PinChats(GameRoom game, IEnumerable<Chats.ChatId> rooms)
    {
        List<Chats.ChatId> ids = [.. rooms];
        if (game.Phase?.CurrentScene is Scene scene)
            game.ChatRooms.Pin(ids, scene);
        return ids;
    }

    /// <summary><c>get_chat_members(rooms)</c>: each character once.</summary>
    public static List<Player> GetChatMembers(GameRoom game, IEnumerable<Chats.ChatId> rooms)
        => [.. game.ChatRooms.Members(rooms)];

    /// <summary>How many times the game entered the phase (<see cref="GameRoom.PhaseCount"/>).</summary>
    public static long PhaseCount(GameRoom game, Type phase) => game.PhaseCount(phase);

    /// <summary>Hides the role of the character when it is disabled (<see cref="Character.RoleHidden"/>).</summary>
    public static void HideRole(Player character) => character.RoleHidden = true;

    /// <summary>Shows the role of a disabled character again, if the room option allows it.</summary>
    public static void ShowRole(Player character) => character.RoleHidden = false;

    /// <summary><c>unlock_win()</c>: from now on the win conditions count.</summary>
    public static void UnlockWin(GameRoom game) => game.WinLocked = false;

    /// <summary>
    /// The nearest enabled character on the left of <paramref name="character"/> (the next lower
    /// seat, after seat 1 comes the last seat), or none if no other enabled character exists or
    /// <paramref name="character"/> has no seat in the game (<see cref="GameRoom.GameSeats"/>).
    /// <paramref name="character"/> itself may be disabled.
    /// </summary>
    public static OneOf<Player, None> LeftOf(GameRoom game, Player character)
        => Neighbour(game, character, -1);

    /// <summary>
    /// The nearest enabled character on the right of <paramref name="character"/> (the next
    /// higher seat), or none (see <see cref="LeftOf"/>).
    /// </summary>
    public static OneOf<Player, None> RightOf(GameRoom game, Player character)
        => Neighbour(game, character, 1);

    /// <summary>
    /// The nearest enabled characters on both sides of <paramref name="character"/>: two, one if
    /// both sides are the same character, none if no other enabled character exists.
    /// </summary>
    public static List<Player> Neighbours(GameRoom game, Player character)
    {
        var result = new List<Player>(2);
        if (LeftOf(game, character).TryPickT0(out var left, out _))
            result.Add(left);
        if (RightOf(game, character).TryPickT0(out var right, out _) && right != left)
            result.Add(right);
        return result;
    }

    private static OneOf<Player, None> Neighbour(GameRoom game, Player character, int step)
    {
        var seated = game.GameSeats
            .Select(id => game.TryGetPlayer(id))
            .ToList();
        var index = seated.IndexOf(character);
        if (index < 0)
            return new None();
        for (var i = 1; i < seated.Count; i++)
        {
            var other = seated[((index + step * i) % seated.Count + seated.Count) % seated.Count];
            if (other is not null && other != character && other.Enabled)
                return other;
        }
        return new None();
    }
}
