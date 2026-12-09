using System.Text.Json;
using System.Text.Json.Serialization;

namespace W5Logic.Cli;

/// <summary>Writes the info of a compilation as JSON (read by tools/LangConv).</summary>
public static class InfoWriter
{
    private static readonly JsonSerializerOptions options = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Converters =
        {
            new JsonStringEnumConverter(),
        },
    };

    /// <summary>UTF-8 without BOM, indented, `\n` line breaks, no final line break.</summary>
    public static byte[] Serialize(LogicTools.Info info)
        => JsonSerializer.SerializeToUtf8Bytes(info, options);
}
