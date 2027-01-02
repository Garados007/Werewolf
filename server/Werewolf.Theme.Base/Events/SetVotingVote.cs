using Werewolf.User;
using System.Text.Json;
using Werewolf.Theme.Chats;

namespace Werewolf.Theme.Events;

public class SetVotingVote : GameEvent
{
    public SetVotingVote(Voting voting, int option, UserId voter)
    {
        Voting = voting;
        Option = option;
        Voter = voter;
    }

    public Voting Voting { get; }

    public int Option { get; }

    public UserId Voter { get; }

    public override ChatServiceMessage? GetLogMessage()
        => new SetVotingVoteLog(this);

    public override bool CanSendTo(GameRoom game, UserInfo user)
    {
        return Voting.CanViewVoting(game, user, game.TryGetRole(user.Id), Voting);
    }

    private static readonly System.Globalization.NumberFormatInfo format =
        System.Globalization.CultureInfo.InvariantCulture.NumberFormat;

    public override void WriteContent(Utf8JsonWriter writer, GameRoom game, UserInfo user)
    {
        writer.WriteString("voting", Voting.Id.ToString(format));
        writer.WriteString("option", Option.ToString(format));
        writer.WriteString("voter", Voter);
        // the weights of everyone who voted for this option: the client replaces its list with it,
        // so a weight that changed since their vote is updated too
        var voters = Voting.Options
            .Where(x => x.id == Option)
            .SelectMany(x => x.option.Users)
            .Append(Voter)
            .Distinct();
        Voting.WriteWeights(writer, game, voters);
    }
}
