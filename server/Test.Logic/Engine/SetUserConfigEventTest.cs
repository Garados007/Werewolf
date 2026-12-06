using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Test.Tools.User;
using Werewolf.Theme;
using Werewolf.User;

namespace Test.Logic.Engine;

/// <summary>
/// The SetUserConfig event is the only answer to a successful SetUserConfig request. It wrote
/// "user-config": null when the user wasn't in the cache of the room's theme (or the room had
/// no theme), which the UI decoder rejects. It now writes the config of its own user.
/// </summary>
[TestClass]
public class SetUserConfigEventTest
{
    private sealed class Config(string themeColor, string? backgroundImage, string language)
        : TestUserConfig(0)
    {
        public override string ThemeColor => themeColor;

        public override string? BackgroundImage => backgroundImage;

        public override string Language => language;
    }

    private sealed class User(int index, UserConfig config) : TestUserInfo(index)
    {
        public override UserConfig Config => config;
    }

    private static JsonElement Write(GameEvent @event, GameRoom game, UserInfo user)
    {
        using var m = new MemoryStream();
        using (var writer = new Utf8JsonWriter(m))
        {
            writer.WriteStartObject();
            @event.WriteContent(writer, game, user);
            writer.WriteEndObject();
        }
        return JsonDocument.Parse(m.ToArray()).RootElement.Clone();
    }

    [TestMethod]
    public void WritesOwnConfigWithoutThemeOrCache()
    {
        var user = new User(1, new Config("#336699", "https://example.org/bg.png", "en"));
        var game = new GameRoom(0, user);
        Assert.IsNull(game.Theme);

        var json = Write(new Werewolf.Theme.Events.SetUserConfig(user), game, user);

        var config = json.GetProperty("user-config");
        Assert.AreEqual(JsonValueKind.Object, config.ValueKind);
        Assert.AreEqual("#336699", config.GetProperty("theme").GetString());
        Assert.AreEqual("https://example.org/bg.png", config.GetProperty("background").GetString());
        Assert.AreEqual("en", config.GetProperty("language").GetString());
    }

    [TestMethod]
    public void WritesDefaultsForEmptyValues()
    {
        var user = new User(1, new Config("", null, ""));
        var game = new GameRoom(0, user);

        var config = Write(new Werewolf.Theme.Events.SetUserConfig(user), game, user)
            .GetProperty("user-config");

        Assert.AreEqual("#333333", config.GetProperty("theme").GetString());
        Assert.AreEqual("", config.GetProperty("background").GetString());
        Assert.AreEqual("de", config.GetProperty("language").GetString());
    }

    [TestMethod]
    public void IsOnlySentToItsUser()
    {
        var user = new User(1, new Config("#336699", null, "en"));
        var other = new TestUserInfo(2);
        var game = new GameRoom(0, user);
        var @event = new Werewolf.Theme.Events.SetUserConfig(user);

        Assert.IsTrue(@event.CanSendTo(game, user));
        Assert.IsFalse(@event.CanSendTo(game, other));
    }
}
