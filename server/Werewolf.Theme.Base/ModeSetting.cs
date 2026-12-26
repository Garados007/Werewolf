using System.Text.RegularExpressions;
using Werewolf.User;

namespace Werewolf.Theme;

/// <summary>The type of a <see cref="ModeSetting"/>.</summary>
public enum ModeSettingType
{
    Bool,
    Int,
    String,
    Option,
    Character,
}

/// <summary>
/// A setting of a game mode (<c>with type name = default;</c> in the mode's w5logic). The lobby
/// chooses its value before the start; it doesn't change during a game. The values are a
/// <see cref="bool"/>, a <see cref="long"/>, a <see cref="string"/> (also the id of the chosen
/// option) or, for a character setting, the <see cref="UserId"/> of the chosen player
/// (<c>null</c>: nobody).
/// </summary>
public sealed class ModeSetting
{
    public required string Name { get; init; }

    public required ModeSettingType Type { get; init; }

    /// <summary>The longest text a string setting accepts.</summary>
    public const int MaxTextLength = 1000;

    /// <summary>The value of a new lobby; <c>null</c> for a character setting.</summary>
    public object? Default { get; init; }

    /// <summary>The smallest value of an int setting.</summary>
    public long? Min { get; init; }

    /// <summary>The largest value of an int setting.</summary>
    public long? Max { get; init; }

    /// <summary>The patterns a string setting must match, each of them.</summary>
    public IReadOnlyList<string> Patterns { get; init; } = [];

    /// <summary>The ids of the options of an option setting.</summary>
    public IReadOnlyList<string> Options { get; init; } = [];

    /// <summary>
    /// Checks a value: its type and the restriction, for a character setting that the user is in
    /// <paramref name="game"/> and plays. Returns the error, <c>null</c> for a valid value.
    /// </summary>
    public string? Validate(object? value, GameRoom game)
    {
        switch (Type)
        {
            case ModeSettingType.Bool:
                return value is bool ? null : $"the setting {Name} is true or false";
            case ModeSettingType.Int:
                if (value is not long number)
                    return $"the setting {Name} is an integer";
                if (number < Min)
                    return $"the setting {Name} is at least {Min}";
                if (number > Max)
                    return $"the setting {Name} is at most {Max}";
                return null;
            case ModeSettingType.String:
                if (value is not string text)
                    return $"the setting {Name} is a text";
                if (text.Length > MaxTextLength)
                    return $"the setting {Name} is longer than {MaxTextLength} characters";
                foreach (var pattern in Patterns)
                {
                    try
                    {
                        if (!Regex.IsMatch(text, pattern, RegexOptions.None, TimeSpan.FromSeconds(1)))
                            return $"the setting {Name} doesn't match the pattern {pattern}";
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        return $"the setting {Name} took too long to check against the pattern {pattern}";
                    }
                }
                return null;
            case ModeSettingType.Option:
                return value is string option && Options.Contains(option)
                    ? null : $"the setting {Name} is one of {string.Join(", ", Options)}";
            case ModeSettingType.Character:
                if (value is null)
                    return null;
                if (value is not UserId user || !game.Users.ContainsKey(user))
                    return $"the setting {Name} names no member of the group";
                if (user == game.Leader && !game.LeaderIsPlayer)
                    return $"the setting {Name} names the leader, who doesn't play";
                return null;
            default:
                return $"the setting {Name} has an unknown type";
        }
    }
}
