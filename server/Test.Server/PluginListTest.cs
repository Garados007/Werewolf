using Werewolf;

namespace Test.Server;

[TestClass]
public class PluginListTest
{
    private static readonly string[] twoGroups = ["Theme.werewolf.dll", "Theme.avalon.dll"];

    [TestMethod]
    public void ConfiguredListWins()
    {
        CollectionAssert.AreEqual(
            twoGroups,
            PluginList.Select(" Theme.werewolf.dll  Theme.avalon.dll ", ["Theme.other.dll"]).ToList());
    }

    [TestMethod]
    public void PluginsTxtWhenNothingIsConfigured()
    {
        CollectionAssert.AreEqual(
            twoGroups,
            PluginList.Select("", ["# mode groups", "Theme.werewolf.dll", "", "  Theme.avalon.dll  "]).ToList());
    }

    [TestMethod]
    public void NothingWithoutConfigAndPluginsTxt()
    {
        AreEqual(0, PluginList.Select("  ", null).Count);
    }
}
