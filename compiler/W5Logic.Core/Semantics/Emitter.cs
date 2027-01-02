using LogicTools;
using W5Logic.Binding;

namespace W5Logic;

/// <summary>
/// Writes the C# code of the elements. Reads the bound tree with its types (after the
/// <see cref="Validator"/>) and the resolved inheritance (<see cref="Binder.ResolveInheritance"/>).
/// With a <see cref="ModeUsage"/> (the program of a real mode) only the elements the mode uses get
/// a class, otherwise every concrete element.
/// </summary>
internal sealed class Emitter(BoundProgram program, ModeUsage? usage = null)
{
    /// <summary>The elements that get a class.</summary>
    private IEnumerable<KeyValuePair<string, T>> Written<T>(Dictionary<string, T> table)
        where T : Symbol
        => table.Where(x => !x.Value.IsAbstract && (usage is null || usage.Uses(x.Value)));

    /// <summary>
    /// The code of a group without real modes: all elements in <paramref name="namespace"/>.
    /// </summary>
    public void Write(string? @namespace, Output output)
    {
        WriteBanner(output);
        if (@namespace is not null)
        {
            output.WriteLine($"namespace {@namespace};");
            output.WriteLine();
        }
        WriteElements(output);
    }

    /// <summary>The classes of the elements except the modes.</summary>
    public void WriteElements(Output output)
    {
        foreach (var (_, phase) in Written(program.Phases))
            Write(output, phase);
        foreach (var (_, scene) in Written(program.Scenes))
            Write(output, scene);
        foreach (var (_, label) in Written(program.Labels))
            Write(output, label);
        foreach (var (_, character) in Written(program.Characters))
            Write(output, character);
        foreach (var (_, voting) in Written(program.Votings))
            Write(output, voting);
        foreach (var (_, option) in Written(program.Options))
            Write(output, option);
        foreach (var (_, win) in Written(program.Wins))
            Write(output, win);
        foreach (var (_, sequence) in Written(program.Sequences))
            Write(output, sequence);
        foreach (var (_, @event) in Written(program.Events))
            Write(output, @event);
        foreach (var (_, faction) in Written(program.Factions))
            Write(output, faction);
        if (program.Invariants.Count > 0)
            WriteInvariants(output);
        WriteOptionSettings(output);
    }

    /// <summary>
    /// The class <c>Settings</c>: one method per option setting of the real mode that gives the
    /// option element of the chosen id (<c>setting(name)</c> calls it). Nothing without option
    /// settings.
    /// </summary>
    private void WriteOptionSettings(Output output)
    {
        if (program.RealMode is not { } name || !program.Modes.TryGetValue(name, out var symbol))
            return;
        var settings = symbol.Resolved.EffectiveSettings
            .Where(x => x.Declaration.Kind == SettingKind.Option)
            .ToList();
        if (settings.Count == 0)
            return;
        output.WriteLine("public static class Settings");
        output.WriteBlockBegin();
        foreach (var setting in settings)
        {
            var id = CSharp.String(setting.Name);
            output.WriteLine($"public static Werewolf.Theme.VoteOption @{setting.Name}(GameRoom game)");
            output.Push();
            output.WriteLine($"=> Werewolf.Theme.Tools.SettingString(game, {id}) switch");
            output.WriteBlockBegin();
            foreach (var option in setting.Declaration.Options)
                output.WriteLine($"{CSharp.String(option.Text)} => new Option_{option.Text}(),");
            output.WriteLine($"var x => throw new System.InvalidOperationException($\"unknown option {{x}} of the setting {setting.Name}\"),");
            output.Pop();
            output.WriteLine("};");
            output.Pop();
        }
        output.WriteBlockEnd();
        output.WriteLine();
    }

    /// <summary>
    /// The class <c>Invariants</c>: one method per invariant and <c>Check</c>, which runs all of
    /// them (the mode class calls it in <c>CheckInvariants</c>). The code is always generated;
    /// only the tests call it.
    /// </summary>
    /// <summary>
    /// <c>@win</c> of an invariant: the server keeps the name of the win that ended the game, the
    /// logic compares the type of the win (<c>win Name</c>). A name that is no win of the group,
    /// e.g. the engine's own win, has no value.
    /// </summary>
    private void WriteWinVariable(Output output)
    {
        output.WriteLine("OneOf.OneOf<System.Type, OneOf.Types.None> @win = Werewolf.Theme.InvariantTools.Win(game) switch");
        output.WriteBlockBegin();
        foreach (var (name, _) in Written(program.Wins))
            output.WriteLine($"{CSharp.String(name)} => typeof(Win_{name}),");
        output.WriteLine("_ => new OneOf.Types.None(),");
        output.Pop();
        output.WriteLine("};");
    }

    private void WriteInvariants(Output output)
    {
        output.WriteLine("public static class Invariants");
        output.WriteBlockBegin();
        output.WriteLine("public static void Check(GameRoom game, Werewolf.Theme.InvariantReport report)");
        output.WriteBlockBegin();
        // an exception ends only its invariant (InvariantReport.Run)
        foreach (var (name, invariant) in program.Invariants)
            output.WriteLine($"report.Run({CSharp.String(name)}, "
                + $"{CSharp.String(CodeEmitter.SourceLocation(invariant.Location, program.SourceRoot))}, "
                + $"() => Invariant_{name}(game, report));");
        output.WriteBlockEnd();
        foreach (var (name, invariant) in program.Invariants)
        {
            output.WriteLine();
            output.WriteLine($"private static void Invariant_{name}(GameRoom game, Werewolf.Theme.InvariantReport _report)");
            output.WriteBlockBegin();
            // the variables of the invariant that its body reads
            var used = new HashSet<string>(invariant.Body
                .GetAll(x => x is BoundVariable { Declaration: null })
                .Select(x => ((BoundVariable)x).Name.Text));
            if (used.Contains("@phase"))
                output.WriteLine("var @phase = Werewolf.Theme.InvariantTools.CurrentPhase(game);");
            if (used.Contains("@scene"))
                output.WriteLine("var @scene = Werewolf.Theme.InvariantTools.CurrentScene(game);");
            if (used.Contains("@game_running"))
                output.WriteLine("var @game_running = Werewolf.Theme.InvariantTools.IsGameRunning(game);");
            if (used.Contains("@game_over"))
                output.WriteLine("var @game_over = Werewolf.Theme.InvariantTools.IsGameOver(game);");
            if (used.Contains("@win"))
                WriteWinVariable(output);
            output.Invariant = (name, program.SourceRoot);
            output.EmitBody(invariant.Body);
            output.Invariant = null;
            output.WriteBlockEnd();
        }
        output.WriteBlockEnd();
        output.WriteLine();
    }

    public static void WriteBanner(Output output)
    {
        output.WriteLine($"//------------------------------------------------------------------------------");
        output.WriteLine($"// <auto-generated>");
        output.WriteLine($"//     This code was generated by a tool.");
        output.WriteLine($"//");
        output.WriteLine($"//     Changes to this file may cause incorrect behavior and will be lost if");
        output.WriteLine($"//     the code is regenerated.");
        output.WriteLine($"// </auto-generated>");
        output.WriteLine($"//------------------------------------------------------------------------------");
        output.WriteLine();
        output.WriteLine("#nullable enable");
        output.WriteLine();
        output.WriteLine("using Werewolf.Theme;");
        output.WriteLine();
    }

    /// <summary>
    /// The class of a real mode. <paramref name="qualifier"/> is put before the names of the
    /// classes of its elements (their namespace with a final <c>.</c>, e.g.
    /// <c>global::Theme.werewolf.Classic.</c>; empty for the elements in the namespace of the
    /// mode class).
    /// </summary>
    public void WriteMode(Output output, ModeSymbol symbol, string qualifier)
    {
        var mode = symbol.Resolved;
        output.WriteLine($"public sealed class Mode_{mode.Name.Text} : GameMode");
        output.WriteBlockBegin();
        output.WriteLine($"public Mode_{mode.Name.Text}(GameRoom? game, Werewolf.User.UserFactory users) : base(game, users)");
        output.WriteLine("{");
        output.WriteLine("}");
        output.WriteLine();

        output.WriteLine("public override Phase? GetStartPhase(GameRoom game)");
        output.WriteBlockBegin();
        output.WriteLine("var phases = new List<Phase>();");
        foreach (var (phase, _) in Written(program.Phases))
        {
            output.WriteLine($"if ({qualifier}Phase_{phase}.IsStartPhase(game))");
            output.Push();
            output.WriteLine($"phases.Add(new {qualifier}Phase_{phase}(game));");
            output.Pop();
        }
        output.WriteLine("return phases.Count == 1 ? phases[0] : null;");
        output.WriteBlockEnd();

        output.Write("private static readonly List<string> character = new()");
        output.WriteBlockBegin();
        foreach (var character in mode.Characters)
        {
            output.WriteLine($"\"{character.Text}\",");
        }
        output.Pop();
        output.WriteLine("};");
        output.WriteLine();
        output.WriteLine("public override IEnumerable<string> GetCharacterNames()");
        output.WriteBlockBegin();
        output.WriteLine("return character;");
        output.WriteBlockEnd();
        output.WriteLine();

        output.Write("private static readonly Type[] events = ");
        output.WriteCommaSeparatedList("{", Written(program.Events).Select(x => $"typeof({qualifier}Event_{x.Key})"), "}");
        output.WriteLine(";");
        output.WriteLine();
        output.WriteLine("public override ReadOnlySpan<Type> GetEvents()");
        output.WriteBlockBegin();
        output.WriteLine("return events;");
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine("public override Character? CreateCharacter(string name)");
        output.Push();
        output.WriteLine("=> name switch");
        output.WriteBlockBegin();
        foreach (var character in mode.Characters)
        {
            output.WriteLine($"\"{character.Text}\" => new {qualifier}Character_{character.Text}(this),");
        }
        output.WriteLine("_ => null,");
        output.Pop();
        output.WriteLine("};");
        output.Pop();
        output.WriteLine();

        output.WriteLine("public override string? GetCharacterName(Type type)");
        output.WriteBlockBegin();
        foreach (var character in mode.Characters)
        {
            output.WriteLine($"if (type == typeof({qualifier}Character_{character.Text}))");
            output.Push();
            output.WriteLine($"return \"{character.Text}\";");
            output.Pop();
        }
        output.WriteLine("return null;");
        output.WriteBlockEnd();
        output.WriteLine();

        if (usage?.UnlocksWin == true)
        {
            output.WriteLine("public override bool LocksWin => true;");
            output.WriteLine();
        }

        var spares = mode.Characters
            .Select(x => (Name: x.Text, Spare: program.Characters.TryGetValue(x.Text, out var c) ? c.Merged().Spare : null))
            .Where(x => x.Spare is > 0)
            .ToList();
        if (spares.Count > 0)
        {
            output.WriteLine("public override int GetSpareCount(string character)");
            output.Push();
            output.WriteLine("=> character switch");
            output.WriteBlockBegin();
            foreach (var (name, spare) in spares)
                output.WriteLine($"\"{name}\" => {spare},");
            output.WriteLine("_ => 0,");
            output.Pop();
            output.WriteLine("};");
            output.Pop();
            output.WriteLine();
        }

        if (program.Factions.Count > 0)
        {
            output.WriteLine("public override Werewolf.Theme.Faction? GetDefaultFaction(Type role)");
            output.WriteBlockBegin();
            foreach (var name in mode.Characters.Select(x => x.Text))
            {
                if (!program.Characters.TryGetValue(name, out var character)
                    || character.Merged().Faction is not { } faction)
                    continue;
                output.WriteLine($"if (role == typeof({qualifier}Character_{name}))");
                output.Push();
                output.WriteLine($"return {qualifier}Faction_{faction.Text}.Instance;");
                output.Pop();
            }
            output.WriteLine("return null;");
            output.WriteBlockEnd();
            output.WriteLine();
        }

        output.WriteLine("public override IEnumerable<(string Id, WinConditionCheck Check)> GetWinConditions()");
        output.WriteBlockBegin();
        if (mode.Wins.Count == 0)
            output.WriteLine("return [];");
        foreach (var win in mode.Wins)
        {
            output.WriteLine($"yield return (\"{win.Text}\", {qualifier}Win_{win.Text}.Check);");
        }
        output.WriteBlockEnd();
        output.WriteLine();

        WriteSettings(output, mode);

        if (program.Factions.Count > 0)
        {
            // all wins come from the logic: the engine's own win for a single faction stays off
            output.WriteLine("public override bool HasFactions => true;");
            output.WriteLine();
        }

        output.WriteLine("public override bool IsEnabled()");
        output.WriteBlockBegin();
        output.Write("return Game is not null");
        output.Push();
        foreach (var character in mode.Characters)
        {
            output.WriteLine();
            output.Write($"&& (!Game.AllCharacters.Any(x => x is {qualifier}Character_{character.Text}) || {qualifier}Character_{character.Text}.IsEnabled(Game))");
        }
        output.Pop();
        output.WriteLine(";");
        output.WriteBlockEnd();

        output.WriteLine("public override bool CheckRoleUsage(string character, ref int count, int oldCount, [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? error)");
        output.WriteBlockBegin();
        output.WriteLine("if (oldCount == count)");
        output.WriteBlockBegin();
        output.WriteLine("error = null;");
        output.WriteLine("return true;");
        output.WriteBlockEnd();
        output.WriteLine("if (!base.CheckRoleUsage(character, ref count, oldCount, out error))");
        output.Push();
        output.WriteLine("return false;");
        output.Pop();
        output.WriteLine("switch (character)");
        output.WriteBlockBegin();
        foreach (var character in mode.Characters)
        {
            output.WriteLine($"case \"{character.Text}\":");
            output.Push();
            output.WriteLine($"return {qualifier}Character_{character.Text}.ValidUsage(Game!, ref count, oldCount, out error);");
            output.Pop();
        }
        output.WriteLine("default:");
        output.Push();
        output.WriteLine("error = null;");
        output.WriteLine("return true;");
        output.Pop();
        output.WriteBlockEnd();
        output.WriteBlockEnd();

        if (program.Invariants.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("public override void CheckInvariants(GameRoom game, Werewolf.Theme.InvariantReport report)");
            output.WriteBlockBegin();
            output.WriteLine($"{qualifier}Invariants.Check(game, report);");
            output.WriteBlockEnd();
        }

        output.WriteBlockEnd();
        output.WriteLine();
    }

    /// <summary>The settings of a mode (<see cref="GameMode.GetSettings"/>); nothing without settings.</summary>
    private static void WriteSettings(Output output, ModeSymbol mode)
    {
        if (mode.EffectiveSettings.Count == 0)
            return;
        static string Strings(IEnumerable<string> items) => $"[{string.Join(", ", items.Select(CSharp.String))}]";
        output.Write("private static readonly ModeSetting[] settings = ");
        output.WriteLine("[");
        output.Push();
        foreach (var setting in mode.EffectiveSettings)
        {
            var declaration = setting.Declaration;
            var parts = new List<string>
            {
                $"Name = {CSharp.String(setting.Name)}",
                $"Type = ModeSettingType.{declaration.Kind}",
            };
            var value = setting.Default?.Value switch
            {
                bool x => x ? "true" : "false",
                long x => $"{x.ToString(System.Globalization.CultureInfo.InvariantCulture)}L",
                string x => CSharp.String(x),
                Identifier x => CSharp.String(x.Text),
                _ => null,
            };
            if (value is not null)
                parts.Add($"Default = {value}");
            if (declaration.Min is { } min)
                parts.Add($"Min = {min.ToString(System.Globalization.CultureInfo.InvariantCulture)}L");
            if (declaration.Max is { } max)
                parts.Add($"Max = {max.ToString(System.Globalization.CultureInfo.InvariantCulture)}L");
            if (declaration.Patterns.Any())
                parts.Add($"Patterns = {Strings(declaration.Patterns)}");
            if (declaration.Options.Any())
                parts.Add($"Options = {Strings(declaration.Options.Select(x => x.Text))}");
            output.WriteLine($"new() {{ {string.Join(", ", parts)} }},");
        }
        output.Pop();
        output.WriteLine("];");
        output.WriteLine();
        output.WriteLine("public override IReadOnlyList<ModeSetting> GetSettings() => settings;");
        output.WriteLine();
    }

    private void Write(Output output, PhaseSymbol symbol)
    {
        var phase = symbol.Resolved;
        output.WriteLine($"public sealed class Phase_{phase.Name.Text} : Phase");
        output.WriteBlockBegin();
        output.WriteLine("private readonly GameRoom game;");
        output.WriteLine();
        output.WriteLine($"public Phase_{phase.Name.Text}(GameRoom game)");
        output.WriteBlockBegin();
        output.WriteLine("this.game = game;");
        var scenes = program.Flow?.GetSceneOrder(phase.Name.Text) ?? [];
        foreach (var scene in scenes)
            output.WriteLine($"Scenes.Add(new Scene_{scene}());");
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine($"public override string LanguageId => \"{phase.Name.Text}\";");
        output.WriteLine();
        output.WriteLine($"public override string BackgroundId");
        output.WriteBlockBegin();
        output.WriteLine("get");
        output.WriteBlockBegin();
        output.EmitBody(phase.Get("background")?.Body, true);
        output.WriteBlockEnd();
        output.WriteBlockEnd();
        output.WriteLine();
        output.WriteLine($"public override string ColorTheme");
        output.WriteBlockBegin();
        output.WriteLine("get");
        output.WriteBlockBegin();
        output.EmitBody(phase.Get("theme")?.Body, true);
        output.WriteBlockEnd();
        output.WriteBlockEnd();

        output.WriteLine("public static bool IsStartPhase(GameRoom game)");
        output.WriteBlockBegin();
        var func = phase.Get("start");
        if (func is not null)
            output.EmitBody(func.Body, true);
        else output.WriteLine("return false;");
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine("public override Phase? Next(GameRoom game)");
        output.WriteBlockBegin();
        output.WriteLine("return System.Activator.CreateInstance(GetNextPhaseType(game), game) as Phase;");
        output.WriteBlockEnd();
        output.WriteLine();
        output.WriteLine("private Type GetNextPhaseType(GameRoom game)");
        output.WriteBlockBegin();
        output.EmitBody(phase.Get("next")?.Body, true);
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteBlockEnd();
        output.WriteLine();
    }

    private void Write(Output output, SceneSymbol symbol)
    {
        var scene = symbol.Resolved;
        output.WriteLine($"public sealed class Scene_{scene.Name.Text} : Scene");
        output.WriteBlockBegin();

        output.WriteLine("public static bool Enabled(GameRoom game)");
        output.WriteBlockBegin();
        var func = scene.Get("enable");
        if (func is not null)
            output.EmitBody(func.Body);
        else output.WriteLine("return true;");
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine("public override bool IsEnabled(GameRoom game) => Enabled(game);");
        output.WriteLine();

        output.WriteLine("public override bool CanExecute(GameRoom game)");
        output.WriteBlockBegin();
        func = scene.Get("run_on");
        if (func is not null)
            output.EmitBody(func.Body);
        else output.WriteLine("return true;");
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine("public override bool CanMessage(GameRoom game, Player character)");
        output.WriteBlockBegin();
        func = scene.Get("can_message");
        if (func is not null)
            output.EmitBody(func.Body);
        else output.WriteLine("return true;");
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine("public override void Init(GameRoom game)");
        output.WriteBlockBegin();
        output.WriteLine("base.Init(game);");
        func = scene.Get("start");
        if (func is not null)
            output.EmitBody(func.Body);
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine("public override void Exit(GameRoom game)");
        output.WriteBlockBegin();
        output.WriteLine("base.Exit(game);");
        func = scene.Get("stop");
        if (func is not null)
            output.EmitBody(func.Body);
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine($"public override string LanguageId => \"{scene.Name.Text}\";");

        output.WriteBlockEnd();
        output.WriteLine();
    }
    private void Write(Output output, LabelSymbol symbol)
    {
        var label = symbol.Resolved;
        output.Write($"public sealed class Label_{label.Name.Text} : Werewolf.Theme.Labels.ILabel");
        if (label.Target.HasFlag(LabelTarget.Character))
            output.Write(label.RoleBound ? ", Werewolf.Theme.Labels.IRoleBoundLabel" : ", Werewolf.Theme.Labels.ICharacterLabel");
        if (label.Target.HasFlag(LabelTarget.Scene))
            output.Write(", Werewolf.Theme.Labels.ISceneLabel");
        if (label.Target.HasFlag(LabelTarget.Voting))
            output.Write(", Werewolf.Theme.Labels.IVotingLabel");
        if (label.Target.HasFlag(LabelTarget.Phase))
            output.Write(", Werewolf.Theme.Labels.IPhaseLabel");
        if (label.Target.HasFlag(LabelTarget.Mode))
            output.Write(", Werewolf.Theme.Labels.IGameRoomLabel");
        output.WriteBlockBegin();
        if (label.Withs.Count > 0)
        {
            foreach (var with in label.Withs)
            {
                output.Write("public ");
                output.WriteType(with.GetValueType());
                output.WriteLine($" Member_{with.Name.Text} {{ get; }}");
            }
            output.WriteLine();
            output.Write($"public Label_{label.Name.Text}(");
            bool first = true;
            foreach (var with in label.Withs)
            {
                if (first)
                    first = false;
                else output.Write(", ");
                output.WriteType(with.GetValueType());
                output.Write($" {CSharp.Identifier(with.Name.Text)}");
            }
            output.WriteLine(")");
            output.WriteBlockBegin();
            foreach (var with in label.Withs)
            {
                output.WriteLine($"Member_{with.Name.Text} = {CSharp.Identifier(with.Name.Text)};");
            }
            output.WriteBlockEnd();
            output.WriteLine();
        }

        output.WriteLine("public override bool Equals(object? obj)");
        output.WriteBlockBegin();
        output.Write($"return obj is Label_{label.Name.Text} other");
        foreach (var with in label.Withs)
        {
            output.WriteLine();
            output.Push();
            output.Write($"&& Member_{with.Name.Text}.Equals(other.Member_{with.Name.Text})");
            output.Pop();
        }
        output.WriteLine(";");
        output.WriteBlockEnd();
        output.WriteLine();
        output.WriteLine("public override int GetHashCode()");
        output.WriteBlockBegin();
        output.WriteLine("var hash = new HashCode();");
        output.WriteLine($"hash.Add(nameof(Label_{label.Name.Text}));");
        foreach (var with in label.Withs)
        {
            output.WriteLine($"hash.Add(Member_{with.Name.Text});");
        }
        output.WriteLine("return hash.ToHashCode();");
        output.WriteBlockEnd();
        output.WriteLine();

        if (label.Target.HasFlag(LabelTarget.Character))
        {
            output.WriteLine("public List<Player> Visible { get; } = [];");
            output.WriteLine();
            output.WriteLine($"public string Name => \"{label.Name.Text}\";");
            output.WriteLine();
            output.WriteLine("public bool CanLabelBeSeen(GameRoom game, Player current, Player? viewer)");
            output.Push();
            output.WriteLine($"=> viewer is null ?");
            output.Push();
            output.WriteLine($"CanLabelBeSeen(game, current, new OneOf.Types.None()) :");
            output.WriteLine($"CanLabelBeSeen(game, current, (OneOf.OneOf<Player, OneOf.Types.None>)viewer!);");
            output.Pop();
            output.Pop();
            output.WriteLine();
            output.WriteLine("private bool CanLabelBeSeen(GameRoom game, Player current, OneOf.OneOf<Player, OneOf.Types.None> viewer)");
            output.WriteBlockBegin();
            output.WriteLine("if (@viewer.TryPickT0(out var @_character, out _) && this.Visible.Contains(@_character))");
            output.Push();
            output.WriteLine("return true;");
            output.Pop();
            var func = label.Get("view");
            if (func is not null)
                output.EmitBody(func.Body);
            else output.WriteLine("return false;");
            output.WriteBlockEnd();
            output.WriteLine();
        }

        var groups = new List<(LabelTarget, string, string, string)>
        {
            (LabelTarget.Phase, "phase", "Phase", "Phase"),
            (LabelTarget.Scene, "scene", "Scene", "Scene"),
            (LabelTarget.Character, "character", "Character", "Player"),
            (LabelTarget.Voting, "voting", "Voting", "Voting"),
            (LabelTarget.Mode, "mode", "GameRoom", "GameRoom"),
        };

        foreach (var (target, name, funcName, typeName) in groups)
        {
            if (!label.Target.HasFlag(target))
                continue;

            if (target == LabelTarget.Mode)
                output.WriteLine($"public void OnAttach{funcName}(GameRoom game, Werewolf.Theme.Labels.I{funcName}Label label)");
            else
                output.WriteLine($"public void OnAttach{funcName}(GameRoom game, Werewolf.Theme.Labels.I{funcName}Label label, {typeName} target)");
            output.WriteBlockBegin();
            var func = label.Get($"attach_{name}");
            if (func is not null)
                output.EmitBody(func.Body);
            output.WriteBlockEnd();
            output.WriteLine();

            if (target == LabelTarget.Mode)
                output.WriteLine($"public void OnDetach{funcName}(GameRoom game, Werewolf.Theme.Labels.I{funcName}Label label)");
            else
                output.WriteLine($"public void OnDetach{funcName}(GameRoom game, Werewolf.Theme.Labels.I{funcName}Label label, {typeName} target)");
            output.WriteBlockBegin();
            func = label.Get($"detach_{name}");
            if (func is not null)
                output.EmitBody(func.Body);
            output.WriteBlockEnd();
            output.WriteLine();
        }

        output.WriteBlockEnd();
        output.WriteLine();
    }

    private void Write(Output output, CharacterSymbol symbol)
    {
        var character = symbol.Resolved;
        output.WriteLine($"public sealed class Character_{character.Name.Text} : Character");
        output.WriteBlockBegin();
        output.WriteLine($"public override string Name => \"{character.Name.Text}\";");
        output.WriteLine();
        output.WriteLine($"public Character_{character.Name.Text}(GameMode mode) : base(mode)");
        output.WriteBlockBegin();
        // the default faction, before `func create` runs
        if (character.Faction is { } faction)
            output.WriteLine($"Faction = Faction_{faction.Text}.Instance;");
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine("public override Type ViewRole(GameRoom game, Player viewer)");
        output.WriteBlockBegin();
        var func = character.Get("view");
        if (func is not null)
            output.EmitBody(func.Body);
        else output.WriteLine("return GetType();");
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine("public static bool IsEnabled(GameRoom game)");
        output.WriteBlockBegin();
        func = character.Get("enable");
        if (func is not null)
            output.EmitBody(func.Body);
        else output.WriteLine("return true;");
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine("public static bool ValidUsage(GameRoom game, ref int count, int oldCount, [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? error)");
        output.WriteBlockBegin();
        func = character.Get("valid_usage");
        if (func is not null)
        {
            output.WriteLine("var corrected = ValidUsage(game, count, oldCount);");
            output.WriteLine("if (corrected is < 0 or > int.MaxValue)");
            output.WriteBlockBegin();
            output.WriteLine($"error = $\"invalid value {{corrected}} for corrected number [{character.Name.Text}]\";");
            output.WriteLine("count = oldCount;");
            output.WriteLine("return false;");
            output.WriteBlockEnd();
            output.WriteLine("if (corrected != count)");
            output.WriteBlockBegin();
            output.WriteLine($"error = $\"{{count}} is not a valid number of {character.Name.Text}\";");
            output.WriteLine("count = (int)corrected;");
            output.WriteLine("return false;");
            output.WriteBlockEnd();
            output.WriteLine("error = null;");
            output.WriteLine("return true;");
            output.WriteBlockEnd();
            output.WriteLine();

            output.WriteLine("private static long ValidUsage(GameRoom game, long count, long old)");
            output.WriteBlockBegin();
            output.EmitBody(func.Body);
        }
        else
        {
            output.WriteLine("error = null;");
            output.WriteLine("return true;");
        }
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine("public override void Init(GameRoom game)");
        output.WriteBlockBegin();
        output.WriteLine("base.Init(game);");
        func = character.Get("create");
        if (func is not null)
            output.EmitBody(func.Body);
        output.WriteBlockEnd();
        output.WriteLine();

        func = character.Get("select_spares");
        if (func is not null)
        {
            output.WriteLine("public override IEnumerable<Type>? SelectSpares(GameRoom game, IReadOnlyList<Type> pool)");
            output.WriteBlockBegin();
            output.EmitBody(func.Body);
            output.WriteBlockEnd();
            output.WriteLine();
        }

        output.WriteBlockEnd();
        output.WriteLine();
    }

    private void Write(Output output, VotingSymbol symbol)
    {
        var voting = symbol.Resolved;
        output.WriteLine($"public sealed class Voting_{voting.Name.Text} : Voting");
        output.WriteBlockBegin();
        output.WriteLine("private readonly Dictionary<int, VoteOption> options = new();");
        output.WriteLine("private readonly HashSet<Werewolf.User.UserId>? eligable;");
        output.WriteLine("private readonly HashSet<Werewolf.User.UserId>? viewer;");
        if (voting.Target is VotingTarget.Each or VotingTarget.MultiEach)
            output.WriteLine("private readonly Player target;");
        if (voting.Target is VotingTarget.MultiEach)
            output.WriteLine("private int remainingOpt = 1;");
        output.WriteLine();
        output.WriteLine($"public Voting_{voting.Name.Text}(");
        output.Push();
        output.WriteLine($"GameRoom game,");
        if (voting.Target is VotingTarget.Each or VotingTarget.MultiEach)
            output.WriteLine("Player target,");
        output.WriteLine($"IEnumerable<VoteOption>? choices = null,");
        output.WriteLine($"IEnumerable<Player>? eligable = null,");
        output.WriteLine($"IEnumerable<Player>? viewer = null");
        output.Pop();
        output.WriteLine($") : base(game)");
        output.WriteBlockBegin();
        if (voting.Target is VotingTarget.Each or VotingTarget.MultiEach)
            output.WriteLine("this.target = target;");
        output.WriteLine("choices ??= GetDefaultOptions(game);");
        output.WriteLine("int id = 0;");
        output.WriteLine("foreach (var choice in choices)");
        output.WriteBlockBegin();
        output.WriteLine("choice.Users.Clear();");
        output.WriteLine("this.options.Add(id++, choice);");
        output.WriteBlockEnd();
        output.WriteLine($"if (eligable != null)");
        output.WriteBlockBegin();
        output.WriteLine($"this.eligable = [];");
        output.WriteLine($"foreach (var character in eligable)");
        output.WriteBlockBegin();
        output.WriteLine($"if (game.TryGetId(character) is Werewolf.User.UserId uid)");
        output.Push();
        output.WriteLine($"_ = this.eligable.Add(uid);");
        output.Pop();
        output.WriteBlockEnd();
        output.WriteBlockEnd();
        output.WriteLine($"if (viewer != null)");
        output.WriteBlockBegin();
        output.WriteLine($"this.viewer = [];");
        output.WriteLine($"foreach (var character in viewer)");
        output.WriteBlockBegin();
        output.WriteLine($"if (game.TryGetId(character) is Werewolf.User.UserId uid)");
        output.Push();
        output.WriteLine($"_ = this.viewer.Add(uid);");
        output.Pop();
        output.WriteBlockEnd();
        output.WriteBlockEnd();
        output.WriteLine();
        output.WriteLine("Create(game);");
        output.WriteBlockEnd();
        output.WriteLine();

        if (voting.Target is VotingTarget.MultiEach)
        {
            output.WriteLine("protected override int GetMissingVotes(GameRoom game)");
            output.WriteBlockBegin();
            output.WriteLine("return remainingOpt;");
            output.WriteBlockEnd();
            output.WriteLine();

            output.WriteLine("public override string? Vote(GameRoom game, Werewolf.User.UserId voter, int id)");
            output.WriteBlockBegin();
            output.WriteLine("if (id == -1)");
            output.WriteBlockBegin();
            output.WriteLine("var opts = options.Values.Where(x => WeightOf(game, x) > 0).ToList();");
            output.WriteLine("var chars = opts.Where(x => x is CharacterOption).Cast<CharacterOption>().Select(x => x.Player).ToList();");
            output.WriteLine("if (!CanFinish(game, opts, chars))");
            output.Push();
            output.WriteLine("return \"cannot stop voting right now\";");
            output.Pop();
            output.WriteLine("remainingOpt = 0;");
            output.WriteLine("game.SendEvent(new Werewolf.Theme.Events.SetVotingVote(this, id, voter));");
            output.WriteLine("CheckVotingFinished(game);");
            output.WriteLine("return null;");
            output.WriteBlockEnd();
            output.WriteLine();
            output.WriteLine("if (!options.TryGetValue(id, out var option))");
            output.Push();
            output.WriteLine("return \"option not found\";");
            output.Pop();
            output.WriteLine();
            output.WriteLine("if (option.Users.Contains(voter))");
            output.WriteBlockBegin();
            output.WriteLine("var existing = option.Users.Where(x => x != voter).ToList();");
            output.WriteLine("option.Users.Clear();");
            output.WriteLine("foreach (var user in existing)");
            output.Push();
            output.WriteLine("option.Users.Add(user);");
            output.Pop();
            output.WriteLine("game.SendEvent(new Werewolf.Theme.Events.RemoveVotingVote(this, id, voter));");
            output.WriteBlockEnd();
            output.WriteLine("else");
            output.WriteBlockBegin();
            output.WriteLine("option.Users.Add(voter);");
            output.WriteLine("game.SendEvent(new Werewolf.Theme.Events.SetVotingVote(this, id, voter));");
            output.WriteBlockEnd();
            output.WriteLine();
            output.WriteLine("CheckVotingFinished(game);");
            output.WriteLine("return null;");
            output.WriteBlockEnd();
            output.WriteLine();
        }

        output.Write("public override IEnumerable<(int id, VoteOption option)> Options => options.Select(x => (x.Key, x.Value))");
        if (voting.Target is VotingTarget.MultiEach)
            output.Write(".Append((-1, new VoteOption(\"stop-voting\")))");
        output.WriteLine(";");
        output.WriteLine();
        output.WriteLine($"public override string LanguageId => \"{voting.Name.Text}\";");
        output.WriteLine();

        output.WriteLine("public static IEnumerable<Player> GetTargets(GameRoom game)");
        output.WriteBlockBegin();
        var func = voting.Get("targets");
        if (func is not null)
            output.EmitBody(func.Body);
        else output.WriteLine("return Enumerable.Empty<Player>();");
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine("private IEnumerable<VoteOption> GetDefaultOptions(GameRoom game)");
        output.WriteBlockBegin();
        func = voting.Get("voting_option");
        if (func is not null)
            output.EmitBody(func.Body);
        else output.WriteLine("return Enumerable.Empty<VoteOption>();");
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine("public override bool CanView(GameRoom game, Player viewer)");
        output.WriteBlockBegin();
        if (voting.Target is VotingTarget.Each or VotingTarget.MultiEach)
        {
            output.WriteLine("if (viewer == this.target)");
            output.Push();
            output.WriteLine("return true;");
            output.Pop();
        }
        output.WriteLine("if (this.viewer != null && game.TryGetId(viewer) is Werewolf.User.UserId _uid)");
        output.Push();
        output.WriteLine("return this.viewer.Contains(_uid);");
        output.Pop();
        func = voting.Get("can_view");
        if (func is not null)
            output.EmitBody(func.Body);
        else output.WriteLine("return true;");
        output.WriteBlockEnd();
        output.WriteLine();

        if (voting.Voters is VotingVoters scope and not VotingVoters.Enabled)
        {
            output.WriteLine($"public override VoterScope Voters => VoterScope.{scope};");
            output.WriteLine();
        }

        func = voting.Get("weight");
        if (func is not null)
        {
            output.WriteLine("protected override long Weight(GameRoom game, Player voter)");
            output.WriteBlockBegin();
            output.EmitBody(func.Body);
            output.WriteBlockEnd();
            output.WriteLine();
        }

        output.WriteLine("protected override bool CanVoteBase(GameRoom game, Player voter)");
        output.WriteBlockBegin();
        if (voting.Target is VotingTarget.Each or VotingTarget.MultiEach)
        {
            output.WriteLine("if (voter == this.target)");
            output.Push();
            output.WriteLine("return true;");
            output.Pop();
        }
        output.WriteLine("if (this.eligable != null && game.TryGetId(voter) is Werewolf.User.UserId _uid)");
        output.Push();
        output.WriteLine("return this.eligable.Contains(_uid);");
        output.Pop();
        func = voting.Get("can_vote");
        if (func is not null)
            output.EmitBody(func.Body);
        else output.WriteLine("return true;");
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine("private void Create(GameRoom game)");
        output.WriteBlockBegin();
        func = voting.Get("create");
        if (func is not null)
            output.EmitBody(func.Body);
        output.WriteBlockEnd();
        output.WriteLine();

        if (voting.Target is VotingTarget.MultiEach)
        {
            output.WriteLine("private bool CanFinish(GameRoom game, List<VoteOption> choices, List<Player> characters)");
            output.WriteBlockBegin();
            func = voting.Get("can_finish");
            if (func is not null)
                output.EmitBody(func.Body);
            else output.WriteLine("return true;");
            output.WriteBlockEnd();
            output.WriteLine();

            // multi_each: `func choice` gets all selected options
            output.WriteLine("protected override void Execute(GameRoom game, int id)");
            output.WriteBlockBegin();
            output.WriteLine("var option = options[id];");
            output.WriteLine("if (option is CharacterOption chOption)");
            output.Push();
            output.WriteLine("ExecuteChoice(game, [option], [chOption.Player]);");
            output.Pop();
            output.WriteLine("else");
            output.Push();
            output.WriteLine("ExecuteChoice(game, [option], []);");
            output.Pop();
            output.WriteBlockEnd();
            output.WriteLine();
            output.WriteLine("private void ExecuteChoice(GameRoom game, List<VoteOption> choices, List<Player> characters)");
            output.WriteBlockBegin();
            func = voting.Get("choice");
            if (func is not null)
                output.EmitBody(func.Body);
            output.WriteBlockEnd();
            output.WriteLine();
        }
        else
        {
            output.WriteLine("protected override void Execute(GameRoom game, int id)");
            output.WriteBlockBegin();
            output.WriteLine("var option = options[id];");
            output.WriteLine("if (option is CharacterOption chOption)");
            output.Push();
            output.WriteLine("ExecuteChoice(game, option, chOption.Player);");
            output.Pop();
            output.WriteLine("else");
            output.Push();
            output.WriteLine("ExecuteChoice(game, option, new OneOf.Types.None());");
            output.Pop();
            output.WriteBlockEnd();
            output.WriteLine();
            output.WriteLine("private void ExecuteChoice(GameRoom game, VoteOption choice, OneOf.OneOf<Player, OneOf.Types.None> character)");
            output.WriteBlockBegin();
            func = voting.Get("choice");
            // `@chosen_role`: the role of a role option (a spare card)
            if (func is not null && func.Body.GetAll(x => x is BoundVariable { Name.Text: "@chosen_role" }).Any())
                output.WriteLine("var role = choice is Werewolf.Theme.RoleOption _roleOption ? (OneOf.OneOf<Type, OneOf.Types.None>)_roleOption.Role : new OneOf.Types.None();");
            if (func is not null)
                output.EmitBody(func.Body);
            output.WriteBlockEnd();
            output.WriteLine();
        }

        output.WriteLine("protected override void Execute(GameRoom game, IEnumerable<int> ids)");
        output.WriteBlockBegin();
        output.WriteLine("var options = ids");
        output.Push();
        output.WriteLine(".Where(x => x >= 0)");
        output.WriteLine(".Select(x => this.options[x])");
        output.WriteLine(".Where(x => WeightOf(game, x) > 0)");
        output.WriteLine(".ToList();");
        output.Pop();
        output.WriteLine("if (options.Count == 0)");
        output.WriteBlockBegin();
        output.WriteLine("// nobody voted");
        output.WriteLine("ExecuteEmpty(game);");
        output.WriteLine("return;");
        output.WriteBlockEnd();
        output.WriteLine("var characters = options");
        output.Push();
        output.WriteLine(".Where(x => x is CharacterOption)");
        output.WriteLine(".Cast<CharacterOption>()");
        output.WriteLine(".Select(x => x.Player)");
        output.WriteLine(".ToList();");
        output.Pop();
        if (voting.Target is VotingTarget.MultiEach)
            output.WriteLine("ExecuteChoice(game, options, characters);");
        else output.WriteLine("ExecuteUnanimous(game, options, characters);");
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine("private void ExecuteEmpty(GameRoom game)");
        output.WriteBlockBegin();
        func = voting.Get("empty");
        if (func is not null)
            output.EmitBody(func.Body);
        output.WriteBlockEnd();
        output.WriteLine();

        if (voting.Target is not VotingTarget.MultiEach)
        {
            output.WriteLine("private void ExecuteUnanimous(GameRoom game, List<VoteOption> choices, List<Player> characters)");
            output.WriteBlockBegin();
            func = voting.Get("unanimous");
            if (func is not null)
                output.EmitBody(func.Body);
            else
            {
                // default: vote again with only the tied options, same target, voters and viewers
                output.WriteLine($"game.AddVoting(new Voting_{voting.Name.Text}(");
                output.Push();
                output.WriteLine("game,");
                if (voting.Target is VotingTarget.Each)
                    output.WriteLine("this.target,");
                output.WriteLine("choices: choices,");
                output.WriteLine("eligable: ToPlayers(game, eligable),");
                output.WriteLine("viewer: ToPlayers(game, viewer)");
                output.Pop();
                output.WriteLine("));");
            }
            output.WriteBlockEnd();
            output.WriteLine();
            output.WriteLine("private static List<Player>? ToPlayers(GameRoom game, HashSet<Werewolf.User.UserId>? ids)");
            output.Push();
            output.WriteLine("=> ids?.Select(game.TryGetPlayer).OfType<Player>().ToList();");
            output.Pop();
            output.WriteLine();
        }

        output.WriteBlockEnd();
        output.WriteLine();
    }

    private static void Write(Output output, OptionSymbol option)
    {
        output.WriteLine($"public sealed class Option_{option.Name.Text} : VoteOption");
        output.WriteBlockBegin();
        output.WriteLine($"public Option_{option.Name.Text}() : base(\"{option.Name.Text}\")");
        output.WriteBlockBegin();
        output.WriteBlockEnd();
        output.WriteBlockEnd();
        output.WriteLine();
    }

    /// <summary>
    /// A faction: one class with a single instance, which <c>faction Name</c> refers to.
    /// </summary>
    private static void Write(Output output, FactionSymbol faction)
    {
        output.WriteLine($"public sealed class Faction_{faction.Name.Text} : Werewolf.Theme.Faction");
        output.WriteBlockBegin();
        output.WriteLine($"public static readonly Faction_{faction.Name.Text} Instance = new();");
        output.WriteLine();
        output.WriteLine($"private Faction_{faction.Name.Text}()");
        output.WriteBlockBegin();
        output.WriteBlockEnd();
        output.WriteLine();
        output.WriteLine($"public override string Name => \"{faction.Name.Text}\";");
        output.WriteBlockEnd();
        output.WriteLine();
    }

    private static void Write(Output output, WinSymbol symbol)
    {
        var win = symbol.Resolved;
        output.WriteLine($"public static class Win_{win.Name.Text}");
        output.WriteBlockBegin();
        output.WriteLine($"public static bool Check(GameRoom game, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ReadOnlyMemory<Player>? winner)");
        output.WriteBlockBegin();

        var func = win.Get("has_one");
        if (func is not null)
        {
            output.WriteLine("return (winner = HasOne(game).ToArray()).Value.Length > 0;");
            output.WriteBlockEnd();
            output.WriteLine();

            output.WriteLine($"private static IEnumerable<Player> HasOne(GameRoom game)");
            output.WriteBlockBegin();
            output.EmitBody(func.Body);
            output.WriteBlockEnd();

            output.WriteBlockEnd();
            output.WriteLine();
            return;
        }

        output.WriteLine("if (!CheckCondition(game))");
        output.WriteBlockBegin();
        output.WriteLine("winner = null;");
        output.WriteLine("return false;");
        output.WriteBlockEnd();
        output.WriteLine("winner = GetWinner(game).ToArray();");
        output.WriteLine("return true;");
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine($"private static bool CheckCondition(GameRoom game)");
        output.WriteBlockBegin();
        func = win.Get("check");
        if (win.Faction is { } faction)
        {
            // the shorthand: someone is alive, and everyone alive is in the faction
            output.WriteLine("var alive = game.EnabledPlayers.ToList();");
            output.WriteLine($"return alive.Count > 0 && alive.All(x => x.Faction == Faction_{faction.Text}.Instance);");
        }
        else if (func is not null)
            output.EmitBody(func.Body);
        else output.WriteLine("return false;");
        output.WriteBlockEnd();
        output.WriteLine();

        output.WriteLine($"private static IEnumerable<Player> GetWinner(GameRoom game)");
        output.WriteBlockBegin();
        func = win.Get("winner");
        if (win.Faction is { } members)
        {
            // every member of the faction wins, the dead ones too; `func winner` may change the list
            output.WriteLine($"var @winner = game.AllPlayers.Where(x => x.Faction == Faction_{members.Text}.Instance).ToList();");
            if (func is not null)
                output.EmitBody(func.Body);
            else output.WriteLine("return @winner;");
        }
        else if (func is not null)
            output.EmitBody(func.Body);
        else output.WriteLine("return Enumerable.Empty<Player>();");
        output.WriteBlockEnd();

        output.WriteBlockEnd();
        output.WriteLine();
    }

    private static void Write(Output output, SequenceSymbol symbol)
    {
        var sequence = symbol.Resolved;
        output.WriteLine($"public sealed class Sequence_{sequence.Name.Text} : Sequence");
        output.WriteBlockBegin();
        output.WriteLine("private readonly Player target;");
        output.WriteLine();
        output.WriteLine($"public Sequence_{sequence.Name.Text}(GameRoom game, Player target)");
        output.WriteBlockBegin();
        output.WriteLine("this.target = target;");
        output.WriteBlockEnd();
        output.WriteLine();
        output.WriteLine($"public override string Name => \"{sequence.Name.Text}\";");
        output.WriteLine();
        output.WriteLine("public override void WriteMeta(System.Text.Json.Utf8JsonWriter writer, GameRoom game, Werewolf.User.UserInfo target)");
        output.WriteBlockBegin();
        output.WriteLine("var id = game.TryGetId(this.target);");
        output.WriteLine("if (id is not null && game.Users.TryGetValue(id.Value, out var profile))");
        output.Push();
        output.WriteLine("writer.WriteString(\"target\", profile.User.Config.Username);");
        output.Pop();
        output.WriteBlockEnd();
        output.WriteLine();

        Write(output, sequence.Steps);

        output.WriteBlockEnd();
        output.WriteLine();
    }

    private static void Write(Output output, List<BoundStep> steps)
    {
        output.WriteLine($"public override int MaxStep => {steps.Count};");
        output.WriteLine();
        output.WriteLine($"protected override void ExecuteStep(GameRoom game, int step)");
        output.WriteBlockBegin();
        if (steps.Count > 0)
        {
            output.WriteLine("switch (step)");
            output.WriteBlockBegin();
            for (int i = 0; i < steps.Count; i++)
            {
                output.WriteLine($"case {i}: Do{steps[i].Name.Text}(game); break;");
            }
            output.WriteBlockEnd();
        }
        output.WriteBlockEnd();
        output.WriteLine();

        if (steps.Any(x => x.IsAuto))
        {
            output.WriteLine($"public override bool IsAutoStep(int step)");
            output.Push();
            output.WriteLine("=> step switch");
            output.WriteBlockBegin();
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i].IsAuto)
                    output.WriteLine($"{i} => true,");
            }
            output.WriteLine("_ => false,");
            output.Pop();
            output.WriteLine("};");
            output.Pop();
            output.WriteLine();
        }

        output.WriteLine($"protected override string? GetName(int step)");
        output.Push();
        output.WriteLine("=> step switch");
        output.WriteBlockBegin();
        for (int i = 0; i < steps.Count; i++)
        {
            output.WriteLine($"{i} => \"{steps[i].Name.Text}\",");
        }
        output.WriteLine("_ => null,");
        output.Pop();
        output.WriteLine("};");
        output.Pop();

        for (int i = 0; i < steps.Count; i++)
        {
            output.WriteLine();
            output.WriteLine($"private void Do{steps[i].Name.Text}(GameRoom game)");
            output.WriteBlockBegin();
            output.EmitBody(steps[i].Body);
            output.WriteBlockEnd();
        }
    }

    private static void Write(Output output, EventSymbol symbol)
    {
        var @event = symbol.Resolved;
        output.WriteLine($"public sealed class Event_{@event.Name.Text} : Event");
        output.WriteBlockBegin();
        output.WriteLine("public override bool Enable(GameRoom game)");
        output.WriteBlockBegin();
        var func = @event.Get("enable");
        if (func is not null)
            output.EmitBody(func.Body);
        else output.WriteLine("return true;");
        output.WriteBlockEnd();

        output.WriteLine("public override bool Finished(GameRoom game)");
        output.WriteBlockBegin();
        func = @event.Get("finished");
        if (func is not null)
            output.EmitBody(func.Body);
        else output.WriteLine("return true;");
        output.WriteBlockEnd();

        {
            var target = @event.Targets.Find(x => x.TargetSpecifier is null && x.Target.Text == "now");
            if (target is not null)
            {
                output.WriteLine();
                output.WriteLine("public override Sequence? TargetNow");
                output.Push();
                output.WriteLine($"=> new Target_Normal_now();");
                output.Pop();
            }
        }

        output.WriteLine();
        output.WriteLine("public override Sequence? TargetPhase(Phase phase)");
        output.Push();
        output.WriteLine("=> phase switch");
        output.WriteBlockBegin();
        foreach (var target in @event.Targets.Where(x => x.TargetSpecifier == TypeSpecifier.Phase))
        {
            output.WriteLine($"Phase_{target.Target.Text} => new Target_Phase_{target.Target.Text}(),");
        }
        output.WriteLine("_ => null,");
        output.Pop();
        output.WriteLine("};");
        output.Pop();

        output.WriteLine();
        output.WriteLine("public override Sequence? TargetScene(Scene scene)");
        output.Push();
        output.WriteLine("=> scene switch");
        output.WriteBlockBegin();
        foreach (var target in @event.Targets.Where(x => x.TargetSpecifier == TypeSpecifier.Scene))
        {
            output.WriteLine($"Scene_{target.Target.Text} => new Target_Scene_{target.Target.Text}(),");
        }
        output.WriteLine("_ => null,");
        output.Pop();
        output.WriteLine("};");
        output.Pop();

        foreach (var target in @event.Targets)
        {
            output.WriteLine();
            output.WriteLine($"private sealed class Target_{target.TargetSpecifier?.ToString() ?? "Normal"}_{target.Target.Text} : Sequence");
            output.WriteBlockBegin();
            output.WriteLine($"public override string Name => \"{@event.Name.Text}+{target.TargetSpecifier?.ToString() ?? "Normal"}+{target.Target.Text}\";");
            output.WriteLine();

            Write(output, target.Steps);

            output.WriteBlockEnd();
        }

        output.WriteBlockEnd();
        output.WriteLine();
    }
}
