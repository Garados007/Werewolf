using System.Net;
using Werewolf;

namespace Test.Server;

[TestClass]
public class ClientAddressTest
{
    private static readonly IReadOnlyList<IPNetwork> trusted
        = ClientAddress.ParseNetworks(ServerLimits.DefaultTrustedProxies);

    private static string? Resolve(string? peer, string? header)
        => ClientAddress.Resolve(peer is null ? null : IPAddress.Parse(peer), header, trusted)?.ToString();

    [TestMethod]
    public void PublicPeerIgnoresHeader()
    {
        // a client cannot choose its own address
        AreEqual("203.0.113.5", Resolve("203.0.113.5", "198.51.100.1"));
    }

    [TestMethod]
    public void TrustedPeerWithoutHeader()
    {
        AreEqual("172.17.0.1", Resolve("172.17.0.1", null));
    }

    [TestMethod]
    public void TrustedPeerUsesHeader()
    {
        AreEqual("198.51.100.1", Resolve("172.17.0.1", "198.51.100.1"));
        AreEqual("198.51.100.1", Resolve("127.0.0.1", "198.51.100.1:4711"));
        AreEqual("2001:db8::1", Resolve("::1", "[2001:db8::1]:4711"));
    }

    [TestMethod]
    public void HeaderIsReadFromTheRight()
    {
        // the client sent a fake header, nginx appended the real address
        AreEqual("198.51.100.1", Resolve("172.17.0.1", "1.2.3.4, 198.51.100.1"));
        // a chain of trusted proxies is skipped
        AreEqual("198.51.100.1", Resolve("172.17.0.1", "1.2.3.4, 198.51.100.1, 10.0.0.3"));
    }

    [TestMethod]
    public void GarbageInHeader()
    {
        AreEqual("198.51.100.1", Resolve("172.17.0.1", "garbage, 198.51.100.1"));
        AreEqual("172.17.0.1", Resolve("172.17.0.1", "198.51.100.1, garbage"));
    }

    [TestMethod]
    public void MappedIPv4IsNormalized()
    {
        AreEqual("198.51.100.1", Resolve("::ffff:172.17.0.1", "198.51.100.1"));
        AreEqual("203.0.113.5", Resolve("::ffff:203.0.113.5", null));
    }

    [TestMethod]
    public void ParseNetworks()
    {
        var list = ClientAddress.ParseNetworks("10.0.0.0/8 192.0.2.7, ::1 invalid");
        AreEqual(3, list.Count);
        IsTrue(list[1].Contains(IPAddress.Parse("192.0.2.7")));
        IsFalse(list[1].Contains(IPAddress.Parse("192.0.2.8")));
        AreEqual(0, ClientAddress.ParseNetworks("").Count);
    }

    [TestMethod]
    public void NoTrustedProxies()
    {
        AreEqual("172.17.0.1",
            ClientAddress.Resolve(IPAddress.Parse("172.17.0.1"), "198.51.100.1", [])?.ToString());
    }

    [TestMethod]
    public void RateKeyGroupsIPv6By64()
    {
        AreEqual("2001:db8:1:2::", ClientAddress.RateKey(IPAddress.Parse("2001:db8:1:2:aaaa:bbbb:cccc:dddd")).ToString());
        AreEqual(ClientAddress.RateKey(IPAddress.Parse("2001:db8:1:2::1")),
            ClientAddress.RateKey(IPAddress.Parse("2001:db8:1:2::2")));
        AreNotEqual(ClientAddress.RateKey(IPAddress.Parse("2001:db8:1:2::1")),
            ClientAddress.RateKey(IPAddress.Parse("2001:db8:1:3::1")));
        AreEqual("203.0.113.5", ClientAddress.RateKey(IPAddress.Parse("203.0.113.5")).ToString());
    }

    [TestMethod]
    public void SharedNetworksGetAFactor()
    {
        var limits = new ServerLimits
        {
            SharedNetworks = ClientAddress.ParseNetworks("198.51.100.0/24"),
            SharedNetworkFactor = 10,
        };
        AreEqual(10, limits.RateFactor(IPAddress.Parse("198.51.100.7")));
        AreEqual(1, limits.RateFactor(IPAddress.Parse("203.0.113.5")));
        AreEqual(1, new ServerLimits().RateFactor(IPAddress.Parse("198.51.100.7")));
    }
}
