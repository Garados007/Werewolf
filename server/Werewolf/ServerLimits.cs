using MaxLib.Ini;

namespace Werewolf;

/// <summary>
/// Request and connection limits of the web server, read from the <c>[limits]</c> group of
/// <c>config.ini</c> (environment overrides: <c>LIMITS_MAX_CONTENT_LENGTH</c>, ...). The REST API
/// only receives small form posts and the WebSocket only small JSON events, so the defaults are
/// much tighter than the defaults of MaxLib.WebServer. Also holds the input limits (lengths of
/// names and chat messages) and the rate limits per client.
/// </summary>
public sealed class ServerLimits
{
    /// <summary>
    /// Maximum size of a request body in bytes. Larger requests get a 413.
    /// </summary>
    public int MaxContentLength { get; init; } = 64 * 1024;

    /// <summary>
    /// Time to wait for the first byte of a request.
    /// </summary>
    public TimeSpan MaxConnectionDelay { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Time to read the request line and all headers (protection against slow clients).
    /// </summary>
    public TimeSpan MaxHeaderReadTime { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Base time to read a request body. MaxLib adds Content-Length / 16 kB/s on top.
    /// </summary>
    public TimeSpan ContentReadBaseTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Maximum number of open connections (WebSockets included). -1 disables the limit.
    /// </summary>
    public int MaxConcurrentConnections { get; init; } = 1000;

    /// <summary>
    /// Maximum size of a received WebSocket message in bytes.
    /// </summary>
    public int WebSocketMaxMessageSize { get; init; } = 64 * 1024;

    /// <summary>
    /// Maximum number of fragments of a received WebSocket message.
    /// </summary>
    public int WebSocketMaxMessageFragments { get; init; } = 64;

    /// <summary>
    /// Maximum number of events queued for sending to one WebSocket client. A client that
    /// can't keep up is disconnected and gets the full game state when it reconnects. 0 or
    /// less: no limit.
    /// </summary>
    public int WebSocketSendQueue { get; init; } = 512;

    /// <summary>
    /// Maximum length of a chat message in characters.
    /// </summary>
    public int ChatMaxLength { get; init; } = 1000;

    /// <summary>
    /// Maximum length of a guest name in characters (text elements).
    /// </summary>
    public int UsernameMaxLength { get; init; } = 32;

    /// <summary>
    /// Maximum length of a guest image (avatar code or url).
    /// </summary>
    public int ImageMaxLength { get; init; } = 512;

    /// <summary>
    /// Maximum length of the background image url of a user.
    /// </summary>
    public int UrlMaxLength { get; init; } = 512;

    /// <summary>
    /// Maximum number of lobbies a user can be member of at the same time. 0 disables the limit.
    /// </summary>
    public int MaxLobbiesPerUser { get; init; } = 3;

    /// <summary>
    /// Maximum number of users (players, leader and spectators) in one lobby. 0 disables the limit.
    /// </summary>
    public int MaxUsersPerLobby { get; init; } = 200;

    /// <summary>
    /// Requests to the REST API (<c>/api/...</c>) per client address.
    /// </summary>
    public Rate RestRate { get; init; } = new(600, TimeSpan.FromSeconds(60));

    /// <summary>
    /// Created guests per client address.
    /// </summary>
    public Rate GuestCreateRate { get; init; } = new(60, TimeSpan.FromSeconds(60));

    /// <summary>
    /// Created lobbies per user (not per address, so many users behind one NAT don't block each
    /// other).
    /// </summary>
    public Rate LobbyCreateRate { get; init; } = new(5, TimeSpan.FromSeconds(60));

    /// <summary>
    /// Received websocket messages per connection.
    /// </summary>
    public Rate WebSocketMessageRate { get; init; } = new(30, TimeSpan.FromSeconds(10));

    /// <summary>
    /// Chat messages per websocket connection.
    /// </summary>
    public Rate ChatRate { get; init; } = new(5, TimeSpan.FromSeconds(5));

    /// <summary>
    /// Reverse proxies whose <c>X-Forwarded-For</c> header is used to find the client address.
    /// Defaults to loopback and the private networks (a proxy on the same host or in a docker
    /// network). Public clients cannot spoof their address with it.
    /// </summary>
    public IReadOnlyList<System.Net.IPNetwork> TrustedProxies { get; init; }
        = ClientAddress.ParseNetworks(DefaultTrustedProxies);

    /// <summary>
    /// Networks where many users share one address (a university or company NAT). The rates per
    /// client address are multiplied by <see cref="SharedNetworkFactor" /> for them. Empty by
    /// default: a shared address can't be detected from the outside, so the operator adds it.
    /// </summary>
    public IReadOnlyList<System.Net.IPNetwork> SharedNetworks { get; init; } = [];

    /// <summary>
    /// Factor for the rates per client address of <see cref="SharedNetworks" />.
    /// </summary>
    public int SharedNetworkFactor { get; init; } = 10;

    /// <summary>
    /// A guest that is in no lobby for this time is removed. Zero disables the cleanup.
    /// </summary>
    public TimeSpan UnusedGuestTimeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// A lobby without any online user for this time is removed. Zero disables the cleanup.
    /// </summary>
    public TimeSpan IdleLobbyTimeout { get; init; } = TimeSpan.FromMinutes(5);

    public const string DefaultTrustedProxies
        = "127.0.0.0/8 ::1/128 10.0.0.0/8 172.16.0.0/12 192.168.0.0/16 fc00::/7";

    /// <summary>
    /// Factor for the rates per client address (see <see cref="SharedNetworks" />).
    /// </summary>
    public int RateFactor(System.Net.IPAddress client)
    {
        foreach (var network in SharedNetworks)
            if (network.Contains(client))
                return SharedNetworkFactor;
        return 1;
    }

    public static ServerLimits FromConfig(IniGroup? group)
    {
        var defaults = new ServerLimits();
        if (group is null)
            return defaults;
        return new ServerLimits
        {
            MaxContentLength = group.GetInt32("max-content-length", defaults.MaxContentLength),
            MaxConnectionDelay = Seconds(group, "max-connection-delay", defaults.MaxConnectionDelay),
            MaxHeaderReadTime = Seconds(group, "max-header-read-time", defaults.MaxHeaderReadTime),
            ContentReadBaseTimeout = Seconds(group, "content-read-base-timeout", defaults.ContentReadBaseTimeout),
            MaxConcurrentConnections = group.GetInt32("max-concurrent-connections", defaults.MaxConcurrentConnections),
            WebSocketMaxMessageSize = group.GetInt32("ws-max-message-size", defaults.WebSocketMaxMessageSize),
            WebSocketMaxMessageFragments = group.GetInt32("ws-max-message-fragments", defaults.WebSocketMaxMessageFragments),
            WebSocketSendQueue = group.GetInt32("ws-send-queue", defaults.WebSocketSendQueue),
            ChatMaxLength = group.GetInt32("chat-max-length", defaults.ChatMaxLength),
            UsernameMaxLength = group.GetInt32("name-max-length", defaults.UsernameMaxLength),
            ImageMaxLength = group.GetInt32("image-max-length", defaults.ImageMaxLength),
            UrlMaxLength = group.GetInt32("url-max-length", defaults.UrlMaxLength),
            MaxLobbiesPerUser = group.GetInt32("max-lobbies-per-user", defaults.MaxLobbiesPerUser),
            MaxUsersPerLobby = group.GetInt32("max-users-per-lobby", defaults.MaxUsersPerLobby),
            RestRate = Rate.Parse(group.GetString("rest-rate", null), defaults.RestRate),
            GuestCreateRate = Rate.Parse(group.GetString("guest-create-rate", null), defaults.GuestCreateRate),
            LobbyCreateRate = Rate.Parse(group.GetString("lobby-create-rate", null), defaults.LobbyCreateRate),
            WebSocketMessageRate = Rate.Parse(group.GetString("ws-message-rate", null), defaults.WebSocketMessageRate),
            ChatRate = Rate.Parse(group.GetString("chat-rate", null), defaults.ChatRate),
            TrustedProxies = group.GetString("trusted-proxies", null) is string proxies
                ? ClientAddress.ParseNetworks(proxies)
                : defaults.TrustedProxies,
            SharedNetworks = group.GetString("shared-networks", null) is string shared
                ? ClientAddress.ParseNetworks(shared)
                : defaults.SharedNetworks,
            SharedNetworkFactor = Math.Max(1, group.GetInt32("shared-network-factor", defaults.SharedNetworkFactor)),
            UnusedGuestTimeout = Seconds(group, "unused-guest-timeout", defaults.UnusedGuestTimeout),
            IdleLobbyTimeout = Seconds(group, "idle-lobby-timeout", defaults.IdleLobbyTimeout),
        };
    }

    private static TimeSpan Seconds(IniGroup group, string key, TimeSpan fallback)
        => TimeSpan.FromSeconds(group.GetInt32(key, (int)fallback.TotalSeconds));
}
