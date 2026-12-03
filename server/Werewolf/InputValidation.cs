using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Werewolf;

/// <summary>
/// Validation of the strings clients send. Every method returns <c>null</c> if the value is valid
/// or an error text for the client otherwise. The texts follow the style of the existing
/// <c>ErrorMessage</c> texts of the websocket.
/// </summary>
public static partial class InputValidation
{
    /// <summary>
    /// Trims the name. Validate the result with <see cref="ValidateUsername" />.
    /// </summary>
    public static string NormalizeUsername(string name) => name.Trim();

    /// <summary>
    /// A user name needs 1 to <see cref="ServerLimits.UsernameMaxLength" /> characters (text
    /// elements, so an emoji counts as one) and only visible characters and single spaces: no
    /// control characters, line breaks, tabs, zero width or bidi control characters.
    /// </summary>
    public static string? ValidateUsername(string name, ServerLimits limits)
    {
        if (name.Length == 0 || string.IsNullOrWhiteSpace(name))
            return "name is empty";
        if (name.Length != name.Trim().Length)
            return "name starts or ends with a space";
        // a cheap upper bound before we count text elements
        if (name.Length > limits.UsernameMaxLength * 8
            || new StringInfo(name).LengthInTextElements > limits.UsernameMaxLength)
            return $"name is too long (max {limits.UsernameMaxLength} characters)";
        var lastSpace = false;
        foreach (var rune in name.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            switch (category)
            {
                case UnicodeCategory.Control:
                case UnicodeCategory.Format:
                case UnicodeCategory.LineSeparator:
                case UnicodeCategory.ParagraphSeparator:
                case UnicodeCategory.Surrogate:
                case UnicodeCategory.PrivateUse:
                case UnicodeCategory.OtherNotAssigned:
                    // allow the zero width joiner inside emoji sequences
                    if (rune.Value == 0x200D)
                        break;
                    return "name contains invalid characters";
                case UnicodeCategory.SpaceSeparator:
                    if (rune.Value != ' ')
                        return "name contains invalid characters";
                    if (lastSpace)
                        return "name contains multiple spaces";
                    lastSpace = true;
                    continue;
            }
            lastSpace = false;
        }
        return null;
    }

    /// <summary>
    /// The image of a user is either an avatar code (<c>@</c> + some text) or an http(s) url.
    /// </summary>
    public static string? ValidateImage(string image, ServerLimits limits)
    {
        if (image.Length == 0)
            return "image is empty";
        if (image.Length > limits.ImageMaxLength)
            return $"image is too long (max {limits.ImageMaxLength} characters)";
        if (image.StartsWith('@'))
            return image.Any(char.IsControl) ? "image contains invalid characters" : null;
        return IsHttpUrl(image) ? null : "invalid image url";
    }

    /// <summary>
    /// An empty url removes the background image, otherwise it has to be an http(s) url.
    /// </summary>
    public static string? ValidateBackgroundUrl(string url, ServerLimits limits)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;
        if (url.Length > limits.UrlMaxLength)
            return $"background image url is too long (max {limits.UrlMaxLength} characters)";
        return IsHttpUrl(url) ? null : "invalid background image url";
    }

    public static string? ValidateLanguage(string language)
        => LanguageRegex().IsMatch(language) ? null : "invalid language";

    public static string? ValidateThemeColor(string color)
        => ThemeColorRegex().IsMatch(color) ? null : "invalid theme color";

    /// <summary>
    /// The language theme of a game mode (e.g. <c>default</c>).
    /// </summary>
    public static string? ValidateThemeLang(string themeLang)
        => ThemeLangRegex().IsMatch(themeLang) ? null : "invalid theme language";

    public static string? ValidateChat(string? phase, string content, ServerLimits limits)
    {
        if (string.IsNullOrWhiteSpace(content))
            return "chat message is empty";
        if (content.Length > limits.ChatMaxLength)
            return $"chat message is too long (max {limits.ChatMaxLength} characters)";
        if (phase is not null && phase.Length > MaxIdLength)
            return "invalid chat phase";
        return null;
    }

    /// <summary>
    /// Ids of phases, roles and themes are short identifiers.
    /// </summary>
    public const int MaxIdLength = 200;

    private static bool IsHttpUrl(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    [GeneratedRegex(@"^[\w\-]{0,10}$")]
    private static partial Regex LanguageRegex();

    [GeneratedRegex(@"^#[0-9a-fA-F]{6}$")]
    private static partial Regex ThemeColorRegex();

    [GeneratedRegex(@"^[\w\-]{1,64}$")]
    private static partial Regex ThemeLangRegex();
}
