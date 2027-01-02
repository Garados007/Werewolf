using System.Text.Json;
using Werewolf.Theme.Chats;
using Werewolf.User;

namespace Werewolf.Theme.Events;

public class GameEnd : GameEvent
{
    public override ChatServiceMessage? GetLogMessage()
        => new Chats.GameEndLog();

    public override bool CanSendTo(GameRoom game, UserInfo user)
        => true;

    public override void WriteContent(Utf8JsonWriter writer, GameRoom game, UserInfo user)
        => WriteResult(writer, game, game.Winner);

    /// <summary>
    /// The result of the last game, as <c>GameEnd</c> and the game data send it:
    /// <list type="bullet">
    /// <item><c>winner</c>: the ids of the winners, <c>null</c> without a result;</item>
    /// <item><c>win</c>: the name of the win that ended the game, <c>null</c> if there is none;</item>
    /// <item><c>factions</c>: user id → the faction of the player at the end of the game
    /// (<see cref="GameRoom.FinalFactions"/>); empty without a result and in a mode without
    /// factions;</item>
    /// <item><c>role-paths</c>: user id → the roles of a player who changed their role, in their
    /// order (<see cref="GameRoom.FinalRolePaths"/>); empty without a result;</item>
    /// <item><c>spares</c>: user id → the spare cards a player was dealt (<see
    /// cref="GameRoom.FinalSpares"/>); empty without a result;</item>
    /// <item><c>unused</c>: the cards nobody got (<see cref="GameRoom.FinalUnused"/>); empty
    /// without a result.</item>
    /// </list>
    /// </summary>
    public static void WriteResult(Utf8JsonWriter writer, GameRoom game,
        (uint round, ReadOnlyMemory<UserId> winner, string? win)? result)
    {
        if (result is not { } value)
        {
            writer.WriteNull("winner");
            writer.WriteNull("win");
            writer.WriteStartObject("factions");
            writer.WriteEndObject();
            writer.WriteStartObject("role-paths");
            writer.WriteEndObject();
            writer.WriteStartObject("spares");
            writer.WriteEndObject();
            writer.WriteStartArray("unused");
            writer.WriteEndArray();
            return;
        }
        writer.WriteStartArray("winner");
        foreach (var id in value.winner.Span)
            writer.WriteStringValue(id);
        writer.WriteEndArray();
        writer.WriteString("win", value.win);
        writer.WriteStartObject("factions");
        foreach (var (id, faction) in game.FinalFactions)
            writer.WriteString(id, faction);
        writer.WriteEndObject();
        writer.WriteStartObject("role-paths");
        foreach (var (id, path) in game.FinalRolePaths)
        {
            writer.WriteStartArray(id);
            foreach (var role in path)
                writer.WriteStringValue(role);
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
        writer.WriteStartObject("spares");
        foreach (var (id, cards) in game.FinalSpares)
        {
            writer.WriteStartArray(id);
            foreach (var card in cards)
                writer.WriteStringValue(card);
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
        writer.WriteStartArray("unused");
        foreach (var card in game.FinalUnused)
            writer.WriteStringValue(card);
        writer.WriteEndArray();
    }
}
