using System.Text.Json;
using Werewolf.User;

namespace Werewolf.Theme.Events;

public sealed class SendSequences : GameEvent
{
    public override bool CanSendTo(GameRoom game, UserInfo user)
    => true;

    public override void WriteContent(Utf8JsonWriter writer, GameRoom game, UserInfo user)
    {
        writer.WriteStartArray("sequences");
        foreach (var sequence in game.Sequences)
        {
            // auto steps and sequences with only auto steps are bookkeeping, not shown
            if (sequence.IsHidden)
                continue;
            writer.WriteStartObject();
            writer.WriteString("name", sequence.Name);
            writer.WriteString("step-name", sequence.VisibleStepName);
            writer.WriteNumber("step-index", sequence.VisibleStep);
            writer.WriteNumber("step-max", sequence.VisibleMaxStep);
            sequence.WriteMeta(writer, game, user);
            writer.WriteEndObject(); // {}
        }
        writer.WriteEndArray(); // sequences
        writer.WriteBoolean("auto-skip", game.AutoFinishRounds && game.Votings.Count == 0);
    }
}
