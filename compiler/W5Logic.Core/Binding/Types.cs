namespace W5Logic.Binding;

internal record struct Type(
    ValueType Flag,
    uint CollectionDepth = 0
)
{
    public static implicit operator Type(ValueType type)
    {
        return new Type(type, type.HasFlag(ValueType.Collection) ? 1u : 0);
    }

    public static Type operator |(Type left, Type right)
    {
        return new Type(left.Flag | right.Flag, Math.Max(left.CollectionDepth, right.CollectionDepth));
    }

    public static Type operator &(Type left, Type right)
    {
        return new Type(left.Flag & right.Flag, Math.Min(left.CollectionDepth, right.CollectionDepth));
    }

    public readonly Type EnforceCollection(uint level = 1u)
    {
        return new Type(Flag | ValueType.Collection, Math.Max(level, CollectionDepth));
    }

    public readonly Type AddCollection()
    {
        return new Type(Flag | ValueType.Collection, CollectionDepth + 1);
    }

    public readonly Type RemoveCollection()
    {
        return CollectionDepth <= 1 ? Flag & ~ValueType.Collection :
            new Type(Flag, CollectionDepth - 1);
    }

    public readonly Type MakeOptional()
    {
        return new Type(Flag | ValueType.Optional, CollectionDepth);
    }

    public readonly Type RemoveOptional()
    {
        return new Type(Flag & (~ValueType.Optional), CollectionDepth);
    }

    public readonly bool HasFlag(ValueType flag)
    => Flag.HasFlag(flag);

    public readonly Type Remove(ValueType flag)
    => new(Flag & (~flag), flag.HasFlag(ValueType.Collection) ? 0 : CollectionDepth);

    public readonly void WriteDoc(Output output)
    {
        var raw = Flag & ~(ValueType.Collection | ValueType.Optional | ValueType.Mutable);
        if (Flag.HasFlag(ValueType.Mutable))
            output.Write("**mut** ");
        if (Flag.HasFlag(ValueType.Optional))
            output.Write("Maybe ");
        if (raw != Flag)
            output.Write("{ ");
        if (raw == ValueType.None)
            output.Write("Any");
        else
        {
            bool first = true;
            for (int i = 0; i < 64; i++)
            {
                var flag = raw & (ValueType)(1ul << i);
                if (flag != ValueType.None && Enum.IsDefined(typeof(ValueType), flag))
                {
                    if (first)
                        first = false;
                    else output.Write(", ");
                    output.Write($"{flag}");
                }
            }
        }
        if (raw != Flag)
            output.Write(" }");
        if (CollectionDepth > 0)
            output.Write($" \\[{CollectionDepth}]");
    }
}

[Flags]
internal enum ValueType : ulong
{
    // General types

    None = 0x00,
    Bool = 0x01,
    Int = 0x02,
    String = 0x04,

    // special types

    ExplicitTypeInfo = 0x10,
    Mutable = 0x20,
    Collection = 0x40,
    Void = 0x80,

    // Global types

    Mode = 0x0100,
    Phase = 0x0200,
    Scene = 0x0400,
    Label = 0x0800,
    Character = 0x1000,
    Voting = 0x2000,
    Option = 0x4000,
    Win = 0x8000,
    Sequence = 0x1_0000,
    Event = 0x2_0000,
    // The id of a chat room (in VALUE_TYPES).
    ChatId = 0x4_0000,
    // The faction of a character (`faction Name`, in VALUE_TYPES). A faction has no subtypes, so
    // the reference `faction Name` is the value itself.
    Faction = 0x8_0000,

    // Global type info

    ModeType = 0x10_0000,
    PhaseType = 0x20_0000,
    SceneType = 0x40_0000,
    LabelType = 0x80_0000,
    CharacterType = 0x100_0000,
    VotingType = 0x200_0000,
    OptionType = 0x400_0000,
    WinType = 0x800_0000,
    SequenceType = 0x1000_0000,
    EventType = 0x2000_0000,

    // Target

    TargetPhase = 0x1_0000_0000,
    TargetScene = 0x2_0000_0000,
    TargetVoting = 0x4_0000_0000,
    TargetCharacter = 0x8_0000_0000,
    TargetMode = 0x10_0000_0000,

    // special types 2

    Optional = 0x100_0000_0000,
    LabelNoWith = 0x200_0000_0000,

    // Shortcuts

    GENERAL = 0x07,
    SPECIAL = 0x300_0000_00f0,
    GLOBAL_TYPES = 0x3_ff00,
    GLOBAL_TYPE_INFO = 0x3ff0_0000,
    // Values that are no elements: they carry no labels and have no type info, so the functions
    // that take any element (`has`, `get_with`, …) don't take them, and a value only compares
    // with another value of the same type.
    VALUE_TYPES = ChatId | Faction,
    LABEL_TARGET = 0x1f_0000_0000,
}

internal enum NameType : byte
{
    Mode,
    Character,
    Win,
    Phase,
    Scene,
    Voting,
    Sequence,
    Event,
    Option,
    Label,
    Faction,
}

internal static class TypeHelper
{
    /// <summary>The targets of a label (several flags) as value type flags.</summary>
    public static ValueType ToType(this LogicTools.LabelTarget target)
    {
        var result = ValueType.None;
        if (target.HasFlag(LogicTools.LabelTarget.Character))
            result |= ValueType.TargetCharacter;
        if (target.HasFlag(LogicTools.LabelTarget.Phase))
            result |= ValueType.TargetPhase;
        if (target.HasFlag(LogicTools.LabelTarget.Scene))
            result |= ValueType.TargetScene;
        if (target.HasFlag(LogicTools.LabelTarget.Voting))
            result |= ValueType.TargetVoting;
        if (target.HasFlag(LogicTools.LabelTarget.Mode))
            result |= ValueType.TargetMode;
        return result;
    }

    public static ValueType GetLabelMaskFromValueType(this ValueType type)
    {
        var result = ValueType.None;
        if (type.HasFlag(ValueType.Character))
            result |= ValueType.TargetCharacter;
        if (type.HasFlag(ValueType.Phase))
            result |= ValueType.TargetPhase;
        if (type.HasFlag(ValueType.Scene))
            result |= ValueType.TargetScene;
        if (type.HasFlag(ValueType.Voting))
            result |= ValueType.TargetVoting;
        return result;
    }

    private static int PopCount(ulong value)
    {
        var count = 0;
        for (; value != 0; value &= value - 1)
            count++;
        return count;
    }

    public static void CheckIfOnlyOneSet(DiagnosticBag diagnostics, ISourceNode source, ValueType type, ValueType expected)
    {
        bool isCol = expected.HasFlag(ValueType.Collection);
        type &= expected & ~ValueType.Collection;
        if (PopCount((ulong)type) > 2)
        {
            diagnostics.Error(DiagnosticCodes.Type, source, $"The {(isCol ? "collection" : "statement")} is expected to return only one type but it does {type}");
        }
    }

    public static void Check(DiagnosticBag diagnostics, ISourceNode source, Type preType, Type expected)
    {

        // check mutable state; not in an inlined template: another call may use the value
        if (expected.HasFlag(ValueType.Mutable) && !preType.HasFlag(ValueType.Mutable) && source.Location?.Trace is null)
        {
            diagnostics.Warning(DiagnosticCodes.Unused, source, $"This element doesn't modify any value or state and could be safely removed. (returned: {preType}, expected: {expected})");
        }
        if (preType.Flag == ValueType.Collection && expected.HasFlag(ValueType.Collection))
        {
            // used for empty collections
            return;
        }
        if (!expected.HasFlag(ValueType.Void) && preType.HasFlag(ValueType.Void))
        {
            diagnostics.Error(DiagnosticCodes.Type, source, $"This element created a void value but a non void value was expected. Check the return type of this statement. (returned: {preType}, expected: {expected})");
        }
        // check optional state; a statement drops its value, also an optional one (e.g. an `if`
        // without `else`); an `if` without `else` reports a missing `else` itself
        if (!expected.HasFlag(ValueType.Optional) && preType.HasFlag(ValueType.Optional)
            && !expected.HasFlag(ValueType.Void)
            && source is not (BoundIf { Fail: null } or BoundIfLet { Fail: null }))
        {
            diagnostics.Error(DiagnosticCodes.Type, source, $"Using an optional at a place where no optional values are allowed. Try to use an if-let construct to extract the value. (returned: {preType}, expected: {expected})");
        }
        // check collection state
        if (expected.CollectionDepth < preType.CollectionDepth && !expected.Flag.HasFlag(ValueType.Void))
        {
            diagnostics.Error(DiagnosticCodes.Type, source,
                $"The returned type has a higher collection depth than expected from its consumer. (returned: {preType}, expected: {expected})"
            );
        }
        // type info collision
        var mask = ValueType.GLOBAL_TYPE_INFO | ValueType.GLOBAL_TYPES | ValueType.VALUE_TYPES;
        if ((expected.Flag & mask) != ValueType.None &&
            (expected.Flag & preType.Flag & mask) == ValueType.None &&
            !(expected.Flag.HasFlag(ValueType.Option) && preType.Flag.HasFlag(ValueType.Character))
        )
        {
            diagnostics.Error(DiagnosticCodes.Type, source,
                $"The expected value type is not returned. Expected: {expected.Flag & mask}. Returned: {preType.Flag & mask}"
            );
        }
        // conflicting general types
        if (!expected.HasFlag(ValueType.Void) && ((expected.Flag & ValueType.GENERAL) != (preType.Flag & ValueType.GENERAL)))
        {
            diagnostics.Error(DiagnosticCodes.Type, source,
                $"type {preType.Flag} was returned but {expected.Flag} was expected"
            );
        }
    }
}
