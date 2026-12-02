using System.Text.Json;

namespace Werewolf.Game.Events;

/// <summary>
/// A tagged event that only the server sends. Wire format:
/// <c>{"$type": TypeName, "$tag": Tag, ...Write()}</c>.
/// </summary>
public abstract class ServerEvent : TaggedEvent, IRawJsonEvent
{
    public void WriteJson(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString("$type", TypeName);
        writer.WriteString("$tag", Tag);
        Write(writer);
        writer.WriteEndObject();
    }

    protected abstract void Write(Utf8JsonWriter writer);
}
