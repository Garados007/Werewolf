using MaxLib.Ini;

namespace Werewolf;

/// <summary>
/// Request and connection limits of the web server, read from the <c>[limits]</c> group of
/// <c>config.ini</c> (environment overrides: <c>LIMITS_MAX_CONTENT_LENGTH</c>, ...). The REST API
/// only receives small form posts and the WebSocket only small JSON events, so the defaults are
/// much tighter than the defaults of MaxLib.WebServer.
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
        };
    }

    private static TimeSpan Seconds(IniGroup group, string key, TimeSpan fallback)
        => TimeSpan.FromSeconds(group.GetInt32(key, (int)fallback.TotalSeconds));
}
