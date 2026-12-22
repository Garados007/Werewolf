using Test.Tools;
using Theme.werewolf;
using Theme.werewolf.BasicWerewolf;
using Werewolf.Theme;
using Werewolf.Theme.Labels;

namespace Test.Logic.Modes.Werewolf;

/// <summary>
/// Players with the same role act independently: the labels of one witch or flutist are not
/// visible to another one of the same role.
/// </summary>
[TestClass]
public class SecretLabelTest
{
    private static Runner<Mode_BasicWerewolf> Setup()
        => new Runner<Mode_BasicWerewolf>()
            .DefaultConfig()
            .InitChars<Character_Villager>(3)
            .InitChars<Character_Witch>(2)
            .InitChars<Character_Flutist>(2)
            .InitChars<Character_Werewolf>(1);

    private static bool Sees(GameRoom room, Character host, ICharacterLabel label, Character? viewer)
        => label.CanLabelBeSeen(room, host, viewer);

    [TestMethod]
    public void OnlyTheWitchWhoUsedThePotionSeesItsTarget()
    {
        var room = Setup().GameRoom;
        var vill = room.GetCharacter<Character_Villager>(0);
        var witch1 = room.GetCharacter<Character_Witch>(0);
        var witch2 = room.GetCharacter<Character_Witch>(1);

        ICharacterLabel[] labels =
        [
            vill.Labels.Add(new Label_HealPotionTarget(witch1)),
            vill.Labels.Add(new Label_WitchSelectedTarget(witch1)),
        ];
        foreach (var label in labels)
        {
            IsTrue(Sees(room, vill, label, witch1), label.GetType().Name);
            IsFalse(Sees(room, vill, label, witch2), label.GetType().Name);
            IsFalse(Sees(room, vill, label, vill), label.GetType().Name);
            IsFalse(Sees(room, vill, label, null), label.GetType().Name);
        }
    }

    [TestMethod]
    public void EnchantedPlayersOnlySeeTheEnchantmentsOfTheirFlutist()
    {
        var room = Setup().GameRoom;
        var vill1 = room.GetCharacter<Character_Villager>(0);
        var vill2 = room.GetCharacter<Character_Villager>(1);
        var vill3 = room.GetCharacter<Character_Villager>(2);
        var flutist1 = room.GetCharacter<Character_Flutist>(0);
        var flutist2 = room.GetCharacter<Character_Flutist>(1);

        // flutist 1 enchanted villager 1 and 2, flutist 2 enchanted villager 3
        var label1 = vill1.Labels.Add(new Label_EnchantedByFlutist(flutist1));
        _ = vill2.Labels.Add(new Label_EnchantedByFlutist(flutist1));
        var label3 = vill3.Labels.Add(new Label_EnchantedByFlutist(flutist2));

        IsTrue(Sees(room, vill1, label1, flutist1));
        IsTrue(Sees(room, vill1, label1, vill1));
        IsTrue(Sees(room, vill1, label1, vill2));
        IsFalse(Sees(room, vill1, label1, vill3));
        IsFalse(Sees(room, vill1, label1, flutist2));
        IsFalse(Sees(room, vill1, label1, null));

        IsTrue(Sees(room, vill3, label3, flutist2));
        IsTrue(Sees(room, vill3, label3, vill3));
        IsFalse(Sees(room, vill3, label3, vill1));
        IsFalse(Sees(room, vill3, label3, flutist1));
    }
}
