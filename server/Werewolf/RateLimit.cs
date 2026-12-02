using System.Collections.Concurrent;
using System.Globalization;

namespace Werewolf;

/// <summary>
/// A rate like "5 per 60 seconds". Written as <c>&lt;count&gt;/&lt;seconds&gt;</c> in
/// <c>config.ini</c>, e.g. <c>5/60</c>. A count of 0 (or <c>0/1</c>, <c>off</c>, an empty value)
/// disables the limit.
/// </summary>
public readonly record struct Rate(int Count, TimeSpan Period)
{
    public static Rate Unlimited => new(0, TimeSpan.Zero);

    public bool IsUnlimited => Count <= 0 || Period <= TimeSpan.Zero;

    public static Rate Parse(string? value, Rate fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;
        value = value.Trim();
        if (value is "0" or "off")
            return Unlimited;
        var parts = value.Split('/', 2, StringSplitOptions.TrimEntries);
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            || count < 0 || seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
        {
            Serilog.Log.Warning("Invalid rate {value} in config, use {fallback}", value, fallback);
            return fallback;
        }
        return new Rate(count, TimeSpan.FromSeconds(seconds));
    }

    public override string ToString()
        => IsUnlimited ? "off" : $"{Count}/{Period.TotalSeconds.ToString(CultureInfo.InvariantCulture)}";
}

/// <summary>
/// Token bucket: holds up to <see cref="Rate.Count" /> tokens and refills
/// <see cref="Rate.Count" /> tokens per <see cref="Rate.Period" />. So a client can do a burst of
/// <c>Count</c> actions and after that one action every <c>Period / Count</c>. Thread safe.
/// </summary>
public sealed class TokenBucket
{
    private const double Epsilon = 1e-9;
    private readonly Rate rate;
    private readonly TimeProvider time;
    private readonly object @lock = new();
    private double tokens;
    private long lastRefill;

    public TokenBucket(Rate rate, TimeProvider? time = null)
    {
        this.rate = rate;
        this.time = time ?? TimeProvider.System;
        tokens = rate.Count;
        lastRefill = this.time.GetTimestamp();
    }

    /// <summary>
    /// Takes one token. Returns false if the bucket is empty.
    /// </summary>
    public bool TryTake()
    {
        if (rate.IsUnlimited)
            return true;
        lock (@lock)
        {
            Refill();
            // tolerance for rounding errors of the partial refills (0.9 + 0.1 < 1)
            if (tokens < 1 - Epsilon)
                return false;
            tokens = Math.Max(0, tokens - 1);
            return true;
        }
    }

    /// <summary>
    /// True if the bucket is full again, so it can be dropped without changing the behavior.
    /// </summary>
    public bool IsFull
    {
        get
        {
            if (rate.IsUnlimited)
                return true;
            lock (@lock)
            {
                Refill();
                return tokens >= rate.Count - Epsilon;
            }
        }
    }

    private void Refill()
    {
        var now = time.GetTimestamp();
        var elapsed = time.GetElapsedTime(lastRefill, now);
        lastRefill = now;
        tokens = Math.Min(rate.Count, tokens + rate.Count * (elapsed / rate.Period));
    }
}

/// <summary>
/// One <see cref="TokenBucket" /> per key (e.g. per client address). Full buckets are removed
/// from time to time, so the memory use only depends on the number of active clients.
/// </summary>
public sealed class RateLimiter<TKey>(Rate rate, TimeProvider? time = null)
    where TKey : notnull
{
    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<TKey, TokenBucket> buckets = new();
    private long lastCleanup = (time ?? TimeProvider.System).GetTimestamp();

    public Rate Rate { get; } = rate;

    /// <summary>
    /// Number of tracked keys (for tests and diagnostics).
    /// </summary>
    public int Count => buckets.Count;

    /// <summary>
    /// Takes one action from the allowance of <paramref name="key" />. A <paramref name="factor" />
    /// above 1 multiplies the allowance (burst and refill) of a new bucket for this key.
    /// </summary>
    public bool TryTake(TKey key, int factor = 1)
    {
        if (Rate.IsUnlimited)
            return true;
        Cleanup();
        return buckets.GetOrAdd(key, _ => new TokenBucket(
            factor > 1 ? Rate with { Count = Rate.Count * factor } : Rate,
            time
        )).TryTake();
    }

    private void Cleanup()
    {
        var last = Interlocked.Read(ref lastCleanup);
        var now = time.GetTimestamp();
        var interval = Rate.Period < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : Rate.Period;
        if (time.GetElapsedTime(last, now) < interval)
            return;
        if (Interlocked.CompareExchange(ref lastCleanup, now, last) != last)
            return; // another thread cleans up
        foreach (var (key, bucket) in buckets)
            if (bucket.IsFull)
                _ = buckets.TryRemove(new KeyValuePair<TKey, TokenBucket>(key, bucket));
    }
}
