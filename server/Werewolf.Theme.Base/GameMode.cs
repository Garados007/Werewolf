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

    /// <summary>The settings of the mode in the order of its w5logic, each with its default.</summary>
    public virtual IReadOnlyList<ModeSetting> GetSettings() => [];

    /// <summary>The value of every setting in a new lobby.</summary>
    public Dictionary<string, object?> DefaultSettings()
        => GetSettings().ToDictionary(x => x.Name, x => x.Default);

    /// <summary>
    /// The errors of <paramref name="values"/>: a setting without a value, a value that doesn't fit
    /// its setting, a name the mode has no setting for. Empty if the values are valid.
    /// </summary>
    public IEnumerable<string> ValidateSettings(IReadOnlyDictionary<string, object?> values, GameRoom game)
    {
        var settings = GetSettings();
        foreach (var setting in settings)
        {
            if (!values.TryGetValue(setting.Name, out var value))
                yield return $"the setting {setting.Name} has no value";
            else if (setting.Validate(value, game) is { } error)
                yield return error;
        }
        foreach (var name in values.Keys)
            if (!settings.Any(x => x.Name == name))
                yield return $"unknown setting {name}";
    }

    /// <summary>
    /// Reads new values of settings as the lobby sends them (name → JSON value) and validates
    /// each. Returns the first error; <paramref name="values"/> has the values when there is none.
    /// </summary>
    public string? ReadSettings(IReadOnlyDictionary<string, System.Text.Json.JsonElement> json, GameRoom game,
        out List<KeyValuePair<string, object?>> values)
    {
        values = [];
        var settings = GetSettings();
        foreach (var (name, element) in json)
        {
            if (settings.FirstOrDefault(x => x.Name == name) is not { } setting)
                return $"unknown setting {name}";
            if ((setting.Read(element, out var value) ?? setting.Validate(value, game)) is { } error)
                return error;
            values.Add(new(name, value));
        }
        return null;
    }

    public virtual void PostInit(GameRoom game)
    {

    }

    public abstract IEnumerable<string> GetCharacterNames();

    public abstract Character? CreateCharacter(string name);

    /// <summary>
    /// The number of spare cards the role <paramref name="character"/> brings to the deck
    /// (<c>spare N;</c>); 0 for a role without.
    /// </summary>
    public virtual int GetSpareCount(string character) => 0;

    /// <summary>
    /// Whether each game starts with the win conditions locked (<see cref="GameRoom.WinLocked"/>):
    /// the logic of the mode calls <c>unlock_win()</c> somewhere.
    /// </summary>
    public virtual bool LocksWin => false;

    /// <summary>
    /// The default faction of the role <paramref name="role"/> (its <c>faction X;</c>), e.g. of a
    /// spare card; <c>null</c> without one.
    /// </summary>
    public virtual Faction? GetDefaultFaction(Type role) => null;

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
