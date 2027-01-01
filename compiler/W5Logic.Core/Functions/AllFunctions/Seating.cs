using W5Logic.Binding;

namespace W5Logic.Functions.AllFunctions;

/// <summary>
/// <c>left_of</c>, <c>right_of</c> and <c>neighbours</c>: the nearest enabled characters next to a
/// character in the seating order of the game.
/// </summary>
internal abstract class SeatFunction : ICallFunction
{
    public abstract string Name { get; }

    /// <summary>The method of <c>Werewolf.Theme.Tools</c> that computes the result.</summary>
    protected abstract string Method { get; }

    protected abstract Binding.Type Result { get; }

    protected abstract string Doc { get; }

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        foreach (var arg in Args)
            if (arg.Name is not null)
                context.Diagnostics.Error(DiagnosticCodes.Call, arg.Name, $"Argument is not allowed to have a name");
        if (Args.Count != 1)
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "Expected one argument: the character");
        return Result;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
        if (Args.Count == 1)
            Args[0].SetPostType(context, Binding.ValueType.Character);
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        output.Write($"Werewolf.Theme.Tools.{Method}(game, ");
        output.Emit(Args[0]);
        output.Write(")");
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<character>)",
            [("<character>", Binding.ValueType.Character)],
            Result,
            Doc
        );
    }
}

internal sealed class LeftOf : SeatFunction
{
    public override string Name => "left_of";

    protected override string Method => "LeftOf";

    protected override Binding.Type Result => Binding.ValueType.Character | Binding.ValueType.Optional;

    protected override string Doc =>
        """
        The nearest enabled character on the left of `<character>`. The players sit in a circle
        in the seating order of the game (the order of the player list at the start); left is the
        seat before, and the left neighbour of the first seat is the last one. Disabled
        characters are skipped; `<character>` itself may be disabled. Empty if no other
        character is enabled or `<character>` has no seat (outside a game).

        ```
        if let $wolf = left_of(@this) { ... }
        ```
        """;
}

internal sealed class RightOf : SeatFunction
{
    public override string Name => "right_of";

    protected override string Method => "RightOf";

    protected override Binding.Type Result => Binding.ValueType.Character | Binding.ValueType.Optional;

    protected override string Doc =>
        """
        The nearest enabled character on the right of `<character>` (the seat after; after the
        last seat comes the first one). Disabled characters are skipped; `<character>` itself
        may be disabled. Empty if no other character is enabled or `<character>` has no seat.

        ```
        if let $right = right_of(@this) { add($right, label Growl); }
        ```
        """;
}

internal sealed class Neighbours : SeatFunction
{
    public override string Name => "neighbours";

    protected override string Method => "Neighbours";

    protected override Binding.Type Result => Binding.ValueType.Character | Binding.ValueType.Collection;

    protected override string Doc =>
        """
        The nearest enabled characters on both sides of `<character>` (`left_of` and
        `right_of`): two characters, one if both sides are the same, none if no other character
        is enabled or `<character>` has no seat.

        ```
        any(neighbours(@this) | has_faction(faction Wolves))
        ```
        """;
}
