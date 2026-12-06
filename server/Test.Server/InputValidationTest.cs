using Werewolf;

namespace Test.Server;

[TestClass]
public class InputValidationTest
{
    private static readonly ServerLimits limits = new();

    [TestMethod]
    [DataRow("Max")]
    [DataRow("Anna Lena")]
    [DataRow("Jürgen-Ömer_42")]
    [DataRow("狼人")]
    [DataRow("Wolf 🐺")]
    [DataRow("👨‍👩‍👧")] // zero width joiner sequence
    [DataRow("12345678901234567890123456789012")] // 32
    public void ValidUsername(string name)
    {
        IsNull(InputValidation.ValidateUsername(name, limits));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow(" Max")]
    [DataRow("Max ")]
    [DataRow("Max  Mustermann")]
    [DataRow("Max\nMustermann")]
    [DataRow("Max\tMustermann")]
    [DataRow("Max Mustermann")] // no-break space
    [DataRow("Max​Mustermann")] // zero width space
    [DataRow("Max‮Mustermann")] // right-to-left override
    [DataRow("Max\0")]
    [DataRow("123456789012345678901234567890123")] // 33
    public void InvalidUsername(string name)
    {
        IsNotNull(InputValidation.ValidateUsername(name, limits));
    }

    [TestMethod]
    public void UsernameCountsTextElements()
    {
        // 32 emoji are 64 UTF-16 chars but 32 characters for the user
        IsNull(InputValidation.ValidateUsername(string.Concat(Enumerable.Repeat("🐺", 32)), limits));
        IsNotNull(InputValidation.ValidateUsername(string.Concat(Enumerable.Repeat("🐺", 33)), limits));
        // combining marks don't allow longer names
        IsNotNull(InputValidation.ValidateUsername("a" + new string('́', 10_000), limits));
    }

    [TestMethod]
    public void NormalizeUsername()
    {
        AreEqual("Max", InputValidation.NormalizeUsername("  Max \t"));
    }

    [TestMethod]
    [DataRow("@Max")]
    [DataRow("@a1b2c3")]
    [DataRow("https://example.com/avatar.png")]
    [DataRow("http://example.com/a.png")]
    public void ValidImage(string image)
    {
        IsNull(InputValidation.ValidateImage(image, limits));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("Max")]
    [DataRow("javascript:alert(1)")]
    [DataRow("data:image/png;base64,AAAA")]
    [DataRow("ftp://example.com/a.png")]
    [DataRow("@Max\n")]
    public void InvalidImage(string image)
    {
        IsNotNull(InputValidation.ValidateImage(image, limits));
    }

    [TestMethod]
    public void ImageLength()
    {
        IsNull(InputValidation.ValidateImage("@" + new string('a', 511), limits));
        IsNotNull(InputValidation.ValidateImage("@" + new string('a', 512), limits));
    }

    [TestMethod]
    public void BackgroundUrl()
    {
        IsNull(InputValidation.ValidateBackgroundUrl("", limits));
        IsNull(InputValidation.ValidateBackgroundUrl("https://example.com/bg.jpg", limits));
        IsNotNull(InputValidation.ValidateBackgroundUrl("javascript:alert(1)", limits));
        IsNotNull(InputValidation.ValidateBackgroundUrl("not a url", limits));
        var url = "https://example.com/" + new string('a', 512);
        IsNotNull(InputValidation.ValidateBackgroundUrl(url, limits));
    }

    [TestMethod]
    public void Chat()
    {
        IsNull(InputValidation.ValidateChat("day", "Hello", limits));
        IsNull(InputValidation.ValidateChat(null, new string('a', 1000), limits));
        IsNotNull(InputValidation.ValidateChat(null, new string('a', 1001), limits));
        IsNotNull(InputValidation.ValidateChat(null, "  ", limits));
        IsNotNull(InputValidation.ValidateChat(new string('p', 201), "Hello", limits));
    }

    [TestMethod]
    public void LanguageAndColors()
    {
        IsNull(InputValidation.ValidateLanguage("de"));
        IsNull(InputValidation.ValidateLanguage("en-GB"));
        IsNotNull(InputValidation.ValidateLanguage("de; drop"));
        IsNotNull(InputValidation.ValidateLanguage("abcdefghijk"));
        IsNull(InputValidation.ValidateThemeColor("#a0B1c2"));
        IsNotNull(InputValidation.ValidateThemeColor("red"));
        IsNull(InputValidation.ValidateThemeLang("default"));
        IsNull(InputValidation.ValidateThemeLang("rotlicht"));
        IsNotNull(InputValidation.ValidateThemeLang("../etc"));
        IsNotNull(InputValidation.ValidateThemeLang(new string('a', 65)));
    }

    [TestMethod]
    public void LimitsFromConfig()
    {
        // IniGroup.Add of MaxLib.Ini 1.1.1 overflows the stack, so parse a file instead
        var path = Path.GetTempFileName();
        File.WriteAllText(path, """
            [limits]
            chat-max-length=200
            guest-create-rate="2/30"
            chat-rate="off"
            trusted-proxies=""
            shared-networks="198.51.100.0/24 2001:db8::/48"
            shared-network-factor=5
            unused-guest-timeout=120
            idle-lobby-timeout=0
            ws-send-queue=64
            """);
        MaxLib.Ini.IniGroup? group;
        try { group = new MaxLib.Ini.Parser.IniParser().Parse(path).GetGroup("limits"); }
        finally { File.Delete(path); }
        IsNotNull(group);
        var config = ServerLimits.FromConfig(group);
        AreEqual(200, config.ChatMaxLength);
        AreEqual(new Rate(2, TimeSpan.FromSeconds(30)), config.GuestCreateRate);
        IsTrue(config.ChatRate.IsUnlimited);
        AreEqual(0, config.TrustedProxies.Count);
        AreEqual(2, config.SharedNetworks.Count);
        AreEqual(5, config.SharedNetworkFactor);
        AreEqual(TimeSpan.FromMinutes(2), config.UnusedGuestTimeout);
        AreEqual(TimeSpan.Zero, config.IdleLobbyTimeout);
        AreEqual(64, config.WebSocketSendQueue);
        // untouched values keep the defaults
        AreEqual(32, config.UsernameMaxLength);
        AreEqual(limits.RestRate, config.RestRate);
        AreEqual(200, config.MaxUsersPerLobby);
    }
}
