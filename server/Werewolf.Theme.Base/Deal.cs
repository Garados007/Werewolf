using Werewolf.User;

namespace Werewolf.Theme;

/// <summary>
/// Deals the roles of the room configuration to the players before a game starts. Roles with
/// spare cards (<see cref="GameMode.GetSpareCount"/>) bring that many extra cards to the deck:
/// <list type="number">
/// <item>The deck has <c>n = p + Σ spare</c> cards (<c>p</c> players); the positions below
/// <c>p</c> are the seats in their order.</item>
/// <item>Every card of a role with spares goes first, to a random free position. A position of
/// <c>p</c> or more means the role isn't dealt.</item>
/// <item>Every dealt role with spares takes its spare cards from the cards nobody has: the first
/// ones of <see cref="Character.SelectSpares"/> (it gets them shuffled), without it random ones.
/// Too few is an error that names the role.</item>
/// <item>The other players get the remaining cards at random, except the roles with spares:
/// they are only dealt in step 2 or become spare cards. What is left is unused.</item>
/// </list>
/// The random numbers come from <see cref="Tools.GetRandom"/>: a seed makes the deal
/// repeatable.
/// </summary>
internal static class Deal
{
    /// <summary>
    /// Deals the roles to the players of <paramref name="game"/> (its <see
    /// cref="GameRoom.Seats"/>). Returns an error and changes nothing if the roles don't fit.
    /// </summary>
    public static string? Run(GameRoom game)
    {
        if (game.Theme is not GameMode theme)
            return "the room has no game mode";
        var seats = game.Seats;
        var players = seats.Count;
        // a fixed order of the cards: with a seed the deal is the same every time
        var cards = game.RoleConfiguration
            .Where(x => x.Value > 0)
            .OrderBy(x => x.Key, StringComparer.Ordinal)
            .SelectMany(x => Enumerable.Repeat(x.Key, x.Value))
            .ToList();
        var spareOf = cards.Distinct().ToDictionary(x => x, x => Math.Max(0, theme.GetSpareCount(x)));
        if (cards.Count != players + cards.Sum(x => spareOf[x]))
            return "some roles are missing or there are too many roles defined";
        var types = new Dictionary<string, Type>();
        foreach (var name in spareOf.Keys)
        {
            if (theme.CreateCharacter(name) is not Character probe)
                return $"the mode has no role {name}";
            types[name] = probe.GetType();
        }

        // step 2: the roles with spares take random positions
        var slots = new string?[cards.Count];
        var free = Enumerable.Range(0, cards.Count).ToList();
        foreach (var card in cards.Where(x => spareOf[x] > 0))
        {
            var index = (int)Tools.GetRandom(free.Count);
            slots[free[index]] = card;
            free.RemoveAt(index);
        }
        var roles = new Character?[players];
        for (var seat = 0; seat < players; seat++)
            if (slots[seat] is string name)
                roles[seat] = theme.CreateCharacter(name);

        // step 3: the cards nobody has, shuffled; the dealt roles with spares take theirs
        var pool = cards.Where(x => spareOf[x] == 0)
            .Concat(slots.Skip(players).OfType<string>())
            .ToList();
        Shuffle(pool);
        var spares = new List<string>?[players];
        for (var seat = 0; seat < players; seat++)
        {
            if (roles[seat] is not Character role || slots[seat] is not string name)
                continue;
            var count = spareOf[name];
            var offered = pool.Select(x => types[x]).ToList();
            var chosen = role.SelectSpares(game, offered) ?? offered;
            var taken = new List<string>(count);
            var rest = new List<string>(pool);
            foreach (var type in chosen)
            {
                if (taken.Count == count)
                    break;
                var index = rest.FindIndex(x => types[x] == type);
                if (index < 0)
                    continue;
                taken.Add(rest[index]);
                rest.RemoveAt(index);
            }
            if (taken.Count < count)
                return $"the role {name} needs {count} spare cards but only {taken.Count} fit";
            pool = rest;
            spares[seat] = taken;
        }

        // step 4: the other players get the remaining cards without spares
        for (var seat = 0; seat < players; seat++)
        {
            if (roles[seat] is not null)
                continue;
            var index = pool.FindIndex(x => spareOf[x] == 0);
            if (index < 0)
                return "there are not enough cards for every player";
            roles[seat] = theme.CreateCharacter(pool[index]);
            pool.RemoveAt(index);
        }

        var entries = new GameUserEntry[players];
        for (var seat = 0; seat < players; seat++)
        {
            if (!game.Users.TryGetValue(seats[seat], out var entry) || roles[seat] is null)
                return "a player left during the deal";
            entries[seat] = entry;
        }
        for (var seat = 0; seat < players; seat++)
        {
            var role = roles[seat]!;
            role.Spares = spares[seat] is { } taken ? [.. taken.Select(x => types[x])] : [];
            entries[seat].Character = role;
        }
        game.UnusedCards = [.. pool.Select(x => types[x])];
        return null;
    }

    private static void Shuffle<T>(List<T> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = (int)Tools.GetRandom(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
