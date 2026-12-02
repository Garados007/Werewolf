using System.Text.Json;
using Werewolf.User;

namespace Werewolf.Theme.Events;

/// <summary>
/// An error message for the clients. It is sent as a reply to a client request (with the
/// <see cref="Tag"/> of the request) or broadcast by the game when the game logic hits an
/// implementation error.
/// </summary>
public sealed class ErrorMessage(string message) : GameEvent
{
    public string Message { get; } = message;

    /// <summary>
    /// The tag of the client request this message replies to. <c>null</c> if it is not a reply.
    /// </summary>
    public string? Tag { get; init; }

    public override bool CanSendTo(GameRoom game, UserInfo user)
        => true;

    public override void WriteContent(Utf8JsonWriter writer, GameRoom game, UserInfo user)
    {
        writer.WriteString("_tag", Tag);
        writer.WriteString("error", Message);
    }
}
