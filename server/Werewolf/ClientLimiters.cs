using System.Net;
using Werewolf.User;

namespace Werewolf;

/// <summary>
/// The rate limiters that are shared between all requests (keyed by client address or user). The
/// limiters per websocket connection live in the connection.
/// </summary>
public sealed class ClientLimiters(ServerLimits limits, TimeProvider? time = null)
{
    public RateLimiter<IPAddress> Rest { get; } = new(limits.RestRate, time);

    public RateLimiter<IPAddress> GuestCreate { get; } = new(limits.GuestCreateRate, time);

    public RateLimiter<UserId> LobbyCreate { get; } = new(limits.LobbyCreateRate, time);
}
