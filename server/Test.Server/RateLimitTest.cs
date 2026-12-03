using System.Net;
using Werewolf;

namespace Test.Server;

[TestClass]
public class RateLimitTest
{
    [TestMethod]
    [DataRow("5/60", 5, 60.0)]
    [DataRow(" 30 / 10 ", 30, 10.0)]
    [DataRow("1/0.5", 1, 0.5)]
    public void ParseRate(string text, int count, double seconds)
    {
        var rate = Rate.Parse(text, Rate.Unlimited);
        AreEqual(count, rate.Count);
        AreEqual(TimeSpan.FromSeconds(seconds), rate.Period);
        IsFalse(rate.IsUnlimited);
    }

    [TestMethod]
    [DataRow("off")]
    [DataRow("0")]
    [DataRow("0/60")]
    public void ParseUnlimited(string text)
    {
        IsTrue(Rate.Parse(text, new Rate(1, TimeSpan.FromSeconds(1))).IsUnlimited);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("abc")]
    [DataRow("5")]
    [DataRow("-1/5")]
    [DataRow("5/x")]
    public void ParseInvalidUsesFallback(string? text)
    {
        var fallback = new Rate(7, TimeSpan.FromSeconds(3));
        AreEqual(fallback, Rate.Parse(text, fallback));
    }

    [TestMethod]
    public void BucketAllowsBurstThenRefills()
    {
        var time = new ManualTime();
        var bucket = new TokenBucket(new Rate(3, TimeSpan.FromSeconds(30)), time);
        IsTrue(bucket.TryTake());
        IsTrue(bucket.TryTake());
        IsTrue(bucket.TryTake());
        IsFalse(bucket.TryTake());
        // one token every 10 s
        time.Advance(TimeSpan.FromSeconds(9));
        IsFalse(bucket.TryTake());
        time.Advance(TimeSpan.FromSeconds(1));
        IsTrue(bucket.TryTake());
        IsFalse(bucket.TryTake());
        // never more than the burst
        time.Advance(TimeSpan.FromHours(1));
        IsTrue(bucket.IsFull);
        for (int i = 0; i < 3; ++i)
            IsTrue(bucket.TryTake());
        IsFalse(bucket.TryTake());
    }

    [TestMethod]
    public void UnlimitedBucketNeverBlocks()
    {
        var bucket = new TokenBucket(Rate.Unlimited, new ManualTime());
        for (int i = 0; i < 10_000; ++i)
            IsTrue(bucket.TryTake());
    }

    [TestMethod]
    public void LimiterSeparatesKeysAndForgetsIdleOnes()
    {
        var time = new ManualTime();
        var limiter = new RateLimiter<IPAddress>(new Rate(2, TimeSpan.FromSeconds(60)), time);
        var a = IPAddress.Parse("203.0.113.1");
        var b = IPAddress.Parse("203.0.113.2");
        IsTrue(limiter.TryTake(a));
        IsTrue(limiter.TryTake(a));
        IsFalse(limiter.TryTake(a));
        IsTrue(limiter.TryTake(b));
        AreEqual(2, limiter.Count);

        // after the cleanup interval both buckets are full again and get dropped
        time.Advance(TimeSpan.FromMinutes(2));
        IsTrue(limiter.TryTake(b));
        AreEqual(1, limiter.Count);
        IsTrue(limiter.TryTake(a));
        IsTrue(limiter.TryTake(a));
        IsFalse(limiter.TryTake(a));
    }

    [TestMethod]
    public void FactorMultipliesTheAllowance()
    {
        var time = new ManualTime();
        var limiter = new RateLimiter<IPAddress>(new Rate(2, TimeSpan.FromSeconds(60)), time);
        var shared = IPAddress.Parse("203.0.113.1");
        for (int i = 0; i < 20; ++i)
            IsTrue(limiter.TryTake(shared, 10));
        IsFalse(limiter.TryTake(shared, 10));
        // the refill is multiplied as well: 20 per minute = 1 every 3 s
        time.Advance(TimeSpan.FromSeconds(3));
        IsTrue(limiter.TryTake(shared, 10));
        IsFalse(limiter.TryTake(shared, 10));
    }
}
