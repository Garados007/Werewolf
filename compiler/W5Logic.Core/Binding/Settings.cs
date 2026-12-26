using System.Globalization;
using System.Text;
using W5Logic.Parsing;

namespace W5Logic.Binding;

/// <summary>The type of a mode setting.</summary>
internal enum SettingKind
{
    Bool,
    Int,
    String,
    Option,
    Character,
}

/// <summary>
/// A constant in a setting: a default (<c>true</c>, <c>-3</c>, <c>"text"</c>, <c>option A</c>)
/// or an item of a restriction (also a bare name: <c>option{A, B}</c>). <see cref="Value"/> is a
/// <see cref="bool"/>, a <see cref="long"/>, a <see cref="string"/> or, for <c>option A</c> and a
/// bare name, the <see cref="Identifier"/>; <c>null</c> if the expression is no constant.
/// </summary>
internal sealed record SettingConstant(object? Value, bool IsOption, Location? Location) : ISourceNode
{
    /// <summary>How the constant is written, for the messages.</summary>
    public string Display => Value switch
    {
        bool x => x ? "true" : "false",
        long x => x.ToString(CultureInfo.InvariantCulture),
        string x => $"\"{x}\"",
        Identifier x => IsOption ? $"option {x.Text}" : x.Text,
        _ => "?",
    };

    /// <summary>
    /// The text of a string literal: without the quotes and with its escapes replaced; <c>null</c>
    /// for an escape the lexer accepts but no character has (a code point beyond U+10FFFF).
    /// </summary>
    public static string? Unescape(string literal)
    {
        var text = literal.Length >= 2 ? literal[1..^1] : "";
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\\' || i + 1 >= text.Length)
            {
                result.Append(text[i]);
                continue;
            }
            var c = text[++i];
            switch (c)
            {
                case 'u':
                case 'U':
                case 'x':
                    var length = c switch
                    {
                        'u' => 4,
                        'U' => 8,
                        // \x takes 1 to 4 hex digits
                        _ => Enumerable.Range(i + 1, Math.Min(4, text.Length - i - 1)).TakeWhile(x => Uri.IsHexDigit(text[x])).Count(),
                    };
                    var code = int.Parse(text.Substring(i + 1, length), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    if (code > 0x10FFFF)
                        return null;
                    // a surrogate (`\uD83D\uDE00`) is one UTF-16 unit; two of them make a pair
                    if (code is >= 0xD800 and <= 0xDFFF)
                        result.Append((char)code);
                    else result.Append(char.ConvertFromUtf32(code));
                    i += length;
                    break;
                default:
                    result.Append(c switch
                    {
                        '0' => '\0',
                        'a' => '\a',
                        'b' => '\b',
                        'e' => '\u001b',
                        'f' => '\f',
                        'n' => '\n',
                        'r' => '\r',
                        't' => '\t',
                        'v' => '\v',
                        _ => c,
                    });
                    break;
            }
        }
        return result.ToString();
    }
}

/// <summary>
/// <c>with type{restriction} name = default;</c> in a mode, or without a type the new default of
/// an inherited setting (<see cref="IsOverride"/>).
/// </summary>
internal sealed class SettingSymbol(Identifier name, Location location, SettingSyntax syntax) : ISourceNode
{
    public Identifier Name { get; } = name;

    public Location? Location { get; } = location;

    public SettingSyntax Syntax { get; } = syntax;

    public DocComment? Doc { get; init; }

    /// <summary>The type keyword; <c>null</c> for an override.</summary>
    public Identifier? KindName { get; init; }

    public SettingKind? Kind => KindName?.Text switch
    {
        "bool" => SettingKind.Bool,
        "int" => SettingKind.Int,
        "string" => SettingKind.String,
        "option" => SettingKind.Option,
        "character" => SettingKind.Character,
        _ => null,
    };

    public bool IsOverride => KindName is null;

    /// <summary>The mode that declares the setting.</summary>
    public required Identifier Mode { get; init; }

    /// <summary>The items of <c>{...}</c>, <c>null</c> for an empty item; <c>null</c> without braces.</summary>
    public List<SettingConstant?>? Restriction { get; init; }

    /// <summary>The place of the braces, for the messages about the restriction.</summary>
    public Location? RestrictionLocation { get; init; }

    public SettingConstant? Default { get; init; }

    /// <summary>The smallest value of an <c>int</c> setting.</summary>
    public long? Min => Kind == SettingKind.Int ? Restriction?.ElementAtOrDefault(0)?.Value as long? : null;

    /// <summary>The largest value of an <c>int</c> setting.</summary>
    public long? Max => Kind == SettingKind.Int ? Restriction?.ElementAtOrDefault(1)?.Value as long? : null;

    /// <summary>The patterns of a <c>string</c> setting.</summary>
    public IEnumerable<string> Patterns
        => Kind == SettingKind.String ? Restriction?.Select(x => x?.Value).OfType<string>() ?? [] : [];

    /// <summary>The options of an <c>option</c> setting.</summary>
    public IEnumerable<Identifier> Options
        => Kind == SettingKind.Option ? Restriction?.Select(x => x?.Value).OfType<Identifier>() ?? [] : [];

    public Type ValueType => Kind switch
    {
        SettingKind.Bool => Binding.ValueType.Bool,
        SettingKind.Int => Binding.ValueType.Int,
        SettingKind.String => Binding.ValueType.String,
        SettingKind.Option => Binding.ValueType.Option,
        SettingKind.Character => Binding.ValueType.Character | Binding.ValueType.Optional,
        _ => Binding.ValueType.Void,
    };
}

/// <summary>A setting of a mode with its bases: where it is declared and its default in this mode.</summary>
internal sealed record EffectiveSetting(SettingSymbol Declaration, SettingConstant? Default, SettingSymbol DefaultSource)
{
    public string Name => Declaration.Name.Text;

    /// <summary>The types that a word after <c>with</c> always starts.</summary>
    private static readonly HashSet<string> TypeWords = new(StringComparer.Ordinal) { "bool", "int", "string" };

    /// <summary>
    /// The settings of a mode: those of its bases (a diamond counts once), its own declarations and
    /// its new defaults. Reports a setting declared twice, two bases with different defaults and
    /// a new default of a setting the mode doesn't have.
    /// </summary>
    public static List<EffectiveSetting> Merge(ModeSymbol mode, IEnumerable<ModeSymbol> bases, DiagnosticBag diagnostics)
    {
        var result = new List<EffectiveSetting>();
        int Find(string name) => result.FindIndex(x => x.Name == name);
        // two bases with different defaults: reported unless the mode sets its own
        var conflicts = new List<(string Name, string Message)>();
        foreach (var setting in bases.SelectMany(x => x.EffectiveSettings))
        {
            var index = Find(setting.Name);
            if (index < 0)
            {
                result.Add(setting);
                continue;
            }
            var known = result[index];
            if (!ReferenceEquals(known.Declaration, setting.Declaration))
                diagnostics.Error(DiagnosticCodes.Setting, mode.Name,
                    $"The mode `{mode.Name.Text}` inherits two settings `{setting.Name}`: from the modes `{known.Declaration.Mode.Text}` and `{setting.Declaration.Mode.Text}`.");
            else if (!ReferenceEquals(known.DefaultSource, setting.DefaultSource))
                conflicts.Add((setting.Name,
                    $"The mode `{mode.Name.Text}` inherits two defaults of the setting `{setting.Name}` (from the modes `{known.DefaultSource.Mode.Text}` and `{setting.DefaultSource.Mode.Text}`): give it its own with `with {setting.Name} = value;`."));
        }
        var own = new HashSet<string>(StringComparer.Ordinal);
        foreach (var setting in mode.Settings.Where(x => !x.IsOverride))
        {
            if (TypeWords.Contains(setting.Name.Text))
                diagnostics.Warning(DiagnosticCodes.Setting, setting.Name,
                    $"The setting `{setting.Name.Text}` has the name of a type: `with {setting.Name.Text} = value;` starts a new setting of that type, so no mode can change its default. Choose another name.");
            var index = Find(setting.Name.Text);
            if (!own.Add(setting.Name.Text))
                diagnostics.Error(DiagnosticCodes.Setting, setting.Name, $"The mode `{mode.Name.Text}` declares the setting `{setting.Name.Text}` twice.");
            else if (index >= 0)
                diagnostics.Error(DiagnosticCodes.Setting, setting.Name,
                    $"The mode `{mode.Name.Text}` inherits the setting `{setting.Name.Text}` from the mode `{result[index].Declaration.Mode.Text}`: write `with {setting.Name.Text} = value;` to change its default.");
            else
                result.Add(new EffectiveSetting(setting, setting.Default, setting));
        }
        var changed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var setting in mode.Settings.Where(x => x.IsOverride))
        {
            var index = Find(setting.Name.Text);
            if (index < 0)
                diagnostics.Error(DiagnosticCodes.Setting, setting.Name, $"The mode `{mode.Name.Text}` has no setting `{setting.Name.Text}` whose default it could change.");
            else if (!changed.Add(setting.Name.Text) || own.Contains(setting.Name.Text))
                diagnostics.Error(DiagnosticCodes.Setting, setting.Name, $"The mode `{mode.Name.Text}` sets the default of `{setting.Name.Text}` twice.");
            else
                result[index] = result[index] with { Default = setting.Default, DefaultSource = setting };
        }
        foreach (var (name, message) in conflicts.Where(x => !changed.Contains(x.Name)))
            diagnostics.Error(DiagnosticCodes.Setting, mode.Name, message);
        return result;
    }
}
