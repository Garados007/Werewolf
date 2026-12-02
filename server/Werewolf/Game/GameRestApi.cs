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
    public Task<HttpDataSource> UserEndpoint([UrlEncodedPost] string token, [Get] bool guest)
        => User(token, guest);

    [Path("/api/lobby/create")]
    public Task<HttpDataSource> LobbyCreateEndpoint([UrlEncodedPost] string token, [Get] bool guest)
        => LobbyCreate(token, guest);

    [Path("/api/lobby/join")]
    public Task<HttpDataSource> LobbyJoinEndpoint([UrlEncodedPost] string lobby,
        [UrlEncodedPost] string token, [Get] bool guest)
        => LobbyJoin(lobby, token, guest);

    [Path("/api/guest/create")]
    public Task<HttpDataSource> GuestCreateEndpoint([UrlEncodedPost] string name,
        [UrlEncodedPost] string image, [UrlEncodedPost] string language)
        => GuestCreate(name, image, language);

    [Path("/api/maintenance")]
    public Task<HttpDataSource> MaintenanceEndpoint([UrlEncodedPost] string key, UrlEncodedData post)
        => Maintenance(key, post.Parameter.TryGetValue("reason", out string? reason) ? reason : null);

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
        room.AddParticipant(user);

        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30));
            if (room.Users.TryGetValue(user.Id, out Theme.GameUserEntry? entry)
                && !entry.WasOnlineOnce)
            {
                room.RemoveParticipant(user);
            }
        });

        var userToken = GameController.Current.GetUserToken(room, user);
        return new HttpStringDataSource($"\"{userToken.Replace("\"", "\\\"")}\"")
        {
            MimeType = MimeType.ApplicationJson
        };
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

    private async Task<HttpDataSource> Maintenance(string key, string? reason)
    {
        if (!File.Exists("maintenance.key") ||
            (await File.ReadAllTextAsync("maintenance.key").CAF()).Trim() != key.Trim())
        {
            return new HttpStringDataSource("{\"success\":false,\"error\":\"invalid key\"}")
            {
                MimeType = MimeType.ApplicationJson,
            };
        }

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
