using System.Text.Json;
using Test.Logic.Basic.AutoStep.Mode;
using Test.Tools;
using Werewolf.Theme;
using Werewolf.Theme.Labels;
using ErrorMessage = Werewolf.Theme.Events.ErrorMessage;

namespace Test.Logic.Basic.AutoStep;

[TestClass]
public class AutoStepTest
{
    private static async Task<(Runner<Mode_Mode> runner, GameRoom room, Character_User user)> Setup()
    {
        var runner = new Runner<Mode_Mode>()
            .InitChars<Character_User>(2);
        var room = runner.GameRoom;
        room.AutoFinishRounds = false;
        await room.StartGameAsync();
        return (runner, room, room.GetCharacter<Character_User>(0));
    }

    private static bool Has<TLabel>(Character character)
        where TLabel : class, ICharacterLabel
        => character.Labels.GetEffect<TLabel>() is not null;

    [TestMethod]
    public async Task AutoStepRunsWithTheFollowingStep()
    {
        var (_, room, user) = await Setup();
        var sequence = new Sequence_Mixed(room, user);
        AreEqual(4, sequence.MaxStep);
        AreEqual(2, sequence.VisibleMaxStep);
        IsFalse(sequence.IsHidden);

        // normal step: one per call
        sequence.Continue(room);
        IsTrue(Has<Label_First>(user));
        IsFalse(Has<Label_Second>(user));
        AreEqual(1, sequence.VisibleStep);
        AreEqual("first", sequence.VisibleStepName);

        // auto step runs at once together with the next step
        sequence.Continue(room);
        IsTrue(Has<Label_Second>(user));
        IsTrue(Has<Label_Third>(user));
        AreEqual(2, sequence.VisibleStep);
        AreEqual("third", sequence.VisibleStepName);
        IsTrue(sequence.Active);

        // the last auto step runs and the sequence ends in the same call
        sequence.Continue(room);
        IsTrue(Has<Label_Fourth>(user));
        IsFalse(sequence.Active);
        AreEqual(2, sequence.VisibleStep);
        AreEqual("third", sequence.VisibleStepName);
    }

    [TestMethod]
    public async Task OnlyAutoStepsRunAtOnceAndAreHidden()
    {
        var (_, room, user) = await Setup();
        var sequence = new Sequence_OnlyAuto(room, user);
        IsTrue(sequence.IsHidden);
        AreEqual(0, sequence.VisibleMaxStep);

        room.AddSequence(sequence);
        AreEqual(1, room.Sequences.Count);
        // not shown to the players
        var json = WriteSendSequences(room);
        AreEqual(0, json.GetProperty("sequences").GetArrayLength(), json.ToString());

        room.Continue(true);
        IsTrue(Has<Label_First>(user));
        IsTrue(Has<Label_Second>(user));
        IsFalse(sequence.Active);
        AreEqual(0, room.Sequences.Count);
    }

    [TestMethod]
    public async Task SendSequencesCountsOnlyVisibleSteps()
    {
        var (_, room, user) = await Setup();
        room.AddSequence(new Sequence_Mixed(room, user));
        room.Continue(true);
        room.Continue(true);

        var json = WriteSendSequences(room);
        var list = json.GetProperty("sequences");
        AreEqual(1, list.GetArrayLength(), json.ToString());
        var entry = list[0];
        AreEqual("third", entry.GetProperty("step-name").GetString());
        AreEqual(2, entry.GetProperty("step-index").GetInt32());
        AreEqual(2, entry.GetProperty("step-max").GetInt32());
    }

    /// <summary>
    /// The compiler forbids `spawn` in auto steps. Indirect spawns (e.g. through labels) can only
    /// be found at runtime: they are reported as logic error but still executed.
    /// </summary>
    [TestMethod]
    public async Task SpawnInAutoStepIsReported()
    {
        var (runner, room, user) = await Setup();
        runner.ClearEvents();
        room.AddSequence(new SpawningAutoSequence(room, user));
        IsFalse(runner.HasCapturedEvents<ErrorMessage>());

        room.Continue(true);
        IsTrue(runner.HasCapturedEvents<ErrorMessage>(x => x.Message.Contains("OnlyAuto")));
    }

    private sealed class SpawningAutoSequence(GameRoom game, Character target) : Sequence
    {
        public override int MaxStep => 1;

        public override string Name => "SpawningAuto";

        public override bool IsAutoStep(int step) => true;

        protected override string? GetName(int step) => "spawn";

        protected override void ExecuteStep(GameRoom game1, int step)
            => game.AddSequence(new Sequence_OnlyAuto(game, target));
    }

    private static JsonElement WriteSendSequences(GameRoom room)
    {
        using var m = new MemoryStream();
        using (var w = new Utf8JsonWriter(m))
        {
            w.WriteStartObject();
            new Werewolf.Theme.Events.SendSequences().WriteContent(w, room, room.Users.Values.First().User);
            w.WriteEndObject();
        }
        return JsonDocument.Parse(m.ToArray()).RootElement.Clone();
    }
}
