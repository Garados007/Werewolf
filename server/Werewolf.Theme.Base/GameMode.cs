using System.Diagnostics.CodeAnalysis;
using Werewolf.User;

namespace Werewolf.Theme;

public abstract class GameMode
{
    public string LanguageTheme { get; set; } = "default";

    public abstract Phase? GetStartPhase(GameRoom game);

    /// <summary>The win conditions of the mode in the order they are checked, each with its name.</summary>
    public abstract IEnumerable<(string Id, WinConditionCheck Check)> GetWinConditions();

    /// <summary>
    /// The mode declares factions. Then all wins come from the mode: the engine's own win "only
    /// one faction is left" (<see cref="WinCondition"/>) stays off.
    /// </summary>
    public virtual bool HasFactions => false;

    public GameRoom? Game { get; }

    public UserFactory Users { get; }

    public GameMode(GameRoom? game, UserFactory users)
        => (Game, Users) = (game, users ?? throw new ArgumentNullException(nameof(users)));

    public virtual bool CheckRoleUsage(string character, ref int count, int oldCount,
        [NotNullWhen(false)] out string? error
    )
    {
        if (count < 0)
        {
            error = "invalid number of roles (require >= 0)";
            count = oldCount;
            return false;
        }
        if (count > 500)
        {
            error = "invalid number of roles (require <= 500)";
            count = oldCount;
            return false;
        }
        error = null;
        return true;
    }

    public virtual void PostInit(GameRoom game)
    {

    }

    public abstract IEnumerable<string> GetCharacterNames();

    public abstract Character? CreateCharacter(string name);

    public abstract string? GetCharacterName(Type type);

    public abstract ReadOnlySpan<Type> GetEvents();

    public abstract bool IsEnabled();

    /// <summary>
    /// Runs the invariants of the mode (the <c>invariant</c> blocks of its w5logic) and adds the
    /// failed asserts to <paramref name="report"/>. Only the tests call this, at the stable points
    /// of a game; the server never does. Without invariants nothing is checked.
    /// </summary>
    public virtual void CheckInvariants(GameRoom game, InvariantReport report)
    {
    }
}
