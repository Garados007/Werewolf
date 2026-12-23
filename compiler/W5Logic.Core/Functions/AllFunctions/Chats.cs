using W5Logic.Binding;

namespace W5Logic.Functions.AllFunctions;

/// <summary>
/// The arguments of the chat functions: a room is given by its name (a text in quotes: the
/// compiler collects the names, and every name needs a text in the language files), by its id or
/// by a collection of ids; members are a character or a collection of characters. The generated
/// code passes both as collections.
/// </summary>
internal static class ChatArgs
{
    public const Binding.ValueType Rooms = Binding.ValueType.String | Binding.ValueType.ChatId | Binding.ValueType.Collection;
    public const Binding.ValueType Ids = Binding.ValueType.ChatId | Binding.ValueType.Collection;
    public const Binding.ValueType Members = Binding.ValueType.Character | Binding.ValueType.Collection;

    /// <summary>Checks that no argument has a name and that there are <paramref name="count"/>.</summary>
    public static bool CheckCount(Identifier name, Context context, List<BoundArgument> args, int count, string expected)
    {
        foreach (var arg in args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        if (args.Count == count)
            return true;
        context.Diagnostics.Error(DiagnosticCodes.Call, name, $"Expected {expected}");
        return false;
    }

    /// <summary>The argument must be the name of a room: a text in quotes.</summary>
    public static void SetName(Context context, BoundArgument arg)
    {
        arg.SetPostType(context, Binding.ValueType.String);
        if (arg.Value is null)
            return;
        if (arg.Value is not BoundString literal)
            context.Diagnostics.Error(DiagnosticCodes.Call, arg,
                "The name of a chat room must be a text in quotes: the compiler collects the names, and each needs a text in the language files.");
        else if (!IsName(Unquote(literal)))
            context.Diagnostics.Error(DiagnosticCodes.Call, arg,
                "The name of a chat room is the key of its text in the language files: it starts with a letter and has only letters, digits, `_` and `-`.");
    }

    private static string Unquote(BoundString literal)
    {
        var text = literal.Value.Text;
        return text.Length >= 2 && text[0] == '"' && text[^1] == '"' ? text[1..^1] : text;
    }

    private static bool IsLetter(char c) => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');

    private static bool IsName(string name)
        => name.Length > 0 && IsLetter(name[0])
            && name.All(x => IsLetter(x) || x is (>= '0' and <= '9') or '_' or '-');

    /// <summary>
    /// The name of the room that <paramref name="node"/> creates, if it is a call of
    /// <c>spawn_chat</c> with a valid name.
    /// </summary>
    public static string? SpawnedName(ISourceNode node)
        => node is BoundCall { Function: SpawnChat, Values: [{ Value: BoundString literal }, ..] }
            && IsName(Unquote(literal)) ? Unquote(literal) : null;

    /// <summary>The argument is a room: its name, an id or a collection of ids.</summary>
    public static void SetRooms(Context context, BoundArgument arg)
    {
        if (arg.PreType.HasFlag(Binding.ValueType.String))
            SetName(context, arg);
        else if (arg.PreType.CollectionDepth > 0)
            arg.SetPostType(context, Ids);
        else
            arg.SetPostType(context, Binding.ValueType.ChatId);
    }

    /// <summary>The argument is a character or a collection of characters.</summary>
    public static void SetMembers(Context context, BoundArgument arg)
    {
        if (arg.PreType.CollectionDepth > 0)
            arg.SetPostType(context, Members);
        else
            arg.SetPostType(context, Binding.ValueType.Character);
    }

    /// <summary>Writes the rooms of the argument as a collection of ids.</summary>
    public static void WriteRooms(Output output, BoundArgument arg)
    {
        if (arg.PostType.HasFlag(Binding.ValueType.String))
        {
            output.Write("Werewolf.Theme.Tools.FindChats(game, ");
            output.Emit(arg);
            output.Write(")");
        }
        else if (arg.PostType.CollectionDepth > 0)
            output.Emit(arg);
        else
        {
            output.Write("new Werewolf.Theme.Chats.ChatId[] { ");
            output.Emit(arg);
            output.Write(" }");
        }
    }

    /// <summary>Writes the characters of the argument as a collection.</summary>
    public static void WriteMembers(Output output, BoundArgument arg)
    {
        if (arg.PostType.CollectionDepth > 0)
            output.Emit(arg);
        else
        {
            output.Write("new Werewolf.Theme.Character[] { ");
            output.Emit(arg);
            output.Write(" }");
        }
    }
}

internal sealed class SpawnChat : ICallFunction, IEffectFunction
{
    public bool HasEffect(int argumentCount) => true;

    public string Name => "spawn_chat";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        _ = ChatArgs.CheckCount(name, context, Args, 2, "two arguments: the name and the members");
        return Binding.ValueType.ChatId | Binding.ValueType.Mutable;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count != 2)
            return;
        ChatArgs.SetName(context, Args[0]);
        ChatArgs.SetMembers(context, Args[1]);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.SpawnChat(game, ");
        output.Emit(Args[0]);
        output.Write(", ");
        ChatArgs.WriteMembers(output, Args[1]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(\"<name>\", <members>)",
            [
                ("<name>", Binding.ValueType.String),
                ("<members>", ChatArgs.Members),
            ],
            Binding.ValueType.ChatId | Binding.ValueType.Mutable,
            """
            Creates a chat room besides the chat of the scene and returns its id. `<members>` (a
            character or a collection) read and write in it, alive or dead. The game master who
            doesn't play reads and writes every room, and a dead player who may see all roles
            reads every room. A member sees only the messages from the time they joined.

            `<name>` must be a text in quotes: the client shows the text `theme.chat.<name>` of the
            language files with each message of the room. Several rooms can have the same name
            (e.g. one night room per witch). All rooms end with the game.
            """
        );
    }
}

internal sealed class RemoveChat : ICallFunction, IEffectFunction
{
    public bool HasEffect(int argumentCount) => true;

    public string Name => "remove_chat";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        _ = ChatArgs.CheckCount(name, context, Args, 1, "one argument: the room");
        return Binding.ValueType.Void | Binding.ValueType.Mutable;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count == 1)
            ChatArgs.SetRooms(context, Args[0]);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.RemoveChats(game, ");
        ChatArgs.WriteRooms(output, Args[0]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<room>)",
            [("<room>", ChatArgs.Rooms)],
            Binding.ValueType.Void | Binding.ValueType.Mutable,
            """
            Removes chat rooms: all rooms with the name `"<room>"` (a text in quotes), the room
            with the id `<room>` or every room of a collection of ids. Rooms that don't exist are
            ignored.
            """
        );
    }
}

/// <summary>The functions that add or remove members of chat rooms.</summary>
internal abstract class ChatMembersFunction : ICallFunction, IEffectFunction
{
    public bool HasEffect(int argumentCount) => true;

    public abstract string Name { get; }

    protected abstract string Tool { get; }

    protected abstract string Doc { get; }

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        _ = ChatArgs.CheckCount(name, context, Args, 2, "two arguments: the room and the characters");
        return ChatArgs.Ids | Binding.ValueType.Mutable;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count != 2)
            return;
        ChatArgs.SetRooms(context, Args[0]);
        ChatArgs.SetMembers(context, Args[1]);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write($"Werewolf.Theme.Tools.{Tool}(game, ");
        ChatArgs.WriteRooms(output, Args[0]);
        output.Write(", ");
        ChatArgs.WriteMembers(output, Args[1]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<room>, <characters>)",
            [
                ("<room>", ChatArgs.Rooms),
                ("<characters>", ChatArgs.Members),
            ],
            ChatArgs.Ids | Binding.ValueType.Mutable,
            Doc
        );
    }
}

internal sealed class AddToChat : ChatMembersFunction
{
    public override string Name => "add_to_chat";

    protected override string Tool => "AddToChats";

    protected override string Doc =>
        """
        Adds `<characters>` (a character or a collection) to chat rooms: all rooms with the name
        `"<room>"` (a text in quotes), the room with the id `<room>` or every room of a collection
        of ids. Returns the ids of these rooms. A new member sees only the messages from now on;
        characters who are already members stay members.
        """;
}

internal sealed class RemoveFromChat : ChatMembersFunction
{
    public override string Name => "remove_from_chat";

    protected override string Tool => "RemoveFromChats";

    protected override string Doc =>
        """
        Removes `<characters>` (a character or a collection) from chat rooms: all rooms with the
        name `"<room>"` (a text in quotes), the room with the id `<room>` or every room of a
        collection of ids. Returns the ids of these rooms. Characters who aren't members are
        ignored.
        """;
}

internal sealed class PinChatToCurrentScene : ICallFunction, IEffectFunction
{
    public bool HasEffect(int argumentCount) => true;

    public string Name => "pin_chat_to_current_scene";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        _ = ChatArgs.CheckCount(name, context, Args, 1, "one argument: the room");
        return ChatArgs.Ids | Binding.ValueType.Mutable;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count == 1)
            ChatArgs.SetRooms(context, Args[0]);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.PinChats(game, ");
        ChatArgs.WriteRooms(output, Args[0]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<room>)",
            [("<room>", ChatArgs.Rooms)],
            ChatArgs.Ids | Binding.ValueType.Mutable,
            """
            Pins chat rooms to the current scene: they are removed when the game leaves the scene.
            `<room>` is the name of rooms (a text in quotes), an id or a collection of ids. Returns
            the ids of these rooms. Outside of a scene it does nothing.
            """
        );
    }
}

internal sealed class GetChatMembers : ICallFunction
{
    public string Name => "get_chat_members";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        _ = ChatArgs.CheckCount(name, context, Args, 1, "one argument: the room");
        return ChatArgs.Members;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count == 1)
            ChatArgs.SetRooms(context, Args[0]);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write("Werewolf.Theme.Tools.GetChatMembers(game, ");
        ChatArgs.WriteRooms(output, Args[0]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<room>)",
            [("<room>", ChatArgs.Rooms)],
            ChatArgs.Members,
            """
            The members of chat rooms, each character once: of all rooms with the name `"<room>"`
            (a text in quotes), of the room with the id `<room>` or of every room of a collection
            of ids.
            """
        );
    }
}

internal sealed class GetChats : ICallFunction
{
    public string Name => "get_chats";

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        if (Args.Count > 1)
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Expected no argument or the name of the rooms");
        return ChatArgs.Ids;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count == 1)
            ChatArgs.SetName(context, Args[0]);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count == 0)
        {
            output.Write("Werewolf.Theme.Tools.GetChats(game)");
            return;
        }
        output.Write("Werewolf.Theme.Tools.FindChats(game, ");
        output.Emit(Args[0]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}([\"<name>\"])",
            [("<name>", Binding.ValueType.String)],
            ChatArgs.Ids,
            """
            The ids of the chat rooms with the name `"<name>"` (a text in quotes), ordered by
            their creation. Without a name: the ids of all chat rooms.
            """
        );
    }
}
