using System.Text.Json;
using System.Text.Json.Serialization;

namespace LangConv;

public class LangIndex
{
    public Dictionary<string, string> Languages { get; set; } = [];

    public Dictionary<string, string> Icons { get; set; } = [];

    public Dictionary<string, LangMode> Modes { get; set; } = [];

    public static Task<LangIndex> Read(FileInfo file) => ReadYaml<LangIndex>(file);

    /// <summary>
    /// Read the index entry of one mode (<c>modes/&lt;group&gt;/lang/&lt;Mode&gt;/mode.yml</c>).
    /// </summary>
    public static Task<LangMode> ReadMode(FileInfo file) => ReadYaml<LangMode>(file);

    private static Task<T> ReadYaml<T>(FileInfo file)
    {
        return Task.Run(() =>
        {
            using var reader = new StreamReader(file.FullName);
            var parser = new YamlDotNet.Core.Parser(new YamlDotNet.Core.Scanner(reader, skipComments: true));
            return new YamlDotNet.Serialization.DeserializerBuilder()
                .WithNamingConvention(YamlDotNet.Serialization.NamingConventions.UnderscoredNamingConvention.Instance)
                .Build()
                .Deserialize<T>(parser);
        });
    }

    private static readonly JsonSerializerOptions options = new()
    {
        WriteIndented = true,
        Converters =
        {
            new JsonStringEnumConverter()
        },
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public async Task Write(FileInfo file)
    {
        if (!file.Directory?.Exists ?? false)
            file.Directory?.Create();
        using var stream = new FileStream(file.FullName, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
        await JsonSerializer.SerializeAsync(stream, this, options);
        await stream.FlushAsync();
        stream.SetLength(stream.Position);
    }
}

public class LangMode
{
    public Dictionary<string, string> Title { get; set; } = [];

    public Dictionary<string, LangTheme> Themes { get; set; } = [];

    /// <summary>
    /// The factions of the mode, each with the characters whose default faction it is (the role
    /// editor groups them). Taken from the info JSON of the logic, not from <c>mode.yml</c>.
    /// </summary>
    public Dictionary<string, List<string>> Factions { get; set; } = [];

    /// <summary>
    /// The number of spare cards of each role with <c>spare N;</c> (the role editor counts the
    /// cards). Taken from the info JSON of the logic.
    /// </summary>
    public Dictionary<string, int> Spares { get; set; } = [];

    /// <summary>
    /// The settings of the mode in their order, as the lobby shows them (name, type, default,
    /// restriction). Taken from the info JSON of the logic, not from <c>mode.yml</c>.
    /// </summary>
    public List<LogicTools.SettingInfo> Settings { get; set; } = [];
}

public class LangTheme
{
    public Dictionary<string, string> Title { get; set; } = [];

    public string? Default { get; set; }

    public bool Enabled { get; set; } = true;

    public List<string> IgnoreCharacter { get; set; } = [];

    /// <summary>
    /// The color of each faction (a CSS color <c>#rrggbb</c>), in the order the UI lists the
    /// factions. A theme with a <c>default</c> theme takes the colors it leaves out from there.
    /// </summary>
    public Dictionary<string, string> FactionColors { get; set; } = [];
}
