using System.Linq;
using System.Threading.Tasks;
using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme;
using Werewolf.Theme.Labels;

namespace Test.Logic.Engine;

/// <summary>
/// Everything that keeps a player stores the <see cref="Player"/> handle, which reads the current
/// role instance. These tests replace a role instance by hand (as a role change does) and check
/// that the stored places reach the new instance: a place that kept the old instance fails here.
/// </summary>
[TestClass]
public class PlayerHandleTest
{
    private static async Task<(GameRoom Room, Character Amor, Character Vill1, Character Vill2, Character Wolf)> Start()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(3)
            .InitChars<Character_Amor>(1)
            .InitChars<Character_Werewolf>(1);
        var room = runner.GameRoom;
        await room.StartGameAsync();
        return (room, room.GetCharacter<Character_Amor>(0), room.GetCharacter<Character_Villager>(0),
            room.GetCharacter<Character_Villager>(1), room.GetCharacter<Character_Werewolf>(0));
    }

    /// <summary>Gives the player a new instance of the same role, like a role change does.</summary>
    private static Character Replace(GameRoom room, Character old)
    {
        var entry = room.Users[room.TryGetId(old)!.Value];
        var fresh = room.Theme!.CreateCharacter(room.Theme.GetCharacterName(old.GetType())!)!;
        entry.Character = fresh;
        return fresh;
    }

    [TestMethod]
    public async Task TheHandleIsTheSameForEveryInstanceOfAPlayer()
    {
        var (room, _, vill1, _, _) = await Start();
        Player before = vill1;
        var fresh = Replace(room, vill1);
        AreSame(before, fresh.Player);
        AreEqual(before, (Player)fresh);
        AreSame(fresh, before.Character);
        // the old instance still names its player, but the room knows only the new one
        AreSame(before, vill1.Player);
        IsNull(room.TryGetId(vill1));
        AreEqual(before.Id, room.TryGetId(fresh));
        CollectionAssert.Contains(room.AllCharacters.ToList(), fresh);
        CollectionAssert.DoesNotContain(room.AllCharacters.ToList(), vill1);
    }

    [TestMethod]
    public async Task LabelsChatsAndVotingsReachTheNewInstance()
    {
        var (room, amor, vill1, vill2, wolf) = await Start();
        IsInstanceOfType<Scene_Amor>(room.Phase?.CurrentScene);
        {
            var voting = room.ExpectVoting<Voting_AmorSelection>();
            IsNull(voting.Vote(room, amor, vill1));
            IsNull(voting.Vote(room, amor, vill2));
            IsNull(voting.Vote(room, amor, -1));
            voting.FinishVoting(room);
        }
        var chat = room.ChatRooms.Spawn("test", [vill2]);

        var fresh = Replace(room, vill2);

        // a label of another player that names the player
        var crush = vill1.Labels.GetEffects<Label_LovedCrush>().Single();
        AreSame(fresh, crush.Member_partner.Character);
        // a chat room member
        AreSame(fresh, room.ChatRooms.Members([chat]).Single().Character);
        // a vote option
        room.Continue();
        IsInstanceOfType<Scene_Werewolf>(room.Phase?.CurrentScene);
        var wolfVoting = room.ExpectVoting<Voting_Werewolf_SelectTarget>();
        var option = wolfVoting.Options.Select(x => x.option).OfType<CharacterOption>()
            .Single(x => x.Player == (Player)fresh);
        AreSame(fresh, option.Player.Character);
        // the vote for the player kills the new instance
        IsNull(wolfVoting.Vote(room, wolf, fresh));
        wolfVoting.FinishVoting(room);
        room.Continue(true);
        IsFalse(fresh.Enabled);
        fresh.ExpectLabel<ICharacterLabel, Label_Killed>();
        vill2.ExpectNoLabel<ICharacterLabel, Label_Killed>();
    }

    private static string Write(GameRoom room, Werewolf.Theme.GameEvent @event)
    {
        using var stream = new System.IO.MemoryStream();
        using (var writer = new System.Text.Json.Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            @event.WriteContent(writer, room, room.Users.Values.First().User);
            writer.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    [TestMethod]
    public async Task TheRoleInfoOfAPlayerWithoutRoleIsEmpty()
    {
        var (room, _, vill1, vill2, _) = await Start();
        // the leader can't leave
        var (left, noRole) = ((Player)vill1).Id == room.Leader ? ((Player)vill2, (Player)vill1) : ((Player)vill1, (Player)vill2);
        // the event reads the role when it is written: by then the player may have left or lost their role
        var leftEvent = new Werewolf.Theme.Events.OnRoleInfoChanged(left);
        var noRoleEvent = new Werewolf.Theme.Events.OnRoleInfoChanged(noRole);
        IsTrue(room.RemoveParticipant(room.Users[left.Id].User));
        room.Users[noRole.Id].Character = null;

        AreEqual("{\"id\":null,\"enabled\":false,\"tags\":[],\"role\":null}", Write(room, leftEvent));
        AreEqual($"{{\"id\":\"{noRole.Id}\",\"enabled\":false,\"tags\":[],\"role\":null}}", Write(room, noRoleEvent));
    }
}
