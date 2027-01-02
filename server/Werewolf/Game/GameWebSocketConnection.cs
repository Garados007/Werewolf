using System.Text.Json;
using MaxLib.WebServer.WebSocket;
using Werewolf.Theme;
using Werewolf.User;

namespace Werewolf.Game;

public class GameWebSocketConnection : EventConnection
{
    public GameRoom Game { get; }

    public GameUserEntry UserEntry { get; }

    public UserFactory UserFactory { get; }

    private readonly TokenBucket messageRate = new(Program.Limits.WebSocketMessageRate);

    private readonly TokenBucket chatRate = new(Program.Limits.ChatRate);

    /// <summary>
    /// Set while messages are dropped because of the rate limit, so the client gets only one
    /// error message per burst and not one per dropped message.
    /// </summary>
    private int rateLimited;

    /// <summary>
    /// Everything this connection sends goes through this queue, so the client gets the events
    /// in the order the server produced them.
    /// </summary>
    private readonly SendQueue sendQueue;

    /// <summary>
    /// Set once the send queue overflowed and the connection is being closed.
    /// </summary>
    private int overflowed;

    public GameWebSocketConnection(Stream networkStream, EventFactory factory,
        UserFactory userFactory, GameRoom game, GameUserEntry entry)
        : base(networkStream, factory)
    {
        MaxMessageSize = Program.Limits.WebSocketMaxMessageSize;
        MaxMessageFragments = Program.Limits.WebSocketMaxMessageFragments;
        Game = game;
        UserEntry = entry;
        UserFactory = userFactory;
        sendQueue = new SendQueue(Program.Limits.WebSocketSendQueue, SendFrame);
        // the full game state is the first frame; it is written when it is sent, and the game
        // events that follow are queued after it
        Enqueue(new Events.SendGameData(
            game,
            entry.User,
            userFactory
        ));
        GameController.Current.AddWsConnection(this);
        entry.AddConnection();
        Closed += (_, __) =>
        {
            sendQueue.Abort();
            if (GameController.Current.RemoveWsConnection(this))
                entry.RemoveConnection();
            game.SendEvent(new Theme.Events.OnlineNotification(entry));
        };
        game.SendEvent(new Theme.Events.OnlineNotification(entry));
    }

    protected override Task ReceiveClose(CloseReason? reason, string? info)
    {
        sendQueue.Abort();
        if (GameController.Current.RemoveWsConnection(this))
            UserEntry.RemoveConnection();
        Game.SendEvent(new Theme.Events.OnlineNotification(UserEntry));
        return Task.CompletedTask;
    }

    /// <summary>
    /// Queue a game event for this client. It is written for this user when it is sent.
    /// </summary>
    public void Enqueue(GameEvent @event)
        => Enqueue(new Events.SubmitGameEvents(@event, Game, UserEntry.User));

    /// <summary>
    /// Queue an event for this client. Never blocks. If the client can't keep up and the queue
    /// is full, the connection is closed with 1013 (try again later); the client reconnects
    /// and gets the full game state again.
    /// </summary>
    public void Enqueue(EventBase @event)
    {
        if (sendQueue.TryEnqueue(@event) || !sendQueue.IsOpen)
            return;
        if (Interlocked.Exchange(ref overflowed, 1) != 0)
            return;
        Serilog.Log.Warning("Send queue of user {user} is full ({limit} events), closing the connection",
            UserEntry.User.Id, Program.Limits.WebSocketSendQueue);
        sendQueue.Abort();
        _ = Task.Run(async () =>
        {
            try { await Close((CloseReason)1013).CAF(); }
            catch (Exception e) { Serilog.Log.Debug(e, "Cannot close the connection"); }
        });
    }

    /// <summary>
    /// Events with a hand-written JSON body (<see cref="Events.IRawJsonEvent" />) are sent as
    /// raw text frames, so their wire format doesn't depend on the System.Text.Json serializer
    /// of the <see cref="EventFactory" />. Everything else uses the factory.
    /// </summary>
    protected override async Task SendFrame(EventBase @event)
    {
        if (@event is not Events.IRawJsonEvent raw)
        {
            await base.SendFrame(@event).CAF();
            return;
        }
        using var m = new MemoryStream();
        try
        {
            using var writer = new Utf8JsonWriter(m);
            raw.WriteJson(writer);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            Serilog.Log.Error(e, "Cannot write event {type}", @event.GetType().Name);
            return;
        }
        await SendFrame(new Frame
        {
            OpCode = OpCode.Text,
            Payload = m.ToArray(),
            FinalFrame = true,
        }).CAF();
    }

    protected override Task ReceivedFrame(EventBase @event)
    {
        if (!messageRate.TryTake())
        {
            if (Interlocked.Exchange(ref rateLimited, 1) == 0)
            {
                Serilog.Log.Warning("Websocket rate limit {rate} exceeded by user {user}",
                    Program.Limits.WebSocketMessageRate, UserEntry.User.Id);
                SendResult(@event as Events.TaggedEvent,
                    "too many messages, some were ignored. Slow down!", false);
            }
            return Task.CompletedTask;
        }
        _ = Interlocked.Exchange(ref rateLimited, 0);
        _ = Task.Run(async () =>
        {
            try
            {
                switch (@event)
                {
                    case Events.FetchRoles fetchRoles:
                        Handle(fetchRoles);
                        break;
                    case Events.SetGameConfig setGameConfig:
                        SendResult(
                            setGameConfig,
                            Handle(setGameConfig),
                            false
                        );
                        break;
                    case Events.SetUserConfig setUserConfig:
                        SendResult(
                            setUserConfig,
                            await Handle(setUserConfig).CAF(),
                            false
                        );
                        break;
                    case Events.GameStart gameStart:
                        SendResult(
                            gameStart,
                            await Handle(gameStart).CAF(),
                            false
                        );
                        break;
                    case Events.GameNext gameNext:
                        SendResult(
                            gameNext,
                            Handle(gameNext),
                            false
                        );
                        break;
                    case Events.GameStop gameStop:
                        SendResult(
                            gameStop,
                            await Handle(gameStop).CAF(),
                            false
                        );
                        break;
                    case Events.VotingStart votingStart:
                        SendResult(
                            votingStart,
                            Handle(votingStart),
                            false
                        );
                        break;
                    case Events.Vote vote:
                        SendResult(
                            vote,
                            Handle(vote),
                            false
                        );
                        break;
                    case Events.VotingWait votingWait:
                        SendResult(
                            votingWait,
                            Handle(votingWait),
                            false
                        );
                        break;
                    case Events.VotingFinish votingFinish:
                        SendResult(
                            votingFinish,
                            Handle(votingFinish),
                            false
                        );
                        break;
                    case Events.KickUser kickUser:
                        SendResult(
                            kickUser,
                            Handle(kickUser),
                            false
                        );
                        break;
                    case Events.MoveSeat moveSeat:
                        SendResult(
                            moveSeat,
                            MoveSeatError(Game.MoveSeat(UserEntry.User.Id, moveSeat.User, moveSeat.Before)),
                            false
                        );
                        break;
                    case Events.Message message:
                        SendResult(
                            message,
                            Handle(message),
                            false
                        );
                        break;
                    case Events.RefetchJoinToken refetchJoinToken:
                        SendResult(
                            refetchJoinToken,
                            await Handle(refetchJoinToken).CAF(),
                            false
                        );
                        break;
                }
            }
            catch (Exception e)
            {
                Serilog.Log.Error(e, "Request {type} failed", @event.GetType().Name);
                SendResult(@event as Events.TaggedEvent, "internal error", false);
            }
        });
        return Task.CompletedTask;
    }

    private static string? MoveSeatError(MoveSeatResult result) => result switch
    {
        MoveSeatResult.Moved => null,
        MoveSeatResult.NotYourSeat => "you can only move your own seat",
        MoveSeatResult.NotInLobby => "seats can only be changed in the lobby",
        MoveSeatResult.NoSeat => "user has no seat",
        MoveSeatResult.TargetHasNoSeat => "the target user has no seat",
        _ => "unknown seat error",
    };

    private void SendResult(Events.TaggedEvent? @event, string? error,
        bool sendSuccess = true
    )
    {
        if (error is not null)
            Enqueue(new Theme.Events.ErrorMessage(error)
            {
                Tag = @event?.Tag,
            });
        else if (sendSuccess)
            Enqueue(new Events.Success
            {
                Tag = @event?.Tag,
            });
    }

    private void Handle(Events.FetchRoles fetchRoles)
    {
        var send = new Events.SubmitRoles();
        foreach (var mode in GameController.Current.GameModes)
        {
            if (Activator.CreateInstance(mode, null, UserFactory) is not GameMode theme)
                continue;
            var list = new List<string>(theme.GetCharacterNames());
            send.Roles.Add(theme.GetType().FullName ?? "", list);
        }
        Enqueue(send);
    }

    private string? Handle(Events.SetGameConfig gameConfig)
    {
        if (UserEntry.User.Id != Game.Leader)
            return "you are not the leader";
        if (Game.Phase is not null)
            return "cannot change settings of running game";

        if (gameConfig.Leader is not null && !Game.Users.ContainsKey(gameConfig.Leader.Value))
            return "new leader is not a member of the group";

        var known = Game.Theme?.GetCharacterNames().ToList() ?? [];
        Dictionary<string, int>? roleConfig = null;
        if (gameConfig.RoleConfig is not null)
        {
            roleConfig = [];
            foreach (var (name, count) in gameConfig.RoleConfig)
            {
                if (!known.Contains(name))
                    return $"unknown character '{name}'";
                if (count < 0)
                    return $"invalid number for character '{name}'";
                var newCount = count;

                if (!Game.Theme!.CheckRoleUsage(
                    character: name,
                    count: ref newCount,
                    oldCount: Game.RoleConfiguration.TryGetValue(name, out int oldValue)
                        ? oldValue : 0,
                    error: out string? error))
                {
                    if (newCount != count)
                    {
                        Game.RoleConfiguration[name] = newCount;
                        Game.SendEvent(new Theme.Events.SetGameConfig(GameController.Current.DefaultGameMode));
                    }
                    return error;
                }

                roleConfig.Add(name, newCount);
            }
        }

        Theme.GameMode? mode = null;
        if (gameConfig.Theme is not null)
        {
            static Type? LoadType(string name)
            {
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var type = assembly.GetType(name, false, true);
                    if (type != null)
                        return type;
                }
                return null;
            }
            if (gameConfig.Theme.Length > InputValidation.MaxIdLength)
                return "invalid theme implementation";
            var type = LoadType(gameConfig.Theme);
            if (type is null)
                return $"theme implementation {gameConfig.Theme} not found";
            if (!type.IsSubclassOf(typeof(Theme.GameMode)))
                return $"theme implementation {gameConfig.Theme} is not a valid theme";
            if (type.FullName != Game.Theme?.GetType().FullName)
            {
                try
                {
                    mode = (Theme.GameMode)Activator.CreateInstance(type, Game, GameController.UserFactory)!;
                }
                catch (Exception e)
                {
                    return $"cannot instantiate theme implementation: {e}";
                }
            }
        }

        // the settings of the new mode, if the message changes the mode too
        List<KeyValuePair<string, object?>>? settings = null;
        if (gameConfig.Settings is not null)
        {
            if ((mode ?? Game.Theme) is not { } target)
                return "there is no game mode to change settings of";
            if (target.ReadSettings(gameConfig.Settings, Game, out settings) is { } error)
            {
                // the client shows the value it sent: send the current ones back
                Game.SendEvent(new Theme.Events.SetGameConfig(GameController.Current.DefaultGameMode));
                return error;
            }
        }

        if (gameConfig.ThemeLang is not null && string.IsNullOrWhiteSpace(gameConfig.ThemeLang))
            gameConfig.ThemeLang = "default";
        if (gameConfig.ThemeLang is not null
            && InputValidation.ValidateThemeLang(gameConfig.ThemeLang) is string themeLangError)
            return themeLangError;

        if (gameConfig.AutoFinishVotings == true && gameConfig.UseVotingTimeouts == true)
            return "you cannot have 'auto finish votings' and 'voting timeout' activated at " +
                "the same time.";
        if (gameConfig.LeaderIsPlayer ?? Game.LeaderIsPlayer)
        {
            if (gameConfig.AutostartVotings == false)
                return "you cannot change autostart votings if the leader is a player";
            if (gameConfig.UseVotingTimeouts == false)
                return "you cannot change the voting timeouts if the leader is a player";
            if (gameConfig.AutoFinishVotings == true)
                return "you cannot change autofinish votings if the leader is a player";
            if (gameConfig.AutoFinishRounds == false)
                return "you cannot change autofinish rounds if the leader is a player";
        }

        // settings are validated. Now perform changes

        if (gameConfig.Leader is not null && Game.Leader != gameConfig.Leader)
            Game.Leader = gameConfig.Leader.Value;
        if (roleConfig != null)
        {
            Game.RoleConfiguration.Clear();
            foreach (var (k, p) in roleConfig)
                Game.RoleConfiguration.TryAdd(k, p);
        }
        if (gameConfig.LeaderIsPlayer != null &&
            (Game.LeaderIsPlayer = gameConfig.LeaderIsPlayer.Value))
        {
            Game.AutostartVotings = true;
            Game.UseVotingTimeouts = true;
            Game.AutoFinishVotings = false;
            Game.AutoFinishRounds = true;
        }
        Game.DeadCanSeeAllRoles = gameConfig.DeadCanSeeAllRoles ?? Game.DeadCanSeeAllRoles;
        Game.AllCanSeeRoleOfDead = gameConfig.AllCanSeeRoleOfDead ?? Game.AllCanSeeRoleOfDead;
        Game.AutostartVotings = gameConfig.AutostartVotings ?? Game.AutostartVotings;
        Game.AutoFinishVotings = gameConfig.AutoFinishVotings ?? Game.AutoFinishVotings;
        Game.UseVotingTimeouts = gameConfig.UseVotingTimeouts ?? Game.UseVotingTimeouts;
        Game.AutoFinishRounds = gameConfig.AutoFinishRounds ?? Game.AutoFinishRounds;
        if (mode is not null)
        {
            if (Game.Theme is not null)
                mode.LanguageTheme = Game.Theme.LanguageTheme;
            Game.Theme = mode;
            foreach (var entry in Game.Users.Values)
                entry.Character = null;
            Game.RoleConfiguration.Clear();
        }
        if (settings is not null)
        {
            Game.SetModeSettings(settings);
            // the logic of a role may check its count against a setting
            _ = Game.CorrectRoleCounts();
        }
        // the chosen player of a character setting may have stopped playing (leader-is-player)
        _ = Game.ClearInvalidCharacterSettings();
        if (Game.Theme is not null)
            Game.Theme.LanguageTheme = gameConfig.ThemeLang ?? Game.Theme.LanguageTheme;
        Game.SendEvent(new Theme.Events.SetGameConfig(GameController.Current.DefaultGameMode));

        return null;
    }

    private async Task<string?> Handle(Events.SetUserConfig userConfig)
    {
        var error = (userConfig.Theme is null ? null : InputValidation.ValidateThemeColor(userConfig.Theme))
            ?? (userConfig.BackgroundImage is null ? null
                : InputValidation.ValidateBackgroundUrl(userConfig.BackgroundImage, Program.Limits))
            ?? (userConfig.Language is null ? null : InputValidation.ValidateLanguage(userConfig.Language));
        if (error is not null)
            return error;

        // validation finished
        var config = UserEntry.User.Config;
        await Task.WhenAll(new[]
        {
            config.SetThemeColorAsync(userConfig.Theme ?? config.ThemeColor),
            config.SetBackgroundImageAsync(userConfig.BackgroundImage ?? config.BackgroundImage),
            config.SetLanguageAsync(userConfig.Language ?? config.Language),
        }.Select(x => x.AsTask())).CAF();

        // The setters above update the user object of this connection. For non-guests they also
        // write to MongoDB; reload the user so the cache (used by SendGameData) gets the new
        // config too. Guests aren't in the database: the reload found nothing for them, and
        // without a reachable MongoDB it blocked until the driver's timeout and threw.
        if (!UserEntry.User.IsGuest)
            _ = await UserFactory.GetUser(UserEntry.User.Id, false).CAF();
        Game.SendEvent(new Theme.Events.SetUserConfig(UserEntry.User));

        return null;
    }

    private async Task<string?> Handle(Events.GameStart gameStart)
    {
        if (UserEntry.User.Id != Game.Leader)
            return "you are not the leader of the group";

        if (Game.Phase != null)
            return "game is already running";

        if (!Game.FullConfiguration)
            return "some roles are missing or there are to much roles defined";

        // the settings could have changed since they were set: a chosen player left
        if (Game.Theme!.ValidateSettings(Game.ModeSettings, Game).FirstOrDefault() is { } settingError)
            return $"invalid mode settings: {settingError}";
        // the number of a role may depend on a setting changed after the roles were set
        foreach (var (role, count) in Game.RoleConfiguration.ToArray())
        {
            var checkedCount = count;
            if (!Game.Theme.CheckRoleUsage(role, ref checkedCount, 0, out var roleError))
                return $"invalid number of roles: {roleError}";
        }

        if (Program.MaintenanceMode)
            return "Server is in maintenance mode. You cannot create a new game. Try to create a new lobby.";

        var random = new Random();
        var roles = Game.RoleConfiguration
            .SelectMany(x => Enumerable.Repeat(x.Key, x.Value))
            .Select(x => Game.Theme!.CreateCharacter(x))
            .ToList();
        var players = Game.Users.Values
            .Where(x => Game.LeaderIsPlayer || x.User.Id != UserEntry.User.Id)
            .ToArray();

        foreach (var player in players)
        {
            var index = random.Next(roles.Count);
            player.Character = roles[index];
            roles.RemoveAt(index);
        }

        if (!Game.Theme!.IsEnabled())
            return "Cannot create game as some preconditions are not fullfilled";

        await Game.StartGameAsync().CAF();
        return null;
    }

    private string? Handle(Events.GameNext gameNext)
    {
        if (UserEntry.User.Id != Game.Leader)
            return "you are not the leader of the group";

        if (Game.Phase == null)
            return "there is no current phase";

        Game.Continue(force: true);

        return null;
    }

    private async Task<string?> Handle(Events.GameStop gameStop)
    {
        if (UserEntry.User.Id != Game.Leader)
            return "you are not the leader of the group";

        if (Game.Phase == null)
            return "the game is not running";

        await Game.StopGameAsync(null).CAF();

        return null;
    }

    private string? Handle(Events.VotingStart votingStart)
    {
        if (UserEntry.User.Id != Game.Leader)
            return "you are not the leader of the group";

        if (Game.LeaderIsPlayer)
            return "as a player you cannot start a voting";

        var voting = Game.Votings
            .Where(x => x.Id == votingStart.VotingId)
            .FirstOrDefault();

        if (voting == null)
            return "no voting exists";

        if (voting.Started)
            return "voting already started";

        voting.Started = true;
        if (Game.UseVotingTimeouts)
            voting.SetTimeout(Game, true);

        return null;
    }

    private string? Handle(Events.Vote vote)
    {
        var voting = Game.Votings
            .Where(x => x.Id == vote.VotingId)
            .FirstOrDefault();
        if (voting == null)
            return "no voting exists";

        if (!Game.Users.TryGetValue(UserEntry.User.Id, out GameUserEntry? entry))
            entry = null;
        var ownRole = entry?.Character;
        if (ownRole == null || !voting.CanVote(Game, ownRole))
            return "you are not allowed to vote";

        if (!voting.Started)
            return "voting is not started";

        return voting.Vote(Game, UserEntry.User.Id, vote.EntryId);
    }

    private string? Handle(Events.VotingWait votingWait)
    {
        var voting = Game.Votings
            .Where(x => x.Id == votingWait.VotingId)
            .FirstOrDefault();
        if (voting == null)
            return "no voting exists";

        if (!Game.Users.TryGetValue(UserEntry.User.Id, out GameUserEntry? entry))
            entry = null;
        var ownRole = entry?.Character;
        if ((UserEntry.User.Id != Game.Leader || Game.LeaderIsPlayer)
            && (ownRole == null || !voting.CanVote(Game, ownRole)))
            return "you are not allowed to vote";

        if (!voting.Started)
            return "voting is not started";

        if (!Game.UseVotingTimeouts)
            return "there are no timeouts activated for this voting";

        if (!voting.SetTimeout(Game, false))
            return "timeout already reseted. Try later!";

        return null;
    }

    private string? Handle(Events.VotingFinish votingFinish)
    {
        if (UserEntry.User.Id != Game.Leader)
            return "you are not the leader of the group";

        if (Game.LeaderIsPlayer)
            return "as a player you cannot finish a voting";

        var voting = Game.Votings
            .Where(x => x.Id == votingFinish.VotingId)
            .FirstOrDefault();
        if (voting == null)
            return "no voting exists";

        if (!voting.Started)
            return "voting is not started";

        voting.FinishVoting(Game);

        return null;
    }

    private string? Handle(Events.KickUser kickUser)
    {
        if (UserEntry.User.Id != Game.Leader)
            return "you are not the leader of the group";

        if (!Game.Users.TryGetValue(kickUser.User, out GameUserEntry? entry)
            || entry.Character is null)
            return "player is not a participant";

        Game.RemoveParticipant(entry.User);
        Game.SendEvent(new Theme.Events.RemoveParticipant(kickUser.User));

        return null;
    }

    private string? Handle(Events.Message message)
    {
        if (string.IsNullOrWhiteSpace(message.Content))
            return null; // nothing to send
        if (InputValidation.ValidateChat(message.Phase, message.Content, Program.Limits) is string error)
            return error;
        if (!chatRate.TryTake())
            return "you are sending chat messages too fast";

        Theme.Chats.ChatId? room = message.Room is long id ? new Theme.Chats.ChatId(id) : null;
        Game.SendEvent(new Theme.Events.ChatEvent(
            UserEntry.User.Id,
            message.Phase,
            message.Content,
            Game.AcceptsChatMessage(UserEntry.User.Id, message.Phase, room),
            room
        ));

        return null;
    }

    private async Task<string?> Handle(Events.RefetchJoinToken refetchJoinToken)
    {

        if (UserEntry.User.Id != Game.Leader)
            return "you are not the leader of the group";

        if (Program.MaintenanceMode)
            return "This server is in maintenance mode. You cannot create a new join token.";

        var joinToken = await GameController.Current.GetJoinTokenAsync(Game.Id).CAF();

        if (joinToken is null)
            return "no join token available";

        Enqueue(new Events.GetJoinToken()
        {
            AliveUntil = joinToken.AliveUntil,
            Token = joinToken.Token,
        });

        return null;
    }
}
