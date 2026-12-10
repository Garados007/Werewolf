using System.Diagnostics;
using System.Text.Json;
using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme;

namespace Test.Logic.Engine;

/// <summary>
/// Game events are serialized lazily on thread pool threads (one task per websocket connection in
/// GameController.OnGameEvent), while the game logic keeps changing the room. These tests run the
/// producer and the serializer in parallel. A race cannot be triggered deterministically, so they
/// repeat the interleaving for a fixed time; before the fix they failed within a few milliseconds
/// with a NullReferenceException or "Collection was modified".
/// </summary>
[TestClass]
public class SequenceConcurrencyTest
{
    private sealed class OneStepSequence : Sequence
    {
        public override int MaxStep => 1;

        public override string Name => "Test";

        protected override string? GetName(int step) => "Step";

        public override void Continue(GameRoom game)
        {
            Next();
            Stop();
        }
    }

    [TestMethod]
    [Timeout(30_000)]
    public async Task SendSequencesWhileSequencesChange()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        await room.StartGameAsync();
        // Keep the game in its current scene: no automatic scene change and no voting that blocks
        // Continue() from working on the sequences.
        room.AutoFinishRounds = false;
        room.ClearVotings();
        var user = room.Users.Values.First().User;

        var duration = TimeSpan.FromSeconds(1);
        using var stop = new CancellationTokenSource();
        Exception? producerError = null;
        var producer = Task.Run(() =>
        {
            try
            {
                var sw = Stopwatch.StartNew();
                while (sw.Elapsed < duration && !stop.IsCancellationRequested)
                {
                    room.AddSequence(new OneStepSequence());
                    room.AddSequence(new OneStepSequence());
                    room.Continue(); // finishes and removes both sequences
                }
            }
            catch (Exception e)
            {
                producerError = e;
            }
        });

        var serialized = 0;
        Exception? serializerError = null;
        while (!producer.IsCompleted)
        {
            try
            {
                using var m = new MemoryStream();
                using var w = new Utf8JsonWriter(m);
                w.WriteStartObject();
                new Werewolf.Theme.Events.SendSequences().WriteContent(w, room, user);
                w.WriteEndObject();
                w.Flush();
                serialized++;
            }
            catch (Exception e)
            {
                serializerError = e;
                stop.Cancel();
                break;
            }
        }
        await producer;

        IsNull(producerError, producerError?.ToString());
        IsNull(serializerError, $"after {serialized} serializations: {serializerError}");
        IsTrue(serialized > 0, "serializer never ran");
        AreEqual(0, room.Sequences.Count);
    }
}
