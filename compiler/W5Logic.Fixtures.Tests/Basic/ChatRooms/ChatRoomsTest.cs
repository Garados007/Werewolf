using Test.Logic.Basic.ChatRooms.Mode;
using Test.Tools;
using Werewolf.Theme.Labels;

namespace Test.Logic.Basic.ChatRooms;

[TestClass]
public class ChatRoomsTest
{
    [TestMethod]
    public async Task TheLogicCreatesAndChangesChatRooms()
    {
        var runner = new Runner<Mode_Mode>()
            .InitChars<Character_User>(3);
        var game = runner.GameRoom;
        var char1 = game.GetCharacter<Character_User>(0);
        var char2 = game.GetCharacter<Character_User>(1);
        var char3 = game.GetCharacter<Character_User>(2);

        await game.StartGameAsync();
        IsInstanceOfType<Scene_Scene1>(game.Phase?.CurrentScene);
        var rooms = game.ChatRooms.All.ToArray();
        AreEqual(2, rooms.Length);
        AreEqual("dead", rooms[0].Name);
        CollectionAssert.AreEquivalent(new[] { char1, char2 }, rooms[0].Members.Select(x => x.Character).ToArray());
        IsNull(rooms[0].PinnedTo);
        AreEqual("night", rooms[1].Name);
        CollectionAssert.AreEquivalent(new[] { char1 }, rooms[1].Members.Select(x => x.Character).ToArray());
        AreSame(game.Phase?.CurrentScene, rooms[1].PinnedTo);
        char1.ExpectLabel<ICharacterLabel, Label_AddedByName>();
        char1.ExpectLabel<ICharacterLabel, Label_IdsCompare>();
        char1.ExpectLabel<ICharacterLabel, Label_MembersChanged>();

        // the pinned room ends with the scene; the second scene adds everyone to the remaining
        // room, then removes it and opens another one
        game.NextScene();
        IsInstanceOfType<Scene_Scene2>(game.Phase?.CurrentScene);
        var other = game.ChatRooms.All.Single();
        AreEqual("other", other.Name);
        CollectionAssert.AreEquivalent(new[] { char1, char2, char3 }, other.Members.Select(x => x.Character).ToArray());
    }
}
