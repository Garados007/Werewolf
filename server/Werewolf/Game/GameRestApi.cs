using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MaxLib.WebServer;
using MaxLib.WebServer.Builder;
using MaxLib.WebServer.Post;
using Werewolf.User;

namespace Werewolf.Game;

/// <summary>
/// The REST API under <c>/api</c>. Every endpoint reads its arguments from an
/// <c>application/x-www-form-urlencoded</c> POST body; <c>guest</c> is a query argument. A request
/// with a missing argument matches no endpoint and gets a 404.
/// </summary>
[Path("/api", Prefix = true)]
public class GameRestApi : Service
{
    [Path("/api/user")]
    public Task<HttpDataSource> UserEndpoint([UrlEncodedPost] string token, [Get] bool guest,
        WebProgressTask task)
    {
        CheckRate(task, Program.Limiters.Rest);
        return User(token, guest);
    }

    [Path("/api/lobby/create")]
    public Task<HttpDataSource> LobbyCreateEndpoint([UrlEncodedPost] string token, [Get] bool guest,
        WebProgressTask task)
    {
        CheckRate(task, Program.Limiters.Rest);
        return LobbyCreate(token, guest);
    }

    [Path("/api/lobby/join")]
    public Task<HttpDataSource> LobbyJoinEndpoint([UrlEncodedPost] string lobby,
        [UrlEncodedPost] string token, [Get] bool guest, WebProgressTask task)
    {
        CheckRate(task, Program.Limiters.Rest);
        return LobbyJoin(lobby, token, guest);
    }

    [Path("/api/guest/create")]
    public Task<HttpDataSource> GuestCreateEndpoint([UrlEncodedPost] string name,
        [UrlEncodedPost] string image, [UrlEncodedPost] string language, WebProgressTask task)
    {
        CheckRate(task, Program.Limiters.Rest);
        name = InputValidation.NormalizeUsername(name);
        var error = InputValidation.ValidateUsername(name, Program.Limits)
            ?? InputValidation.ValidateImage(image, Program.Limits)
            ?? InputValidation.ValidateLanguage(language);
        if (error is not null)
            throw new HttpException(HttpStateCode.BadRequest, ErrorJson(error));
        // only valid requests count, so a typo doesn't use up the allowance
        CheckRate(task, Program.Limiters.GuestCreate);
        return GuestCreate(name, image, language);
    }

    [Path("/api/maintenance")]
    public Task<HttpDataSource> MaintenanceEndpoint([UrlEncodedPost] string key, UrlEncodedData post,
        WebProgressTask task)
    {
        CheckRate(task, Program.Limiters.Rest);
        return Maintenance(key, post.Parameter.TryGetValue("reason", out string? reason) ? reason : null);
    }

    /// <summary>
    /// Takes one request from the allowance of the client. Throws a 429 if it is used up. The
    /// check runs synchronously, so MaxLib gets the <see cref="HttpException" /> directly. Clients
    /// in <see cref="ServerLimits.SharedNetworks" /> get a larger allowance.
    /// </summary>
    private static void CheckRate(WebProgressTask task, RateLimiter<IPAddress> limiter)
    {
        var client = ClientAddress.Resolve(
            (task.Connection?.NetworkClient?.Client.RemoteEndPoint as IPEndPoint)?.Address,
            task.Request.GetHeader("X-Forwarded-For"),
            Program.Limits.TrustedProxies
        );
        if (client is null || limiter.TryTake(ClientAddress.RateKey(client), Program.Limits.RateFactor(client)))
            return;
        Serilog.Log.Warning("Rate limit {rate} exceeded by {client} at {path}",
            limiter.Rate, client, task.Request.Location.DocumentPath);
        throw new HttpException(HttpStateCode.TooManyRequests,
            ErrorJson("too many requests, try again later"));
    }

    private static MemoryStream UserToJson(Werewolf.User.UserInfo? user)
    {
        var s = new MemoryStream();
        var w = new Utf8JsonWriter(s);
        try
        {
            if (user is null)
            {
                w.WriteNullValue();
                return s;
            }
            w.WriteStartObject();
            w.WriteString("id", user.Id.ToString());
            w.WriteBoolean("is_guest", user.IsGuest);

            w.WriteStartObject("config");
            w.WriteString("username", user.Config.Username);
            w.WriteString("image", user.Config.Image);
            w.WriteString("theme_color", user.Config.ThemeColor);
            w.WriteString("background_image", user.Config.BackgroundImage);
            w.WriteString("language", user.Config.Language);
            w.WriteEndObject();

            w.WriteStartObject("stats");
            w.WriteNumber("win_games", user.Stats.WinGames);
            w.WriteNumber("killed", user.Stats.Killed);
            w.WriteNumber("loose_games", user.Stats.LooseGames);
            w.WriteNumber("leader", user.Stats.Leader);
            w.WriteNumber("level", user.Stats.Level);
            w.WriteNumber("current_xp", user.Stats.CurrentXp);
            w.WriteNumber("level_max_xp", user.Stats.LevelMaxXP);
            w.WriteEndObject();

            w.WriteEndObject();

            return s;
        }
        finally
        {
            w.Flush();
        }
    }

    private async Task<HttpDataSource> User(string token, bool guest)
    {
        if (Program.MaintenanceMode)
            return new HttpStringDataSource("null")
            {
                MimeType = MimeType.ApplicationJson,
            };

        UserId? guestId;
        var user = GameController.UserFactory is UserController controller
            ? (guest
                ? ((guestId = GameController.Current.GetGuestIdFromToken(token)) != null
                    ? controller.GetCachedUser(guestId.Value)
                    : null
                )
                : await controller.GetUserFromToken(token).CAF()
            )
            : null;
        if (guest && user is not null && !user.IsGuest)
            user = null;

        return new HttpStreamDataSource(UserToJson(user))
        {
            MimeType = MimeType.ApplicationJson,
        };
    }

    private static HttpStringDataSource ErrorJson(string message)
    {
        using var s = new MemoryStream();
        using (var w = new Utf8JsonWriter(s))
        {
            w.WriteStartObject();
            w.WriteString("error", message);
            w.WriteEndObject();
        }
        return new HttpStringDataSource(System.Text.Encoding.UTF8.GetString(s.ToArray()))
        {
            MimeType = MimeType.ApplicationJson,
        };
    }

    private async Task<HttpDataSource> LobbyCreate(string token, bool guest)
    {
        if (Program.MaintenanceMode)
            return new HttpStringDataSource("null")
            {
                MimeType = MimeType.ApplicationJson,
            };

        UserId? guestId;
        var user = GameController.UserFactory is UserController controller
            ? (guest
                ? ((guestId = GameController.Current.GetGuestIdFromToken(token)) != null
                    ? controller.GetCachedUser(guestId.Value)
                    : null
                )
                : await controller.GetUserFromToken(token).CAF()
            )
            : null;
        if (guest && user is not null && !user.IsGuest)
            user = null;
        if (user is null)
        {
            return new HttpStringDataSource("null")
            {
                MimeType = MimeType.ApplicationJson,
            };
        }
        CheckLobbiesOfUser(user.Id);
        if (!Program.Limiters.LobbyCreate.TryTake(user.Id))
        {
            Serilog.Log.Warning("Lobby create rate {rate} exceeded by {user}",
                Program.Limiters.LobbyCreate.Rate, user.Id);
            throw new HttpException(HttpStateCode.TooManyRequests,
                ErrorJson("too many new lobbies, try again later"));
        }
        var gid = GameController.Current.CreateGame(user);
        var room = GameController.Current.GetGame(gid)!;
        var userToken = GameController.Current.GetUserToken(room, user);

        var joinToken = await GameController.Current.GetJoinTokenAsync(gid).CAF();
        if (joinToken is null)
        {
            // Without a join token nobody else can find this lobby (and the UI cannot use the
            // response). Drop the room again instead of leaking it.
            GameController.Current.RemoveGame(gid);
            Serilog.Log.Warning("Lobby creation failed: no join token from Pronto");
            return ErrorJson("cannot create lobby: the lobby registry (Pronto) is not reachable");
        }

        var s = new MemoryStream();
        var w = new Utf8JsonWriter(s);
        w.WriteStartObject();
        w.WriteString("id", userToken);
        w.WriteString("join-id", GameController.Current.GetLobbyToken(room));
        if (joinToken is null)
            w.WriteNull("join-token");
        else
        {
            w.WriteStartObject("join-token");
            w.WriteString("token", joinToken.Token);
            w.WriteString("alive-until", joinToken.AliveUntil);
            w.WriteEndObject();
        }
        w.WriteEndObject();
        w.Flush();

        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30));
            if (room.Users.TryGetValue(user.Id, out Theme.GameUserEntry? entry)
                && !entry.WasOnlineOnce)
            {
                room.RemoveParticipant(user);
                if (room.Users.IsEmpty)
                    GameController.Current.RemoveGame(room.Id);
            }
        });

        return new HttpStreamDataSource(s)
        {
            MimeType = MimeType.ApplicationJson
        };
    }

    private async Task<HttpDataSource> LobbyJoin(string lobby, string token, bool guest)
    {
        if (Program.MaintenanceMode)
            return new HttpStringDataSource("null")
            {
                MimeType = MimeType.ApplicationJson,
            };

        UserId? guestId;
        var user = GameController.UserFactory is UserController controller
            ? (guest
                ? ((guestId = GameController.Current.GetGuestIdFromToken(token)) != null
                    ? controller.GetCachedUser(guestId.Value)
                    : null
                )
                : await controller.GetUserFromToken(token).CAF()
            )
            : null;
        if (guest && user is not null && !user.IsGuest)
            user = null;
        if (user is null)
        {
            return new HttpStringDataSource("null")
            {
                MimeType = MimeType.ApplicationJson,
            };
        }

        var room = GameController.Current.GetLobbyFromToken(lobby);
        if (room is null)
        {
            return new HttpStringDataSource("null")
            {
                MimeType = MimeType.ApplicationJson,
            };
        }
        if (!room.Users.ContainsKey(user.Id))
        {
            CheckLobbiesOfUser(user.Id);
            var maxUsers = Program.Limits.MaxUsersPerLobby;
            if (maxUsers > 0 && room.Users.Count >= maxUsers)
                throw new HttpException(HttpStateCode.Forbidden,
                    ErrorJson($"the lobby is full (max {maxUsers} users)"));
        }
        room.AddParticipant(user);

        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30));
            if (room.Users.TryGetValue(user.Id, out Theme.GameUserEntry? entry)
                && !entry.WasOnlineOnce)
            {
                room.RemoveParticipant(user);
                if (room.Users.IsEmpty)
                    GameController.Current.RemoveGame(room.Id);
            }
        });

        var userToken = GameController.Current.GetUserToken(room, user);
        return new HttpStringDataSource($"\"{userToken.Replace("\"", "\\\"")}\"")
        {
            MimeType = MimeType.ApplicationJson
        };
    }

    /// <summary>
    /// Throws a 403 if the user is already member of the maximum number of lobbies.
    /// </summary>
    private static void CheckLobbiesOfUser(UserId user)
    {
        var max = Program.Limits.MaxLobbiesPerUser;
        if (max <= 0 || GameController.Current.CountGamesOfUser(user) < max)
            return;
        Serilog.Log.Warning("User {user} is already member of {max} lobbies", user, max);
        throw new HttpException(HttpStateCode.Forbidden,
            ErrorJson($"you are already member of {max} lobbies, leave one first"));
    }

    private async Task<HttpDataSource> GuestCreate(string name, string image, string language)
    {
        if (!(GameController.UserFactory is UserController controller) || Program.MaintenanceMode)
        {
            return new HttpStringDataSource("null")
            {
                MimeType = MimeType.ApplicationJson,
            };
        }

        var user = await controller.CreateAsync(null, new Werewolf.User.DB.UserConfig
        {
            Username = name,
            Image = image,
            Language = language,
        }).CAF();

        if (user is null)
        {
            return new HttpStringDataSource("null")
            {
                MimeType = MimeType.ApplicationJson,
            };
        }

        var id = GameController.Current.GetGuestIdToken(user.Id);

        return new HttpStringDataSource($"\"{id.Replace("\"", "\\\"")}\"")
        {
            MimeType = MimeType.ApplicationJson
        };
    }

    private const string MaintenanceKeyPath = "maintenance.key";

    /// <summary>
    /// Keys shorter than this are rejected and the maintenance endpoint stays disabled. Create a
    /// key with <c>openssl rand -hex 32 &gt; maintenance.key</c> (64 characters).
    /// </summary>
    internal const int MaintenanceKeyMinLength = 32;

    /// <summary>
    /// After a failed attempt, every attempt is rejected for this time without checking the key.
    /// This is global and not per client, because behind a reverse proxy all requests come from
    /// the same address.
    /// </summary>
    private static readonly TimeSpan MaintenanceLockout = TimeSpan.FromSeconds(5);

    private static readonly object maintenanceLock = new();
    private static DateTime maintenanceLockedUntil = DateTime.MinValue;

    private enum MaintenanceKeyState
    {
        Missing,
        TooShort,
        Valid,
    }

    private static MaintenanceKeyState ReadMaintenanceKey(out string key)
    {
        key = "";
        if (!File.Exists(MaintenanceKeyPath))
            return MaintenanceKeyState.Missing;
        key = File.ReadAllText(MaintenanceKeyPath).Trim();
        return key.Length < MaintenanceKeyMinLength ? MaintenanceKeyState.TooShort : MaintenanceKeyState.Valid;
    }

    /// <summary>
    /// Logs at startup whether the maintenance endpoint is usable.
    /// </summary>
    internal static void CheckMaintenanceKey()
    {
        switch (ReadMaintenanceKey(out _))
        {
            case MaintenanceKeyState.Missing:
                Serilog.Log.Information("Maintenance endpoint disabled: no {path} found", MaintenanceKeyPath);
                break;
            case MaintenanceKeyState.TooShort:
                Serilog.Log.Warning(
                    "Maintenance endpoint disabled: {path} is shorter than {length} characters. " +
                    "Create a new key with: openssl rand -hex 32 > maintenance.key",
                    MaintenanceKeyPath, MaintenanceKeyMinLength);
                break;
            case MaintenanceKeyState.Valid:
                Serilog.Log.Information("Maintenance endpoint enabled");
                break;
        }
    }

    private static bool KeyEquals(string expected, string actual)
    {
        // Hash both values first, so the comparison takes the same time for every input and
        // does not reveal the length of the key.
        Span<byte> a = stackalloc byte[SHA256.HashSizeInBytes];
        Span<byte> b = stackalloc byte[SHA256.HashSizeInBytes];
        _ = SHA256.HashData(Encoding.UTF8.GetBytes(expected), a);
        _ = SHA256.HashData(Encoding.UTF8.GetBytes(actual), b);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static HttpDataSource MaintenanceError(string error)
        => new HttpStringDataSource($"{{\"success\":false,\"error\":\"{error}\"}}")
        {
            MimeType = MimeType.ApplicationJson,
        };

    private Task<HttpDataSource> Maintenance(string key, string? reason)
    {
        lock (maintenanceLock)
        {
            if (DateTime.UtcNow < maintenanceLockedUntil)
            {
                Serilog.Log.Warning("Maintenance request rejected: locked after a failed attempt");
                return Task.FromResult(MaintenanceError("locked"));
            }

            switch (ReadMaintenanceKey(out var expected))
            {
                case MaintenanceKeyState.Missing:
                case MaintenanceKeyState.TooShort:
                    Serilog.Log.Warning("Maintenance request rejected: endpoint disabled (missing or too short {path})", MaintenanceKeyPath);
                    return Task.FromResult(MaintenanceError("disabled"));
            }

            if (!KeyEquals(expected, key.Trim()))
            {
                maintenanceLockedUntil = DateTime.UtcNow + MaintenanceLockout;
                Serilog.Log.Warning("Maintenance request rejected: invalid key, locked for {time}", MaintenanceLockout);
                return Task.FromResult(MaintenanceError("invalid key"));
            }
        }

        return Task.FromResult(EnterMaintenance(reason));
    }

    private static HttpDataSource EnterMaintenance(string? reason)
    {

        Serilog.Log.Information("Enter Maintenance mode (reason: {reason})", reason);

        Program.MaintenanceMode = true;
        Program.ForcedShutdown = DateTime.UtcNow + TimeSpan.FromMinutes(30);

        GameController.Current.BroadcastEvent(new Events.EnterMaintenance()
        {
            Reason = reason,
            ForcedShutdown = Program.ForcedShutdown,
        });

        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromMinutes(30)).ConfigureAwait(false);
            try
            {
                await Task.WhenAny(
                    Task.Delay(TimeSpan.FromSeconds(10)),
                    GameController.Current.CloseAllWsConnectionsBecauseOfRestart()
                ).CAF();
            }
            catch (TaskCanceledException) { }
            Program.CloseServer();
        });

        var m = new MemoryStream();
        var w = new Utf8JsonWriter(m);
        w.WriteStartObject();
        w.WriteBoolean("success", true);
        if (reason is null)
            w.WriteNull("reason");
        else w.WriteString("reason", reason);
        w.WriteEndObject();
        w.Flush();

        return new HttpStreamDataSource(m)
        {
            MimeType = MimeType.ApplicationJson,
        };
    }
}
