using System.Net;

namespace Werewolf;

/// <summary>
/// Finds the address of the client for per-client limits. Behind a reverse proxy every request
/// comes from the proxy, so the <c>X-Forwarded-For</c> header is used if (and only if) the direct
/// peer is a trusted proxy. The header is read from right to left and the first address that is
/// not a trusted proxy is the client; a client cannot spoof it by sending its own header.
/// </summary>
public static class ClientAddress
{
    public static IPAddress? Resolve(IPAddress? peer, string? forwardedFor,
        IReadOnlyList<IPNetwork> trustedProxies)
    {
        if (peer is null)
            return null;
        peer = Normalize(peer);
        if (!IsTrusted(peer, trustedProxies) || string.IsNullOrWhiteSpace(forwardedFor))
            return peer;
        var entries = forwardedFor.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var client = peer;
        for (int i = entries.Length - 1; i >= 0; --i)
        {
            if (!TryParse(entries[i], out var address))
                break; // garbage: stop at the last address we know
            client = Normalize(address);
            if (!IsTrusted(client, trustedProxies))
                break;
        }
        return client;
    }

    /// <summary>
    /// Parses a space separated list of networks (<c>10.0.0.0/8</c>) or single addresses.
    /// </summary>
    public static IReadOnlyList<IPNetwork> ParseNetworks(string? value)
    {
        var result = new List<IPNetwork>();
        if (string.IsNullOrWhiteSpace(value))
            return result;
        foreach (var entry in value.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IPNetwork.TryParse(entry, out var network))
                result.Add(network);
            else if (IPAddress.TryParse(entry, out var address))
                result.Add(new IPNetwork(address, address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128));
            else Serilog.Log.Warning("Invalid network {entry} in config, ignored", entry);
        }
        return result;
    }

    /// <summary>
    /// The key for the rate limits of a client. An IPv6 client usually gets a whole /64 network
    /// and can pick any address in it, so all addresses of a /64 share one allowance.
    /// </summary>
    public static IPAddress RateKey(IPAddress client)
    {
        if (client.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
            return client;
        var bytes = client.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes);
    }

    private static bool IsTrusted(IPAddress address, IReadOnlyList<IPNetwork> trustedProxies)
    {
        foreach (var network in trustedProxies)
            if (network.Contains(address))
                return true;
        return false;
    }

    private static IPAddress Normalize(IPAddress address)
        => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private static bool TryParse(string value, out IPAddress address)
    {
        // "1.2.3.4", "1.2.3.4:5678", "2001:db8::1" or "[2001:db8::1]:5678"
        if (IPAddress.TryParse(value, out address!))
            return true;
        if (IPEndPoint.TryParse(value, out var endPoint))
        {
            address = endPoint.Address;
            return true;
        }
        return false;
    }
}
