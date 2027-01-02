using System.Text.Json;
using Werewolf.Theme.Labels;
using Werewolf.User;

namespace Werewolf.Theme;

/// <summary>Which players may vote at all; the logic's <c>can_vote</c> then filters them.</summary>
public enum VoterScope
{
    /// <summary>Only enabled players (the default).</summary>
    Enabled,
    /// <summary>Only disabled players.</summary>
    Disabled,
    /// <summary>Enabled and disabled players.</summary>
    All,
}

public abstract class Voting : ILabelHost<IVotingLabel>
{
    private static ulong nextId;
    public ulong Id { get; }

    public Voting(GameRoom game)
    {
        Id = unchecked(nextId++);
    }

    public LabelCollection<IVotingLabel> Labels { get; } = new();

    public abstract string LanguageId { get; }

    public bool Started { get; set; }

    private int finished;
    public bool Finished => finished > 0;

    public DateTime? Timeout { get; private set; }

    public abstract IEnumerable<(int id, VoteOption option)> Options { get; }

    public abstract bool CanView(GameRoom game, Character viewer);

    /// <summary>Which players may vote at all (<c>voters</c> in the logic).</summary>
    public virtual VoterScope Voters => VoterScope.Enabled;

    /// <summary>
    /// Whether <paramref name="voter"/> belongs to the players who may vote at all
    /// (<see cref="Voters"/>), before <c>can_vote</c>.
    /// </summary>
    public bool InVoterScope(Character voter) => Voters switch
    {
        VoterScope.Disabled => !voter.Enabled,
        VoterScope.All => true,
        _ => voter.Enabled,
    };

    public bool CanVote(GameRoom game, Character voter)
        => InVoterScope(voter) && CanVoteBase(game, voter);

    /// <summary>
    /// The weight of the vote of <paramref name="voter"/> (<c>func weight</c> in the logic, default
    /// 1). It is computed whenever the votes are counted or sent, so a change counts at once. It
    /// runs logic code where the votes are counted or sent, also on the thread of a connection,
    /// so it must only read the game. A vote with the weight 0 is still cast: it counts for
    /// finishing the voting, not for the result.
    /// </summary>
    protected virtual long Weight(GameRoom game, Character voter) => 1;

    /// <summary>
    /// The weight of the vote of a user, at least 0 (0 = the vote doesn't count). A user without
    /// a character (they left the game) keeps the weight 1.
    /// </summary>
    public long WeightOf(GameRoom game, UserId voter)
        => game.TryGetRole(voter) is Character character ? Math.Max(0, Weight(game, character)) : 1;

    /// <summary>The sum of the weights of the votes for an option.</summary>
    public long WeightOf(GameRoom game, VoteOption option)
        => option.Users.Sum(x => WeightOf(game, x));

    protected abstract bool CanVoteBase(GameRoom game, Character voter);

    protected virtual int GetMissingVotes(GameRoom game)
    {
        return game.Users
            .Where(x => x.Value.Character is not null && CanVote(game, x.Value.Character))
            .Where(x => !Options.Any(y => y.option.Users.Contains(x.Key)))
            .Count();
    }

    public bool SetTimeout(GameRoom game, bool force)
    {
        var count = GetMissingVotes(game);

        if (count <= 0)
        {
            FinishVoting(game);
            return true;
        }

        if (!game.BackgroundTimers)
            return false;

        var timeout = DateTime.UtcNow + TimeSpan.FromSeconds(45 * count);
        if (!force && Timeout != null && timeout - Timeout.Value < TimeSpan.FromSeconds(5))
            return false;

        Timeout = timeout;
        var gameStep = game.ExecutionRound;

        game.SendEvent(new Events.SetVotingTimeout(this));

        _ = Task.Run(async () =>
        {
            await Task.Delay(timeout - DateTime.UtcNow);
            if (game.ExecutionRound == gameStep && Timeout.Value == timeout)
            {
                // Timeout exceeded, can now skip
                FinishVoting(game);
            }
        });
        return true;
    }

    public void Abort()
    {
        if (Interlocked.Exchange(ref finished, 1) > 0)
            return;
        Timeout = new DateTime();
    }

    public void FinishVoting(GameRoom game)
    {
        if (Interlocked.Exchange(ref finished, 1) > 0)
            return;
        var votes = GetResults(game).ToList();
        if (votes.Count == 1)
        {
            Execute(game, votes[0]);
        }
        else
        {
            Execute(game, votes.Count == 0 ? Options.Select(x => x.id) : votes);
        }
        _ = game.Votings.Remove(this);
        game.SendEvent(new Events.RemoveVoting(Id));
        AfterFinishExecute(game);
        game.Continue();
    }

    protected virtual void AfterFinishExecute(GameRoom game)
    {

    }

    public IEnumerable<Character> GetVoter(GameRoom game)
    {
        return game.AllCharacters.Where(x => CanVote(game, x));
    }

    /// <summary>The options with the highest sum of weights; none if no vote counts.</summary>
    private List<int> GetResults(GameRoom game)
    {
        var weights = Options.Select(x => (x.id, weight: WeightOf(game, x.option))).ToList();
        if (weights.Count == 0)
            return [];
        var max = weights.Max(x => x.weight);
        return max == 0
            ? []
            : [.. weights.Where(x => x.weight == max).Select(x => x.id)];
    }

    protected abstract void Execute(GameRoom game, int id);

    protected abstract void Execute(GameRoom game, IEnumerable<int> ids);

    public virtual string? Vote(GameRoom game, UserId voter, int id)
    {
        if (Options.Any(x => x.option.Users.Contains(voter)))
            return "already voted";

        var option = Options
            .Where(x => x.id == id)
            .Select(x => x.option)
            .FirstOrDefault();

        if (option == null)
            return "option not found";

        string? error;
        if ((error = Vote(game, voter, option)) != null)
            return error;

        game.SendEvent(new Events.SetVotingVote(this, id, voter));

        CheckVotingFinished(game);

        return null;
    }

    protected virtual string? Vote(GameRoom game, UserId voter, VoteOption option)
    {
        option.Users.Add(voter);
        return null;
    }

    public virtual void CheckVotingFinished(GameRoom game)
    {
        if (game.UseVotingTimeouts)
            _ = SetTimeout(game, true);

        if (game.AutoFinishVotings && GetMissingVotes(game) == 0)
            FinishVoting(game);
    }

    public static bool CanViewVoting(GameRoom game, UserInfo user, Character? ownRole, Voting voting)
    {
        return (game.Leader == user.Id && !game.LeaderIsPlayer) ||
            (ownRole != null && voting.CanView(game, ownRole));
    }

    /// <summary>
    /// Writes <c>weights</c>: voter → weight, for the votes whose weight isn't 1; nothing if all
    /// weigh 1.
    /// </summary>
    public void WriteWeights(Utf8JsonWriter writer, GameRoom game, IEnumerable<UserId> voters)
    {
        var started = false;
        foreach (var voter in voters)
        {
            var weight = WeightOf(game, voter);
            if (weight == 1)
                continue;
            if (!started)
            {
                writer.WriteStartObject("weights");
                started = true;
            }
            writer.WriteNumber(voter, weight);
        }
        if (started)
            writer.WriteEndObject();
    }

    private static readonly System.Globalization.NumberFormatInfo format =
        System.Globalization.CultureInfo.InvariantCulture.NumberFormat;

    public void WriteToJson(Utf8JsonWriter writer, GameRoom game, UserInfo user)
    {
        var ownRole = game.TryGetRole(user.Id);
        writer.WriteStartObject(); // {}
        writer.WriteString("id", Id.ToString(format));
        writer.WriteString("lang-id", LanguageId);
        writer.WriteBoolean("started", Started);
        writer.WriteBoolean("can-vote", ownRole != null && CanVote(game, ownRole));
        writer.WriteNumber("max-voter", GetVoter(game).Count());
        if (Timeout != null)
            writer.WriteString("timeout", Timeout.Value);
        else writer.WriteNull("timeout");
        writer.WriteStartObject("options"); // optionsDict
        foreach (var (id, option) in Options)
        {
            writer.WriteStartObject(id.ToString(format)); // id
            writer.WriteString("lang-id", option.LangId);
            writer.WriteStartObject("vars");
            foreach (var (key, value) in option.Vars)
                writer.WriteString(key, value);
            writer.WriteEndObject();
            writer.WriteStartArray("user");
            foreach (var vuser in option.Users)
                writer.WriteStringValue(vuser);
            writer.WriteEndArray();
            WriteWeights(writer, game, option.Users);
            writer.WriteEndObject(); // id
        }
        writer.WriteEndObject(); // optionsDict
        writer.WriteEndObject(); // {}
    }
}
