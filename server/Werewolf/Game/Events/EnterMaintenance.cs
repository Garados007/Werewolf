using System.Text.Json;
using MaxLib.WebServer.WebSocket;

namespace Werewolf.Game.Events;

public class EnterMaintenance : EventBase, IRawJsonEvent
{
    public DateTime ForcedShutdown { get; set; }

    public string? Reason { get; set; }

    public void WriteJson(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString("$type", TypeName);
        writer.WriteString("reason", Reason);
        writer.WriteString("forced-shutdown", ForcedShutdown);
        writer.WriteEndObject();
    }
}
