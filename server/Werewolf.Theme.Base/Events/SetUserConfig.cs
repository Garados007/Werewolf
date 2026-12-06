using System.Text.Json;
using Werewolf.User;

namespace Werewolf.Theme.Events;

public class SetUserConfig : GameEvent
{
    public UserInfo User { get; }

    public SetUserConfig(UserInfo user)
        => User = user;

    public override bool CanSendTo(GameRoom game, UserInfo user)
    {
        return user.Id == User.Id;
    }

    public override void WriteContent(Utf8JsonWriter writer, GameRoom game, UserInfo user)
    {
        // The event is only sent to User (CanSendTo), so its own config is the one to send. A
        // cache lookup could miss (no theme selected, user not cached) and wrote
        // "user-config": null before, which the UI rejects.
        var config = User.Config;
        writer.WriteStartObject("user-config");
        writer.WriteString("theme", string.IsNullOrEmpty(config.ThemeColor) ? "#333333" : config.ThemeColor);
        writer.WriteString("background", config.BackgroundImage ?? "");
        writer.WriteString("language", string.IsNullOrEmpty(config.Language) ? "de" : config.Language);
        writer.WriteEndObject();
    }
}
