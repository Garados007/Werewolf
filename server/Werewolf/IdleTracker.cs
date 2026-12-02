namespace Werewolf;

/// <summary>
/// Remembers when items (lobbies, guests) were active the last time. <see cref="Sweep" /> is
/// called regularly with the current items and returns the ones that were inactive for at least
/// <see cref="Timeout" />. A new item counts as active when it is seen the first time, so it always
/// gets the full timeout. Thread safe.
/// </summary>
public sealed class IdleTracker<TKey>(TimeSpan timeout, TimeProvider? time = null)
    where TKey : notnull
{
    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly Dictionary<TKey, long> lastActive = [];

    public TimeSpan Timeout { get; } = timeout;

    /// <summary>
    /// Number of tracked items (for tests and diagnostics).
    /// </summary>
    public int Count
    {
        get
        {
            lock (lastActive)
                return lastActive.Count;
        }
    }

    /// <summary>
    /// Returns the keys of all items that are idle for at least <see cref="Timeout" /> and
    /// forgets them. Items that are no longer in <paramref name="items" /> are forgotten as well.
    /// A <see cref="Timeout" /> of zero or less disables the tracker (nothing is idle).
    /// </summary>
    public List<TKey> Sweep(IEnumerable<(TKey Key, bool Active)> items)
    {
        var idle = new List<TKey>();
        if (Timeout <= TimeSpan.Zero)
            return idle;
        var now = time.GetTimestamp();
        var seen = new HashSet<TKey>();
        lock (lastActive)
        {
            foreach (var (key, active) in items)
            {
                if (!seen.Add(key))
                    continue;
                if (active || !lastActive.TryGetValue(key, out var last))
                    lastActive[key] = now;
                else if (time.GetElapsedTime(last, now) >= Timeout)
                    idle.Add(key);
            }
            foreach (var key in lastActive.Keys.Where(x => !seen.Contains(x)).ToList())
                _ = lastActive.Remove(key);
            foreach (var key in idle)
                _ = lastActive.Remove(key);
        }
        return idle;
    }
}
