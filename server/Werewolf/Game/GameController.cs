using System.Collections.Concurrent;
using System.Security.Cryptography;
using Werewolf.Theme;
using Werewolf.User;

namespace Werewolf.Game;

public class GameController : IDisposable
{
    private struct GameRoomEntry(GameRoom room)
    {
        public GameRoom Room { get; } = room;

        public Pronto.ProntoJoinToken? JoinToken { get; set; } = null;
    }

    public static GameController Current { get; }
        = new GameController();

    public static UserFactory? UserFactory { get; set; }

    public static Pronto.Pronto? Pronto { get; set; }

    private readonly TokenCodec tokens;

    public HashSet<Type> GameModes { get; } = [];

    public Type? DefaultGameMode { get; }

    private const string SigningKeyDirectory = "keys";
    private const string SigningKeyPath = "keys/game-controller.xml";

    /// <summary>
    /// Loads the private RSA key that signs the join and guest tokens. If no key exists, a new
    /// one is generated and stored. The key is never shipped with the repository, so every
    /// server instance has its own key. On Unix the key directory and file are only accessible
    /// by the owner.
    /// </summary>
    private static RSA LoadOrCreateSigningKey()
    {
        var rsa = RSA.Create();
        if (File.Exists(SigningKeyPath))
        {
            rsa.FromXmlString(File.ReadAllText(SigningKeyPath));
            Serilog.Log.Information("Game Controller: Signing key loaded from {path}", Path.GetFullPath(SigningKeyPath));
            return rsa;
        }

        if (OperatingSystem.IsWindows())
        {
            _ = Directory.CreateDirectory(SigningKeyDirectory);
        }
        else
        {
            _ = Directory.CreateDirectory(SigningKeyDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var writer = new StreamWriter(SigningKeyPath, options))
            writer.Write(rsa.ToXmlString(true));

        Serilog.Log.Information("Game Controller: New signing key generated at {path}", Path.GetFullPath(SigningKeyPath));
        return rsa;
    }

    private GameController()
    {
        tokens = new TokenCodec(LoadOrCreateSigningKey());
        // collect game modes
        var baseType = typeof(GameMode);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Serilog.Log.Debug("Game Controller: Search in assembly {name}", assembly.FullName);
            foreach (var type in assembly.GetTypes())
                if (!type.IsAbstract && type.IsAssignableTo(baseType))
                {
                    _ = GameModes.Add(type);
                    Serilog.Log.Information("Game Controller: Add game mode {mode}", type.FullName);
                }
        }
        var scores = new List<(string part, int score)>
        {
            ("werewolf", 1),
            ("base", 2),
            ("basic", 2),
            ("default", 3),
        };
        DefaultGameMode = GameModes
            .Select(x => (x, scores
                .Where(y => x.FullName?.Contains(y.part, StringComparison.OrdinalIgnoreCase) ?? false)
                .Sum(y => y.score))
            )
            .OrderByDescending(x => x.Item2)
            .Select(x => x.x)
            .FirstOrDefault(defaultValue: null);
        Serilog.Log.Information("Game Controller: Default game mode is {mode}", DefaultGameMode?.FullName);
    }

    private readonly ConcurrentDictionary<int, GameRoomEntry> rooms
        = new ConcurrentDictionary<int, GameRoomEntry>();

    private readonly HashSet<GameWebSocketConnection> wsConnections
        = new HashSet<GameWebSocketConnection>();
    private readonly ReaderWriterLockSlim lockWsConnections
        = new ReaderWriterLockSlim();

    public Pronto.ProntoJoinToken? GetJoinToken(int groupId)
    {
        var token = rooms.TryGetValue(groupId, out GameRoomEntry room) ?
            room.JoinToken : null;
        if (token is not null && token.Invalid)
            return null;
        return token;
    }

    public async Task<Pronto.ProntoJoinToken?> GetJoinTokenAsync(int groupId)
    {
        if (!rooms.TryGetValue(groupId, out GameRoomEntry room))
            return null;
        if (room.JoinToken is not null && !room.JoinToken.Invalid)
            return room.JoinToken;
        if (Pronto is null)
            return null;
        room.JoinToken = await Pronto.CreateToken("werewolf", GetLobbyToken(room.Room)).CAF();
        return room.JoinToken;
    }

    public void UpdatePronto(Pronto.ProntoServer server, Pronto.ProntoGame game)
    {
        game.Rooms = rooms.Count;
        game.Clients = wsConnections.Count;
        server.Full =
            (server.MaxClients is not null && game.Clients >= server.MaxClients.Value) ||
            (game.MaxRooms is not null && game.Rooms >= game.MaxRooms.Value);
    }

    public int CreateGame(UserInfo leader)
    {
        if (UserFactory == null)
            throw new InvalidOperationException("user factory is not set");
        var r = new Random();
        int id;
        while (rooms.ContainsKey(id = r.Next())) ;
#if ROOM_ID_1
        // this is a magic value that results in a "Test_" url
        id = unchecked((int)0xfb_2d_eb_4d);
#endif
        var room = new GameRoom(id, leader)
        {
            LeaderIsPlayer = true,
            DeadCanSeeAllRoles = true,
            AutostartVotings = true,
            UseVotingTimeouts = true,
            AutoFinishRounds = true,
        };
        if (DefaultGameMode is not null)
            room.Theme = Activator.CreateInstance(DefaultGameMode, room, UserFactory) as GameMode;
        rooms.TryAdd(id, new GameRoomEntry(room));
        room.OnEvent += OnGameEvent;
        return id;
    }

    public bool RemoveGame(int id)
    {
        return rooms.Remove(id, out _);
    }

    /// <summary>
    /// A snapshot of all lobbies.
    /// </summary>
    public IEnumerable<GameRoom> Rooms => rooms.Values.Select(x => x.Room);

    /// <summary>
    /// Number of lobbies the user is a member of.
    /// </summary>
    public int CountGamesOfUser(UserId user)
    {
        return rooms.Values.Count(x => x.Room.Users.ContainsKey(user));
    }

    public GameRoom? GetGame(int id)
    {
        return rooms.TryGetValue(id, out GameRoomEntry room)
            ? room.Room
            : null;
    }

    public string GetGuestIdToken(UserId id)
        => tokens.EncodeGuestId(id);

    public UserId? GetGuestIdFromToken(string token)
        => tokens.DecodeGuestId(token);

    public string GetUserToken(GameRoom game, GameUserEntry entry)
        => GetUserToken(game, entry.User);

    public string GetUserToken(GameRoom game, UserInfo user)
        => tokens.EncodeUserToken(game.Id, user.Id);

    public (GameRoom game, GameUserEntry entry)? GetFromToken(string token)
    {
        if (tokens.DecodeUserToken(token) is not var (gameId, userId))
            return null;
        var game = GetGame(gameId);
        return game == null || !game.Users.TryGetValue(userId, out GameUserEntry? entry)
            ? null
            : ((GameRoom game, GameUserEntry entry)?)(game, entry);
    }

    public string GetLobbyToken(GameRoom game)
        => tokens.EncodeLobbyToken(game.Id);

    /// <summary>
    /// The game id of a lobby token, or null if the token is malformed or not signed by this
    /// server. The game itself may be gone already (<see cref="GetGame" />).
    /// </summary>
    public int? GetLobbyIdFromToken(string token)
        => tokens.DecodeLobbyToken(token);

    private void OnGameEvent(object? sender, GameEvent @event)
    {
        lockWsConnections.EnterReadLock();
        foreach (var connection in wsConnections)
            if (connection.Game == sender && @event.CanSendTo(
                connection.Game,
                connection.UserEntry.User
            ))
            {
                _ = Task.Run(async () =>
                {
                    try { await connection.SendEvent(@event); }
                    catch (Exception e)
                    {
                        Serilog.Log.Error(e, "Cannot send message {message} ({type}) to {user}",
                            @event.GameEventType,
                            @event.GetType().FullName,
                            connection.UserEntry.User.Id
                        );
                    }
                });
            }
        lockWsConnections.ExitReadLock();
    }

    public void AddWsConnection(GameWebSocketConnection connection)
    {
        lockWsConnections.EnterWriteLock();
        _ = wsConnections.Add(connection);
        lockWsConnections.ExitWriteLock();
    }

    public bool RemoveWsConnection(GameWebSocketConnection connection)
    {
        lockWsConnections.EnterWriteLock();
        var removed = wsConnections.Remove(connection);
        var empty = wsConnections.Count == 0;
        lockWsConnections.ExitWriteLock();
        if (removed)
        {
            _ = Task.Run(async () =>
            {
                // time for reconnect
                await Task.Delay(TimeSpan.FromSeconds(30));
                // check if user was reconnected
                if (connection.UserEntry.IsOnline ||
                    DateTime.Now - connection.UserEntry.LastConnectionUpdate < TimeSpan.FromSeconds(20))
                    return;
                // submit leave message
                connection.Game.SendEvent(new Theme.Events.PlayerNotification(
                    "offline-player-left",
                    new[] { connection.UserEntry.User.Id }
                ));
                // check for new leader, old leader is removed
                if (connection.Game.Leader == connection.UserEntry.User.Id &&
                    connection.Game.Users.Count > 1)
                {
                    UserId? user = connection.Game.Users
                        .Where(x => x.Key != connection.UserEntry.User.Id)
                        .Select(x => x.Key)
                        .FirstOrDefault();
                    if (user is not null)
                        connection.Game.Leader = user.Value;
                }
                // remove user
                connection.Game.RemoveParticipant(connection.UserEntry.User);
                connection.UserFactory.RemoveCachedGuest(connection.UserEntry.User.Id);
                // remove game if empty
                if (connection.Game.Users.IsEmpty)
                {
                    RemoveGame(connection.Game.Id);
                }
            });
        }
        if (empty && Program.MaintenanceMode)
            Program.CloseServer();
        return removed;
    }

    public async Task CloseAllWsConnectionsBecauseOfRestart()
    {
        lockWsConnections.EnterReadLock();
        var tasks = Task.WhenAll(
            wsConnections
                .Select(x => x.Close((MaxLib.WebServer.WebSocket.CloseReason)1012))
        );
        lockWsConnections.ExitReadLock();
        await tasks.CAF();
    }

    public void BroadcastEvent(MaxLib.WebServer.WebSocket.EventBase @event)
    {
        lockWsConnections.EnterReadLock();
        foreach (var connection in wsConnections)
            _ = connection.SendEvent(@event);
        if (@event is Events.EnterMaintenance && wsConnections.Count == 0 && Program.MaintenanceMode)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(500).CAF(); // give the server some time to send response
                Program.CloseServer();
            });
        }
        lockWsConnections.ExitReadLock();
    }

    public void Dispose()
    {
        lockWsConnections.Dispose();
        GC.SuppressFinalize(this);
    }
}
