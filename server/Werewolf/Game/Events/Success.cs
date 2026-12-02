using System.Text.Json;

namespace Werewolf.Game.Events;

public class Success : ServerEvent
{
    protected override void Write(Utf8JsonWriter writer)
    {
    }
}
