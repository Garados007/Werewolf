using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme;
using Werewolf.User;

namespace Test.Logic.Modes.Werewolf;

/// <summary>
/// Which labels the server shows: the game master who doesn't play sees every label, also the
/// ones that no player sees. A dead player sees the same when the lobby lets dead players see all
/// roles. A guest (a user without a character) sees only the public labels.
/// </summary>
[TestClass]
public class HiddenLabelTest
{
    private static List<string> Tags(GameRoom room, UserInfo user, Character target)
        => [.. Character.GetSeenTags(room, user, room.TryGetRole(user.Id), target)];

    private static UserInfo UserOf(GameRoom room, Character character)
        => room.Users[room.TryGetId(character)!.Value].User;

    [TestMethod]
    public void TheGameMasterWhoDoesNotPlaySeesEveryLabel()
    {
        var runner = new Runner<Mode_BasicWerewolf>().DefaultConfig();
        runner.GameRoom.LeaderIsPlayer = false;
        var room = runner
            .InitChars<Character_Villager>(2)
            .InitChars<Character_ScapeGoat>(1)
            .InitChars<Character_Witch>(1)
            .InitChars<Character_Werewolf>(1)
            .GameRoom;
        var vill = room.GetCharacter<Character_Villager>(0);
        var other = room.GetCharacter<Character_Villager>(1);
        var scapeGoat = room.GetCharacter<Character_ScapeGoat>(0);
        var witch = room.GetCharacter<Character_Witch>(0);
        var wolf = room.GetCharacter<Character_Werewolf>(0);
        var gm = room.Users[room.Leader].User;
        IsNull(room.TryGetRole(gm.Id));

        // the victim of the werewolves: the werewolves and the witch see it
        _ = vill.Labels.Add(new Label_WerewolfSelectedTarget());
        const string selected = "WerewolfSelectedTarget";
        Contains(selected, Tags(room, gm, vill));
        Contains(selected, Tags(room, UserOf(room, wolf), vill));
        Contains(selected, Tags(room, UserOf(room, witch), vill));
        DoesNotContain(selected, Tags(room, UserOf(room, other), vill));

        // the victim of the village, the scapegoat who died for a tie and the unused potions of
        // the witch (only the witch sees them): no other player sees them
        _ = other.Labels.Add(new Label_DailyVictim());
        _ = scapeGoat.Labels.Add(new Label_ScapeGoatWasKilledByVillage());
        _ = witch.Labels.Add(new Label_HasHealPotion());
        foreach (var (host, name) in new (Character, string)[]
            {
                (other, "DailyVictim"),
                (scapeGoat, "ScapeGoatWasKilledByVillage"),
                (witch, "HasHealPotion"),
            })
        {
            Contains(name, Tags(room, gm, host));
            DoesNotContain(name, Tags(room, UserOf(room, wolf), host), name);
        }
    }

    [TestMethod]
    [DataRow(false, DisplayName = "dead players can't see all roles")]
    [DataRow(true, DisplayName = "dead players can see all roles")]
    public void ADeadPlayerSeesEveryLabelWhenTheLobbyAllowsIt(bool deadCanSeeAllRoles)
    {
        var room = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(2)
            .InitChars<Character_Witch>(1)
            .InitChars<Character_Werewolf>(1)
            .GameRoom;
        room.DeadCanSeeAllRoles = deadCanSeeAllRoles;
        var dead = room.GetCharacter<Character_Villager>(0);
        var witch = room.GetCharacter<Character_Witch>(0);
        _ = witch.Labels.Add(new Label_HasHealPotion());
        _ = witch.Labels.Add(new Label_HasDeathPotion());
        dead.Enabled = false;

        var tags = Tags(room, UserOf(room, dead), witch);
        AreEqual(deadCanSeeAllRoles, tags.Contains("HasHealPotion"));
        AreEqual(deadCanSeeAllRoles, tags.Contains("HasDeathPotion"));
    }

    [TestMethod]
    public void AGuestSeesOnlyThePublicLabels()
    {
        var runner = new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(1)
            .InitChars<Character_OldMan>(1)
            .InitChars<Character_Witch>(1)
            .InitChars<Character_Flutist>(1)
            .InitChars<Character_Werewolf>(1);
        // e.g. joined during the game, or a player who opened the game a second time as a guest
        var guest = runner.AddUser();
        var room = runner.GameRoom;
        IsNull(room.TryGetRole(guest.Id));
        var vill = room.GetCharacter<Character_Villager>(0);
        var oldMan = room.GetCharacter<Character_OldMan>(0);
        var witch = room.GetCharacter<Character_Witch>(0);
        var flutist = room.GetCharacter<Character_Flutist>(0);

        // public: everyone knows that the village killed the old man
        _ = oldMan.Labels.Add(new Label_OldManKilledByVillage());
        Contains("OldManKilledByVillage", Tags(room, guest, oldMan));

        // secret: the guest sees none of them
        _ = oldMan.Labels.Add(new Label_OldManAdditionalLive());
        _ = witch.Labels.Add(new Label_HasHealPotion());
        _ = vill.Labels.Add(new Label_WerewolfSelectedTarget());
        _ = vill.Labels.Add(new Label_HealPotionTarget(witch));
        _ = vill.Labels.Add(new Label_EnchantedByFlutist(flutist));
        _ = vill.Labels.Add(new Label_DailyVictim());
        foreach (var (host, name) in new (Character, string)[]
            {
                (oldMan, "OldManAdditionalLive"),
                (witch, "HasHealPotion"),
                (vill, "WerewolfSelectedTarget"),
                (vill, "HealPotionTarget"),
                (vill, "EnchantedByFlutist"),
                (vill, "DailyVictim"),
            })
            DoesNotContain(name, Tags(room, guest, host), name);
    }
}
