using System.Text.Json;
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
    /// A value as the lobby sends it (JSON): <c>true</c>/<c>false</c>, an integer, a string (the
    /// id of an option), a user id or <c>null</c> for a character setting. Returns the error for
    /// a JSON value of the wrong kind; <see cref="Validate"/> checks the value itself.
    /// </summary>
    public string? Read(JsonElement json, out object? value)
    {
        value = null;
        switch (Type)
        {
            case ModeSettingType.Bool when json.ValueKind is JsonValueKind.True or JsonValueKind.False:
                value = json.GetBoolean();
                return null;
            case ModeSettingType.Int when json.ValueKind == JsonValueKind.Number && json.TryGetInt64(out var number):
                value = number;
                return null;
            case ModeSettingType.String or ModeSettingType.Option when json.ValueKind == JsonValueKind.String:
                value = json.GetString();
                return null;
            case ModeSettingType.Character when json.ValueKind == JsonValueKind.Null:
                return null;
            case ModeSettingType.Character when json.ValueKind == JsonValueKind.String
                && UserId.TryParse(json.GetString()!, out var user):
                value = user.Value;
                return null;
            default:
                return $"the setting {Name} has a value of the wrong type";
        }
    }

    /// <summary>Writes the values of <paramref name="game"/> as the object <c>settings</c>: name → value.</summary>
    public static void WriteValues(Utf8JsonWriter writer, GameRoom game)
    {
        writer.WriteStartObject("settings");
        foreach (var setting in game.Theme?.GetSettings() ?? [])
        {
            if (!game.ModeSettings.TryGetValue(setting.Name, out var value))
                continue;
            switch (value)
            {
                case bool x:
                    writer.WriteBoolean(setting.Name, x);
                    break;
                case long x:
                    writer.WriteNumber(setting.Name, x);
                    break;
                case string x:
                    writer.WriteString(setting.Name, x);
                    break;
                case UserId x:
                    writer.WriteString(setting.Name, x.ToString());
                    break;
                default:
                    writer.WriteNull(setting.Name);
                    break;
            }
        }
        writer.WriteEndObject();
    }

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
