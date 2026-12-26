using W5Logic.Binding;

namespace W5Logic.Functions.AllFunctions;

/// <summary>
/// <c>setting(name)</c>: the value of a setting of the real mode. The name is resolved per real
/// mode (each mode has its own run), so a name some real mode lacks is an error of that run.
/// </summary>
internal sealed class Setting : ICallFunction, ICustomArgumentHandler
{
    public string Name => "setting";

    /// <summary>The setting the call reads; <c>null</c> if the call is wrong.</summary>
    private static SettingSymbol? Find(Context context, List<BoundArgument> args)
    {
        if (args is not [{ Name: null, Value: BoundName name }])
            return null;
        if (context.Program.RealMode is not { } mode || !context.Program.Modes.TryGetValue(mode, out var symbol))
            return null;
        return symbol.Merged().ResolveSettings(context.Diagnostics)
            .FirstOrDefault(x => x.Name == name.Name.Text)?.Declaration;
    }

    public Binding.Type GetPreType(Identifier name, Context context, List<BoundArgument> Args)
    {
        if (Args is not [{ Name: null, Value: BoundName setting }])
        {
            context.Diagnostics.Error(DiagnosticCodes.Call, name, "`setting` takes one argument: the name of a setting of the mode (`setting(rounds)`).");
            return Binding.ValueType.Void;
        }
        if (context.Program.RealMode is null)
        {
            context.Diagnostics.Error(DiagnosticCodes.Setting, setting.Name, $"`setting({setting.Name.Text})` reads a setting of the real mode, but the mode group has no real mode.");
            return Binding.ValueType.Void;
        }
        if (Find(context, Args) is not { } declaration)
        {
            context.Diagnostics.Error(DiagnosticCodes.Setting, setting.Name, $"The mode has no setting `{setting.Name.Text}` (`with type {setting.Name.Text} = default;` in the mode or a base).");
            return Binding.ValueType.Void;
        }
        Args[0].Resolved = declaration;
        return declaration.ValueType;
    }

    public void SetPostType(Identifier name, Context context, List<BoundArgument> Args, Binding.Type expected)
    {
    }

    public void Write(Output output, List<BoundArgument> Args, Binding.Type expected)
    {
        var name = ((BoundName)Args[0].Value!).Name.Text;
        var declaration = (SettingSymbol)Args[0].Resolved!;
        var id = CSharp.String(name);
        switch (declaration.Kind)
        {
            case SettingKind.Bool:
                output.Write($"Werewolf.Theme.Tools.SettingBool(game, {id})");
                break;
            case SettingKind.Int:
                output.Write($"Werewolf.Theme.Tools.SettingInt(game, {id})");
                break;
            case SettingKind.String:
                output.Write($"Werewolf.Theme.Tools.SettingString(game, {id})");
                break;
            case SettingKind.Option:
                // the option element of the chosen id: comparisons with `option Name` test its type
                output.Write($"Settings.@{name}(game)");
                break;
            case SettingKind.Character:
                output.Write($"Werewolf.Theme.Tools.SettingCharacter(game, {id})");
                break;
        }
    }

    public void WriteCallDoc(Output output)
    {
        Registry.WriteCallDoc(
            output,
            $"{Name}(<setting>)",
            [("<setting>", Binding.ValueType.None)],
            Binding.ValueType.None,
            """
            The value of the mode setting `<setting>` in this game. The lobby chooses the settings
            before the start (`with type name = default;` in the mode); they don't change during a
            game. The type of the result is the type of the setting: `Bool`, `Int`, `String`,
            `Option` (compare it with `option Name`) or, for a `character` setting, an optional
            `Character` (the character of the chosen player; empty if nobody was chosen).

            ```
            if setting(flutistTargets) == option Official { 2 } else { 1 }
            ```

            Every real mode needs the setting, unless an `#if` removes the code for it (the code
            is checked for each real mode, also in elements the mode doesn't list). Compare an
            option setting with `==` or `!=`; `in` doesn't take option settings.
            """
        );
    }
}
