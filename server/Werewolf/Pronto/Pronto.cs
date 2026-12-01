using System.Text.Json;

namespace Werewolf.Pronto;

public class Pronto : IDisposable
{
    public ProntoConfig Config { get; private set; }

    public string? Id { get; private set; }

    private readonly Timer timer;

    /// <summary>
    /// Timeout for a single request to the Pronto server. Requests are made synchronously from
    /// the heartbeat timer and from game code (<see cref="SendUpdate"/>), so this has to be short.
    /// </summary>
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    private readonly HttpClient? httpClient;

    public Pronto(ProntoConfig config)
    {
        BeginEdit();
        Config = config;
        if (Uri.TryCreate(config.Url, UriKind.Absolute, out Uri? baseUri)
            && (baseUri.Scheme == Uri.UriSchemeHttp || baseUri.Scheme == Uri.UriSchemeHttps))
        {
            httpClient = new HttpClient
            {
                BaseAddress = new Uri(baseUri.AbsoluteUri.TrimEnd('/') + "/"),
                Timeout = RequestTimeout,
            };
            httpClient.DefaultRequestHeaders.Add("token", Config.Token);
        }
        else
        {
            Serilog.Log.Error(
                "Pronto: invalid url {url} (absolute http or https url expected). " +
                "The server will not register at Pronto and cannot create join tokens.",
                config.Url
            );
        }
        server = new ProntoServer(this)
        {
            Developer = config.Developer,
            Fallback = config.Fallback,
            MaxClients = config.MaxClients,
        };
        games = new Dictionary<string, ProntoGame>();
        dirty = false;
        EndEdit();
        timer = new Timer(
            _ =>
            {
                // An exception in a timer callback terminates the process.
                try { SendUpdate(); }
                catch (Exception e) { Serilog.Log.Error(e, "Pronto: heartbeat failed"); }
            },
            null,
            Config.KeepAliveInterval,
            Config.KeepAliveInterval
        );
    }

    private readonly ProntoServer server;
    private readonly Dictionary<string, ProntoGame> games;

    public ProntoServer GetServer()
        => server;

    public ProntoGame GetGame(string id)
    {
        if (!games.TryGetValue(id, out ProntoGame? game))
            games.Add(id, game = new ProntoGame(this, id)
            {
                MaxRooms = Config.MaxRooms,
            });
        return game;
    }

    public void RemoveGame(string id)
    {
        games.Remove(id);
    }

    private int locked;
    private bool dirty;

    private DateTime lockedUntil = DateTime.MinValue;

    public void BeginEdit()
    {
        locked = 1;
    }

    public void EndEdit()
    {
        locked = 0;
        if (dirty)
        {
            SendUpdate();
        }
    }

    public event Action<Pronto>? OnBeforeSendUpdate;

    public void SendUpdate()
    {
        dirty = true;
        if (Interlocked.Exchange(ref locked, 1) != 0)
            return;
        try
        {

            var now = DateTime.Now;
            var until = lockedUntil;
            if (now < until)
            {
                Task.Run(async () =>
                {
                    await Task.Delay(lockedUntil - now).CAF();
                    if (lockedUntil == until)
                        SendUpdate();
                });
                return;
            }
            lockedUntil = now + Config.NotifyCooldown;

            OnBeforeSendUpdate?.Invoke(this);
            UploadStatus().Wait();
        }
        catch (Exception e)
        {
            // SendUpdate is called from the heartbeat timer and synchronously from game code.
            // A failing status upload must never break either of them.
            Serilog.Log.Error(e, "Pronto: cannot send status update");
        }
        finally
        {
            dirty = false;
            locked = 0;
        }
    }

    private byte[] WriteToJson()
    {
        using var m = new MemoryStream();
        using var w = new Utf8JsonWriter(m);
        w.WriteStartObject();
        w.WriteString("name", server.Name);
        w.WriteString("uri", server.Uri);
        w.WriteBoolean("developer", server.Developer);
        w.WriteBoolean("fallback", server.Fallback);
        w.WriteBoolean("full", server.Full);
        w.WriteBoolean("maintenance", server.Maintenance);
        if (server.MaxClients is null)
            w.WriteNull("max-clients");
        else w.WriteNumber("max-clients", server.MaxClients.Value);
        w.WriteStartArray("games");
        foreach (var (_, game) in games)
        {
            w.WriteStartObject();
            w.WriteString("name", game.Id);
            w.WriteString("uri", game.Uri);
            w.WriteNumber("rooms", game.Rooms);
            if (game.MaxRooms is null)
                w.WriteNull("max-rooms");
            else w.WriteNumber("max-rooms", game.MaxRooms.Value);
            w.WriteNumber("clients", game.Clients);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
        w.Flush();
        return m.ToArray();
    }

    private async Task UploadStatus()
    {
        if (httpClient is null)
            return;
        JsonDocument json;
        try
        {
            using var content = new ByteArrayContent(WriteToJson());
            content.Headers.ContentType = new("application/json");
            using var response = await httpClient.PostAsync("v1/update", content).CAF();
            if (!response.IsSuccessStatusCode)
            {
                Serilog.Log.Warning(
                    "Pronto: cannot upload server status, status code {code}",
                    (int)response.StatusCode
                );
                return;
            }
            using var result = await response.Content.ReadAsStreamAsync().CAF();
            json = await JsonDocument.ParseAsync(result).CAF();
        }
        catch (Exception e) when (IsRequestFailure(e))
        {
            Serilog.Log.Warning(
                "Pronto: cannot upload server status to {url}: {message}",
                Config.Url, e.Message
            );
            return;
        }
        catch (JsonException e)
        {
            Serilog.Log.Error(e, "Pronto: invalid response for server status upload");
            return;
        }
        using var _ = json;
        var oldId = Id;
        if (json.RootElement.ValueKind == JsonValueKind.Object
            && json.RootElement.TryGetProperty("id", out JsonElement idElement)
            && idElement.ValueKind == JsonValueKind.String)
            Id = idElement.GetString();
        if (oldId != Id)
            Serilog.Log.Information("Pronto: Server Id is {id}", Id);
    }

    /// <summary>
    /// Requests a new join token from Pronto. Returns null if Pronto is not configured,
    /// unreachable or answers with an error.
    /// </summary>
    public async Task<ProntoJoinToken?> CreateToken(string game, string lobby)
    {
        if (httpClient is null)
            return null;

        using var s = new MemoryStream();
        using (var w = new Utf8JsonWriter(s))
        {
            w.WriteStartObject();
            w.WriteString("game", game);
            w.WriteString("lobby", lobby);
            w.WriteEndObject();
        }

        JsonDocument json;
        try
        {
            using var content = new ByteArrayContent(s.ToArray());
            content.Headers.ContentType = new("application/json");
            using var response = await httpClient.PostAsync("v1/token", content).CAF();
            if (!response.IsSuccessStatusCode)
            {
                Serilog.Log.Warning(
                    "Pronto: cannot fetch join token, status code {code}",
                    (int)response.StatusCode
                );
                return null;
            }
            using var result = await response.Content.ReadAsStreamAsync().CAF();
            json = await JsonDocument.ParseAsync(result).CAF();
        }
        catch (Exception e) when (IsRequestFailure(e))
        {
            Serilog.Log.Warning(
                "Pronto: cannot fetch join token from {url}: {message}",
                Config.Url, e.Message
            );
            return null;
        }
        catch (JsonException e)
        {
            Serilog.Log.Error(e, "Pronto: invalid response for join token");
            return null;
        }

        using var _ = json;
        var token = json.RootElement.ValueKind == JsonValueKind.Object
            && json.RootElement.TryGetProperty("token", out JsonElement node)
            && node.ValueKind == JsonValueKind.String
            ? node.GetString() : null;
        if (token is null)
            return null;
        // In the pronto specification are 15 minutes as live span stated.
        // The pronto server itself will discard tokens after 20 minutes.
        return new ProntoJoinToken(
            token,
            DateTime.UtcNow + TimeSpan.FromMinutes(15)
        );
    }

    /// <summary>
    /// Exceptions that <see cref="HttpClient"/> throws if the Pronto server is unreachable,
    /// too slow or the connection breaks.
    /// </summary>
    private static bool IsRequestFailure(Exception e)
        => e is HttpRequestException
            or TaskCanceledException // includes timeouts
            or IOException;

    public void Dispose()
    {
        timer.Dispose();
        httpClient?.Dispose();
    }
}
