using MaxLib.WebServer.WebSocket;
using Werewolf.Game;
using Werewolf.Game.Events;

namespace Test.Server;

[TestClass]
public class SendQueueTest
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);

    private static Success Event(int id) => new() { Tag = id.ToString() };

    private static int Id(EventBase @event) => int.Parse(((Success)@event).Tag!);

    /// <summary>
    /// Records the sent events. A send can be held back until <see cref="Release" /> to fill
    /// the queue.
    /// </summary>
    private sealed class Sender
    {
        private readonly Lock sync = new();
        private readonly List<int> sent = [];
        private int running;
        private TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool hold;

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Overlapped { get; private set; }
        public Func<int, Exception?> Fail { get; set; } = _ => null;

        public List<int> Sent { get { lock (sync) return [.. sent]; } }

        public void Hold() => hold = true;

        public void Release()
        {
            hold = false;
            gate.TrySetResult();
        }

        public async Task Send(EventBase @event)
        {
            if (Interlocked.Increment(ref running) > 1)
                Overlapped = true;
            try
            {
                var id = Id(@event);
                Started.TrySetResult();
                if (hold)
                    await gate.Task.WaitAsync(timeout);
                await Task.Yield();
                if (Fail(id) is Exception e)
                    throw e;
                lock (sync)
                    sent.Add(id);
            }
            finally
            {
                _ = Interlocked.Decrement(ref running);
            }
        }
    }

    [TestMethod]
    public async Task SendsInQueueOrder()
    {
        var sender = new Sender();
        var queue = new SendQueue(0, sender.Send);
        for (int i = 0; i < 1000; i++)
            IsTrue(queue.TryEnqueue(Event(i)));
        queue.Complete();
        await queue.Completion.WaitAsync(timeout);
        CollectionAssert.AreEqual(Enumerable.Range(0, 1000).ToList(), sender.Sent);
        IsFalse(sender.Overlapped);
    }

    [TestMethod]
    public async Task KeepsTheOrderOfEachProducer()
    {
        var sender = new Sender();
        var queue = new SendQueue(0, sender.Send);
        // 4 threads queue at the same time: each one's events keep their order, no send overlaps
        await Task.WhenAll(Enumerable.Range(0, 4).Select(p => Task.Run(() =>
        {
            for (int i = 0; i < 250; i++)
                IsTrue(queue.TryEnqueue(Event(p * 1000 + i)));
        })));
        queue.Complete();
        await queue.Completion.WaitAsync(timeout);
        var sent = sender.Sent;
        AreEqual(1000, sent.Count);
        for (int p = 0; p < 4; p++)
            CollectionAssert.AreEqual(
                Enumerable.Range(p * 1000, 250).ToList(),
                sent.Where(id => id / 1000 == p).ToList());
        IsFalse(sender.Overlapped);
    }

    [TestMethod]
    public async Task FullQueueRefusesEvents()
    {
        var sender = new Sender();
        sender.Hold();
        var queue = new SendQueue(2, sender.Send);
        IsTrue(queue.TryEnqueue(Event(0)));
        await sender.Started.Task.WaitAsync(timeout); // event 0 is being sent, the queue is empty
        IsTrue(queue.TryEnqueue(Event(1)));
        IsTrue(queue.TryEnqueue(Event(2)));
        IsFalse(queue.TryEnqueue(Event(3)));
        IsTrue(queue.IsOpen); // full, not stopped
        sender.Release();
        queue.Complete();
        await queue.Completion.WaitAsync(timeout);
        AreEqual("0, 1, 2", string.Join(", ", sender.Sent));
    }

    [TestMethod]
    public async Task AbortDropsQueuedEvents()
    {
        var sender = new Sender();
        sender.Hold();
        var queue = new SendQueue(0, sender.Send);
        IsTrue(queue.TryEnqueue(Event(0)));
        await sender.Started.Task.WaitAsync(timeout);
        IsTrue(queue.TryEnqueue(Event(1)));
        IsTrue(queue.TryEnqueue(Event(2)));
        queue.Abort();
        IsFalse(queue.IsOpen);
        IsFalse(queue.TryEnqueue(Event(3)));
        sender.Release();
        await queue.Completion.WaitAsync(timeout);
        AreEqual("0", string.Join(", ", sender.Sent));
    }

    [TestMethod]
    public async Task NetworkErrorStopsSending()
    {
        var sender = new Sender { Fail = id => id == 1 ? new IOException("connection reset") : null };
        // hold the first send, so all events are queued before the error closes the queue
        sender.Hold();
        var queue = new SendQueue(0, sender.Send);
        for (int i = 0; i < 5; i++)
            IsTrue(queue.TryEnqueue(Event(i)));
        sender.Release();
        await queue.Completion.WaitAsync(timeout); // stops without Complete()
        AreEqual("0", string.Join(", ", sender.Sent));
        IsFalse(queue.IsOpen);
        IsFalse(queue.TryEnqueue(Event(5)));
    }

    [TestMethod]
    public async Task OtherErrorsSkipOnlyThatEvent()
    {
        var sender = new Sender { Fail = id => id == 1 ? new InvalidOperationException("bug") : null };
        var queue = new SendQueue(0, sender.Send);
        for (int i = 0; i < 3; i++)
            IsTrue(queue.TryEnqueue(Event(i)));
        queue.Complete();
        await queue.Completion.WaitAsync(timeout);
        AreEqual("0, 2", string.Join(", ", sender.Sent));
    }
}
