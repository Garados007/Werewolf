using Werewolf;

namespace Test.Server;

[TestClass]
public class IdleTrackerTest
{
    private static readonly TimeSpan timeout = TimeSpan.FromMinutes(5);

    [TestMethod]
    public void NewItemsGetTheFullTimeout()
    {
        var time = new ManualTime();
        var tracker = new IdleTracker<string>(timeout, time);
        AreEqual(0, tracker.Sweep([("a", false)]).Count);
        time.Advance(TimeSpan.FromMinutes(4));
        // "b" is seen the first time now, "a" is 4 minutes idle
        AreEqual(0, tracker.Sweep([("a", false), ("b", false)]).Count);
        time.Advance(TimeSpan.FromMinutes(1));
        CollectionAssert.AreEqual(new[] { "a" }, tracker.Sweep([("a", false), ("b", false)]));
        time.Advance(TimeSpan.FromMinutes(4));
        CollectionAssert.AreEqual(new[] { "b" }, tracker.Sweep([("b", false)]));
        AreEqual(0, tracker.Count);
    }

    [TestMethod]
    public void ActivityResetsTheTimer()
    {
        var time = new ManualTime();
        var tracker = new IdleTracker<string>(timeout, time);
        _ = tracker.Sweep([("a", true)]);
        time.Advance(TimeSpan.FromMinutes(4));
        _ = tracker.Sweep([("a", true)]);
        time.Advance(TimeSpan.FromMinutes(4));
        AreEqual(0, tracker.Sweep([("a", false)]).Count);
        time.Advance(TimeSpan.FromMinutes(1));
        CollectionAssert.AreEqual(new[] { "a" }, tracker.Sweep([("a", false)]));
    }

    [TestMethod]
    public void GoneItemsAreForgotten()
    {
        var time = new ManualTime();
        var tracker = new IdleTracker<string>(timeout, time);
        _ = tracker.Sweep([("a", false)]);
        time.Advance(TimeSpan.FromMinutes(4));
        // "a" was removed elsewhere and comes back later: it starts again
        _ = tracker.Sweep([]);
        AreEqual(0, tracker.Count);
        _ = tracker.Sweep([("a", false)]);
        time.Advance(TimeSpan.FromMinutes(4));
        AreEqual(0, tracker.Sweep([("a", false)]).Count);
    }

    [TestMethod]
    public void ZeroTimeoutDisablesTheTracker()
    {
        var time = new ManualTime();
        var tracker = new IdleTracker<string>(TimeSpan.Zero, time);
        _ = tracker.Sweep([("a", false)]);
        time.Advance(TimeSpan.FromHours(1));
        AreEqual(0, tracker.Sweep([("a", false)]).Count);
    }
}
