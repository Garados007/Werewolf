using Werewolf.User;
using System.Text.Json;

namespace Werewolf.Theme.Events;

/// <summary>
/// What a user sees of a player: the role, the state and the labels. The role is read when the
/// event is written; a player who has no role any more by then is sent without
/// role and labels, and a user who left has no id.
/// </summary>
public class OnRoleInfoChanged(Player player, uint? executionRound = null, UserId? target = null) : GameEvent
{
    public Player Player { get; } = player;

    public uint? ExecutionRound { get; } = executionRound;

    public UserId? Target { get; } = target;


    public override bool CanSendTo(GameRoom game, UserInfo user)
        => Target is null || Target == user.Id;

    public override void WriteContent(Utf8JsonWriter writer, GameRoom game, UserInfo user)
    {
        var id = game.TryGetId(Player);
        writer.WriteString("id", id);
        if (id is not UserId userId || !Player.HasCharacter)
        {
            writer.WriteBoolean("enabled", false);
            writer.WriteStartArray("tags");
            writer.WriteEndArray();
            writer.WriteNull("role");
            return;
        }
        var role = Player.Character;
        var ownRole = game.TryGetRole(user.Id);
        var seenRole = Character.GetSeenRole(game, ExecutionRound, user, userId, role);
        writer.WriteBoolean("enabled", role.Enabled);
        writer.WriteStartArray("tags");
        foreach (var tag in Character.GetSeenTags(game, user, ownRole, role))
            writer.WriteStringValue(tag);
        writer.WriteEndArray();
        writer.WriteString("role", seenRole is null ? null : game.Theme?.GetCharacterName(seenRole));
    }
}
