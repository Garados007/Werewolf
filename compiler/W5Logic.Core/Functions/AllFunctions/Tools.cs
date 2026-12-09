using W5Logic.Binding;

namespace W5Logic.Functions.AllFunctions;

internal static class Tools
{
    public static LabelSymbol? ExpectArgAsLabel(Context context, BoundArgument arg)
    {
        if (arg.Value is not BoundName and not BoundTypedName)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, arg, "This kind of expression is not allowed. You are only allowed to define the label name.");
            return null;
        }
        var type = arg.Value as BoundTypedName ?? ((BoundName?)arg.Value)?.CalculatedType;
        if (type is null || !context.Program.Labels.TryGetValue(type.Name.Text, out var value))
            // already handled
            return null;
        return value.Merged();
    }

    /// <summary>
    /// The type of the argument limited to <paramref name="allowed"/>; all of them if it has none
    /// (the type check then reports the argument).
    /// </summary>
    public static Binding.Type Common(BoundArgument arg, Binding.ValueType allowed)
    {
        var common = arg.PreType & allowed;
        return common.Flag == Binding.ValueType.None ? allowed : common;
    }

    public static string? ExpectName(Context context, BoundArgument arg)
    {
        if (arg.Value is not BoundName expr)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, arg, "This kind of expression is not allowed. You are only allowed to specify a name.");
            return null;
        }
        return expr.Name.Text;
    }

    public static string? ExpectVariable(Context context, BoundArgument arg)
    => arg.Value is null ? null : ExpectVariable(context, arg.Value);

    public static string? ExpectVariable(Context context, IBoundExpression arg)
    {
        if (arg is not BoundVariable expr)
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, arg, "This kind of expression is not allowed. You are only allowed to specify a variable.");
            return null;
        }
        return expr.Name.Text;
    }
}
