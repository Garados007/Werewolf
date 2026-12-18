using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme;

namespace Test.Logic.Engine;

/// <summary>
/// The sequences continue automatically 5 seconds after the last change. Every change starts a
/// timer; only the timer of the last change may continue the game, otherwise two timers that
/// fire together run the same step twice (e.g. the hunter shoots twice). The test replaces the
/// delay and fires the timers by hand.
/// </summary>
[TestClass]
public class AutoContinueSequenceTest
{
    private sealed class CountingSequence : Sequence
    {
        private int executed;

        public int Executed => Volatile.Read(ref executed);

        public override int MaxStep => 3;

        public override string Name => "Test";

        protected override string? GetName(int step) => "Step";

        protected override void ExecuteStep(GameRoom game, int step)
            => Interlocked.Increment(ref executed);
    }

    private sealed class ManualTimers
    {
        private readonly object sync = new();
        private readonly List<TaskCompletionSource> timers = [];

        public Task Delay(TimeSpan _)
        {
            var timer = new TaskCompletionSource();
            lock (sync)
            {
                timers.Add(timer);
                Monitor.PulseAll(sync);
            }
            return timer.Task;
        }

        /// <summary>
        /// Waits until <paramref name="count"/> timers were started and returns them.
        /// </summary>
        public TaskCompletionSource[] WaitFor(int count)
        {
            lock (sync)
            {
                while (timers.Count < count)
                    IsTrue(Monitor.Wait(sync, TimeSpan.FromSeconds(10)),
                        $"only {timers.Count} of {count} timers started");
                return [.. timers];
            }
        }
    }

    [TestMethod]
    [Timeout(30_000)]
    public async Task OnlyTheLastTimerContinues()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        room.BackgroundTimers = false;
        await room.StartGameAsync();
        // no voting may block Continue()
        room.ClearVotings();
        room.AutoFinishRounds = true;
        room.BackgroundTimers = true;
        var timers = new ManualTimers();
        room.AutoContinueDelay = timers.Delay;

        // two changes in a row start two timers
        var first = new CountingSequence();
        var second = new CountingSequence();
        room.AddSequence(first);
        room.AddSequence(second);
        var started = timers.WaitFor(2);

        // Both fire together: only the second one may continue the top sequence. SetResult runs
        // the code after the delay on this thread, so it is done when SetResult returns.
        foreach (var timer in started)
            timer.SetResult();
        // the continue starts a new timer
        _ = timers.WaitFor(3);

        AreEqual(0, first.Executed);
        AreEqual(1, second.Executed);
    }
}
