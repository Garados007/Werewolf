using System.Text.Json;
using Werewolf.User;

namespace Werewolf.Theme.Events;

public class AddVoting : GameEvent
{
    public Voting Voting { get; }

    /// <summary>Only this user gets the voting; <c>null</c> for everyone who can see it.</summary>
    public UserId? Target { get; }

    public AddVoting(Voting voting, UserId? target = null)
    {
        Voting = voting;
        Target = target;
    }

    public override bool CanSendTo(GameRoom game, UserInfo user)
    {
        return (Target is null || Target == user.Id)
            && Voting.CanViewVoting(game, user, game.TryGetRole(user.Id), Voting);
    }

    public override void WriteContent(Utf8JsonWriter writer, GameRoom game, UserInfo user)
    {
        writer.WritePropertyName("voting");
        Voting.WriteToJson(writer, game, user);
    }
}
