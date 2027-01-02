using System.Text.Json;
using Werewolf.User;

namespace Werewolf.Theme.Events;

/// <summary>
/// The seating order changed (see <see cref="GameRoom.Seats"/>). Writes the order at the time it
/// is sent, so several changes in a row send the current order each time.
/// </summary>
public class SeatsChanged : GameEvent
{
    public override bool CanSendTo(GameRoom game, UserInfo user)
        => true;

    public override void WriteContent(Utf8JsonWriter writer, GameRoom game, UserInfo user)
        => WriteSeats(writer, game);

    /// <summary>Writes the property <c>seats</c>: the user ids in the seating order.</summary>
    public static void WriteSeats(Utf8JsonWriter writer, GameRoom game)
    {
        writer.WriteStartArray("seats");
        foreach (var id in game.Seats)
            writer.WriteStringValue(id);
        writer.WriteEndArray();
    }
}
