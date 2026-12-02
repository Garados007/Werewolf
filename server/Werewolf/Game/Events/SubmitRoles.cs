using System.Text.Json;

namespace Werewolf.Game.Events;

public class SubmitRoles : ServerEvent
{
    public override string TypeName => "submit-roles";

    public Dictionary<string, List<string>> Roles { get; }
        = new Dictionary<string, List<string>>();

    protected override void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject("roles");
        foreach (var (key, values) in Roles)
        {
            writer.WriteStartArray(key);
            foreach (var value in values)
                writer.WriteStringValue(value);
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }
}
