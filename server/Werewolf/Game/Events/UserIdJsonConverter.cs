using System.Text.Json;
using System.Text.Json.Serialization;
using Werewolf.User;

namespace Werewolf.Game.Events;

/// <summary>
/// Reads and writes a <see cref="UserId" /> as its string form. An invalid id fails the parsing of
/// the whole event.
/// </summary>
public sealed class UserIdJsonConverter : JsonConverter<UserId>
{
    public override UserId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String
            && UserId.TryParse(reader.GetString() ?? "", out UserId? id))
            return id.Value;
        throw new JsonException("invalid user id");
    }

    public override void Write(Utf8JsonWriter writer, UserId value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString());
}
