using W5Logic.Binding;

namespace W5Logic.Functions.Globals;

internal sealed class EnabledCharacter : IGlobal
{
    public string Name => "@character";

    public Binding.Type GetPreType(Identifier name, Context context)
    {
        return Binding.ValueType.Character | Binding.ValueType.Collection;
    }

    public void Write(Output output)
    {
        output.Write("game.EnabledCharacters");
    }

    public void WriteGlobalDoc(Output output)
    {
        Registry.WriteGlobalDoc(
            output,
            Name,
            Binding.ValueType.Character | Binding.ValueType.Collection,
            """
            The full collection of all character that are enabled at the current moment.
            """
        );
    }
}

internal sealed class AllCharacter : IGlobal
{
    public string Name => "@all_character";

    public Binding.Type GetPreType(Identifier name, Context context)
    {
        return Binding.ValueType.Character | Binding.ValueType.Collection;
    }

    public void Write(Output output)
    {
        output.Write("game.AllCharacters");
    }

    public void WriteGlobalDoc(Output output)
    {
        Registry.WriteGlobalDoc(
            output,
            Name,
            Binding.ValueType.Character | Binding.ValueType.Collection,
            """
            The full collection of all characters.
            """
        );
    }
}

internal sealed class Voting : IGlobal
{
    public string Name => "@voting";

    public Binding.Type GetPreType(Identifier name, Context context)
    {
        return Binding.ValueType.Voting | Binding.ValueType.Collection;
    }

    public void Write(Output output)
    {
        output.Write("game.Votings");
    }

    public void WriteGlobalDoc(Output output)
    {
        Registry.WriteGlobalDoc(
            output,
            Name,
            Binding.ValueType.Voting | Binding.ValueType.Collection,
            """
            The full collection of all currently existing votings.
            """
        );
    }
}

internal sealed class Event : IGlobal
{
    public string Name => "@event";

    public Binding.Type GetPreType(Identifier name, Context context)
    {
        return Binding.ValueType.Event | Binding.ValueType.Collection;
    }

    public void Write(Output output)
    {
        output.Write("game.Events");
    }

    public void WriteGlobalDoc(Output output)
    {
        Registry.WriteGlobalDoc(
            output,
            Name,
            Binding.ValueType.Event | Binding.ValueType.Collection,
            """
            The full collection of all currently existing events.
            """
        );
    }
}

internal sealed class Sequence : IGlobal
{
    public string Name => "@sequence";

    public Binding.Type GetPreType(Identifier name, Context context)
    {
        return Binding.ValueType.Sequence | Binding.ValueType.Collection;
    }

    public void Write(Output output)
    {
        output.Write("game.Sequences");
    }

    public void WriteGlobalDoc(Output output)
    {
        Registry.WriteGlobalDoc(
            output,
            Name,
            Binding.ValueType.Sequence | Binding.ValueType.Collection,
            """
            The full collection of all currently existing sequences.
            """
        );
    }
}
