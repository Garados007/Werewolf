namespace Werewolf.Theme.Labels;

public interface ICharacterLabel : ILabel
{
    /// <summary>
    /// The players who can see this label regardless of the <see
    /// cref="CanLabelBeSeen(GameRoom, Player, Player?)"/> result.
    /// </summary>
    List<Player> Visible { get; }

    string Name { get; }

    /// <summary>
    /// Checks whether a player or a guest can see this label. The game master who doesn't play
    /// sees every label; <see cref="Character.GetSeenTags"/> doesn't ask the label for them.
    /// </summary>
    /// <param name="game">The current game</param>
    /// <param name="current">The player with this label</param>
    /// <param name="viewer">The viewing player. It is null for a guest without a character, who
    /// may only see public knowledge.</param>
    bool CanLabelBeSeen(GameRoom game, Player current, Player? viewer);

    void OnAttachCharacter(GameRoom game, ICharacterLabel label, Player target);

    void OnDetachCharacter(GameRoom game, ICharacterLabel label, Player target);
}
