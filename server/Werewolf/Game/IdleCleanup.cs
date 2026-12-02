using Werewolf.User;

namespace Werewolf.Game;

/// <summary>
/// Removes lobbies without any online user and guests that are in no lobby, after the timeouts
/// in <see cref="ServerLimits" />. Normally a lobby is removed when its last user leaves, and a
/// guest when it leaves its lobby; this cleanup catches everything else (a lobby whose creator
/// never connected, a guest that never joined a lobby, ...).
/// </summary>
public sealed class IdleCleanup(GameController games, UserFactory users, ServerLimits limits,
    TimeProvider? time = null)
{
    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly IdleTracker<int> lobbies = new(limits.IdleLobbyTimeout, time);
    private readonly IdleTracker<UserId> guests = new(limits.UnusedGuestTimeout, time);

    /// <summary>
    /// Time between two sweeps. The real timeout is between the configured timeout and the
    /// timeout plus this interval.
    /// </summary>
    public static TimeSpan Interval { get; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Runs one sweep and returns the number of removed lobbies and guests.
    /// </summary>
    public (int Lobbies, int Guests) Sweep()
    {
        var removedLobbies = 0;
        var rooms = games.Rooms.ToList();
        foreach (var id in lobbies.Sweep(rooms.Select(x => (x.Id, x.Users.Values.Any(u => u.IsOnline)))))
            if (games.RemoveGame(id))
                removedLobbies++;
        // empty lobbies can't be used anymore (the creator left before anyone joined)
        foreach (var room in rooms)
            if (room.Users.IsEmpty && games.RemoveGame(room.Id))
                removedLobbies++;

        var members = games.Rooms.SelectMany(x => x.Users.Keys).ToHashSet();
        var removedGuests = 0;
        var cachedGuests = users.CachedUsers.Where(x => x.IsGuest).Select(x => (x.Id, members.Contains(x.Id)));
        foreach (var id in guests.Sweep(cachedGuests))
            if (users.RemoveCachedGuest(id))
                removedGuests++;

        if (removedLobbies > 0 || removedGuests > 0)
            Serilog.Log.Information("Cleanup: removed {lobbies} idle lobbies and {guests} unused guests",
                removedLobbies, removedGuests);
        return (removedLobbies, removedGuests);
    }

    /// <summary>
    /// Sweeps every <see cref="Interval" /> until <paramref name="cancellationToken" /> is
    /// cancelled.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).CAF())
            {
                try { _ = Sweep(); }
                catch (Exception e) { Serilog.Log.Error(e, "Cleanup failed"); }
            }
        }
        catch (OperationCanceledException) { }
    }
}
