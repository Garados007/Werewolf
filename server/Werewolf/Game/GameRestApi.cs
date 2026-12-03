using System.Net;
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
}
