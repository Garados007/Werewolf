using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using LogicTools;

namespace LangConv.Validation;

internal sealed partial class LanguageValidateModeSettings : IValidator
{
    public void Check(Data data)
    {
        foreach (var (modeName, mode) in data.LangIndex.Modes)
        {
            if (!GetInfo(data, modeName, out var info))
                continue;
            foreach (var (themeName, theme) in mode.Themes)
            {
                if (!theme.Enabled)
                    continue;
                foreach (var ignore in theme.IgnoreCharacter)
                    if (!info.Characters.Contains(ignore))
                        Log.Error(this, $"Character `{ignore}` not defined that was listed in the ignore list of `{modeName}`:`{themeName}`");
                CheckFactionColors(modeName, themeName, theme, info);
                if (theme.Default is null)
                    continue;
                if (!mode.Themes.TryGetValue(theme.Default, out var defaultTheme))
                {
                    Log.Error(this, $"Theme `{theme.Default}` not found that was defined as default for `{modeName}`:`{themeName}`");
                    continue;
                }
                if (!defaultTheme.Enabled)
                {
                    Log.Error(this, $"The default theme of `{modeName}`:`{themeName}` is disabled.");
                    continue;
                }
                foreach (var ignore in defaultTheme.IgnoreCharacter)
                    if (!theme.IgnoreCharacter.Contains(ignore))
                        Log.Error(this, $"Default theme ignore character `{ignore}` but `{modeName}`:`{themeName}` doesn't.");
                var used = new List<string> { themeName };
                string? check = theme.Default;
                while (check is not null)
                {
                    if (used.Contains(check))
                    {
                        Log.Error(this, $"The theme dependency has a circle {string.Join(" -> ", used)} -> {check} in {modeName}");
                        break;
                    }
                    if (!mode.Themes.TryGetValue(check, out defaultTheme) || !defaultTheme.Enabled)
                        break;
                    used.Add(check);
                    check = defaultTheme.Default;
                }
            }
        }
    }

    /// <summary>
    /// The faction colors name factions of the mode and are CSS colors <c>#rrggbb</c>. A theme
    /// without a default theme colors every faction; the others take the missing ones from their
    /// default theme.
    /// </summary>
    private void CheckFactionColors(string modeName, string themeName, LangTheme theme, ModeInfo info)
    {
        foreach (var (faction, color) in theme.FactionColors)
        {
            if (!info.Factions.ContainsKey(faction))
                Log.Error(this, $"Faction `{faction}` not defined that was given a color in `{modeName}`:`{themeName}`");
            if (!CssColor().IsMatch(color))
                Log.Error(this, $"The color `{color}` of faction `{faction}` in `{modeName}`:`{themeName}` is not a CSS color #rrggbb");
        }
        if (theme.Default is not null)
            return;
        foreach (var faction in info.Factions.Keys.Where(x => !theme.FactionColors.ContainsKey(x)))
            Log.Error(this, $"Faction `{faction}` has no color in `{modeName}`:`{themeName}` (faction_colors)");
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex CssColor();

    private static bool GetInfo(Data data, string name, [NotNullWhen(true)] out ModeInfo? info)
    {
        foreach (var (packageName, package) in data.Infos)
        {
            foreach (var mode in package.Modes)
            {
                var fullName = data.Config.ModePackagePattern
                    .Replace("{package}", packageName)
                    .Replace("{mode}", mode);
                if (fullName == name)
                {
                    info = package.ForMode(mode);
                    return true;
                }
            }
        }
        info = null;
        return false;
    }
}
