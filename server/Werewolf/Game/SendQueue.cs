using System.Threading.Channels;
using MaxLib.WebServer.WebSocket;

namespace Werewolf.Game;

/// <summary>
/// Sends the events of one WebSocket connection one after another, in the order they were
/// queued, so the client gets them in the order the server produced them.
/// <para>
/// Queuing never blocks, so the game logic can queue events while it holds its locks. One loop
/// per connection sends them; it holds no thread while the queue is empty. The events are
/// serialized when they are sent, not when they are queued.
/// </para>
/// </summary>
public sealed class SendQueue
{
    private readonly Channel<EventBase> channel;
    private readonly Func<EventBase, Task> send;
    private volatile bool aborted;
    private volatile bool completed;

    /// <summary>
    /// <c>false</c> after <see cref="Complete" /> or <see cref="Abort" /> (also called after a
    /// network error). While open, <see cref="TryEnqueue" /> only fails if the queue is full.
    /// </summary>
    public bool IsOpen => !completed;

    /// <summary>
    /// Completes when the loop has stopped: after <see cref="Complete" /> and all queued events
    /// are sent, after <see cref="Abort" />, or after a send failed with a network error.
    /// </summary>
    public Task Completion { get; }

    /// <param name="capacity">Maximum number of queued events. 0 or less: no limit.</param>
    /// <param name="send">Sends one event. Called by one loop, never twice at the same time.</param>
    public SendQueue(int capacity, Func<EventBase, Task> send)
    {
        this.send = send;
        channel = capacity > 0
            ? Channel.CreateBounded<EventBase>(new BoundedChannelOptions(capacity)
            {
                // TryWrite returns false when the queue is full
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
            })
            : Channel.CreateUnbounded<EventBase>(new UnboundedChannelOptions
            {
                SingleReader = true,
            });
        Completion = Task.Run(RunAsync);
    }

    /// <summary>
    /// Queue an event. Returns <c>false</c> if the queue is full or stopped.
    /// </summary>
    public bool TryEnqueue(EventBase @event)
        => !aborted && channel.Writer.TryWrite(@event);

    /// <summary>
    /// Accept no more events; the queued ones are still sent.
    /// </summary>
    public void Complete()
    {
        completed = true;
        _ = channel.Writer.TryComplete();
    }

    /// <summary>
    /// Stop now; the queued events are dropped.
    /// </summary>
    public void Abort()
    {
        aborted = true;
        Complete();
    }

    private async Task RunAsync()
    {
        await foreach (var @event in channel.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (aborted)
                return;
            try
            {
                await send(@event).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
            {
                // the connection is gone: drop the rest instead of failing on each event
                Serilog.Log.Debug(e, "Stop sending: {type} could not be sent", @event.GetType().Name);
                Abort();
                return;
            }
            catch (Exception e)
            {
                // a single event that cannot be sent (e.g. a serializer bug): skip it
                Serilog.Log.Error(e, "Cannot send {type}", @event.GetType().Name);
            }
        }
    }
}
