using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme;
using Werewolf.Theme.Events;
using Werewolf.User;

namespace Test.Logic.Engine;

/// <summary>
/// The labels of a character can change what its player sees of the others: an enchanted player
/// sees which other players are enchanted. When the labels change, the player must get the info
/// of every other character whose view changed, and nobody else.
/// </summary>
[TestClass]
public class ViewerInfoTest
{
    private static string[] WriteTags(GameEvent @event, GameRoom game, UserInfo user)
    {
        using var m = new MemoryStream();
        using (var writer = new Utf8JsonWriter(m))
        {
            writer.WriteStartObject();
            @event.WriteContent(writer, game, user);
            writer.WriteEndObject();
        }
        using var json = JsonDocument.Parse(m.ToArray());
        return [.. json.RootElement.GetProperty("tags").EnumerateArray().Select(x => x.GetString()!)];
    }

    [TestMethod]
    public async Task EnchantedPlayerLearnsWhoIsEnchanted()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(3)
            .InitChars<Character_Flutist>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        room.BackgroundTimers = false;
        var first = room.GetCharacter<Character_Villager>(0);
        var second = room.GetCharacter<Character_Villager>(1);
        var flutist = room.GetCharacter<Character_Flutist>(0);
        await room.StartGameAsync();
        _ = first.Labels.Add(new Label_EnchantedByFlutist(flutist));

        var events = new List<OnRoleInfoChanged>();
        room.OnEvent += (_, e) =>
        {
            if (e is OnRoleInfoChanged info)
                events.Add(info);
        };
        _ = second.Labels.Add(new Label_EnchantedByFlutist(flutist));

        var secondId = room.TryGetId(second)!.Value;
        var secondUser = room.Users[secondId].User;
        // everyone gets the new info of the second player
        AreEqual(1, events.Count(x => x.Player == second && x.Target is null));
        // only the second player gets the info of the first one, the view of the others is the
        // same as before
        var targeted = events.Where(x => x.Target is not null).ToArray();
        AreEqual(1, targeted.Length);
        AreEqual(first.Player, targeted[0].Player);
        AreEqual(secondId, targeted[0].Target);
        IsTrue(targeted[0].CanSendTo(room, secondUser));
        IsFalse(targeted[0].CanSendTo(room, room.Users[room.TryGetId(first)!.Value].User));
        CollectionAssert.Contains(WriteTags(targeted[0], room, secondUser), "EnchantedByFlutist");
    }
}
