using System.Text.Json;
using Werewolf.User;

namespace Werewolf.Theme.Events;

public class RemoveVoting : GameEvent
{
    public ulong Id { get; }

    /// <summary>Only this user loses the voting; <c>null</c> for everyone.</summary>
    public UserId? Target { get; }

    public RemoveVoting(ulong id, UserId? target = null)
    {
        Id = id;
        Target = target;
    }

    public override bool CanSendTo(GameRoom game, UserInfo user)
        => Target is null || Target == user.Id;

    private static readonly System.Globalization.NumberFormatInfo format =
        System.Globalization.CultureInfo.InvariantCulture.NumberFormat;

    public override void WriteContent(Utf8JsonWriter writer, GameRoom game, UserInfo user)
    {
        writer.WriteString("id", Id.ToString(format));
    }
}
