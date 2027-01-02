using W5Logic.Parsing;
using W5Logic.Syntax;

namespace W5Logic.Binding;

/// <summary>
/// Binds the syntax trees: the declarations become <see cref="Symbol"/>s with their members, the
/// code blocks become the bound tree (<see cref="BoundBlock"/>; its types are computed by the
/// <see cref="Validator"/>). Syntax that the compiler can't translate yet is reported as
/// <see cref="DiagnosticCodes.NotSupported"/>; the symbols are then incomplete and must not be
/// compiled. The inheritance of the elements is checked and resolved once
/// (<see cref="CheckInheritance"/>, <see cref="ResolveInheritance"/>).
/// </summary>
internal sealed class Binder
{
    private readonly SourceFile source;
    private readonly DiagnosticBag diagnostics;
    private readonly List<Symbol> symbols = [];

    /// <summary>The template functions at the root of the file.</summary>
    private readonly List<BoundTemplate> templates = [];

    /// <summary>The invariants of the file.</summary>
    private readonly List<BoundInvariant> invariants = [];

    /// <summary>The positions of the tokens whose doc comment documents something.</summary>
    private readonly HashSet<int> documented = [];

    /// <summary>The real mode the <c>#if</c> statements are resolved for (see <see cref="BindFile"/>).</summary>
    private readonly ModeFacts? facts;

    /// <summary>
    /// The <c>#if</c> statements that are kept (without <see cref="facts"/>) with the element they
    /// are in (<c>null</c> in a template at the root).
    /// </summary>
    private readonly List<(BoundConditional Conditional, Symbol? Owner)>? conditionals;

    private Binder(SourceFile source, DiagnosticBag diagnostics, ModeFacts? facts, List<(BoundConditional, Symbol?)>? conditionals)
    {
        this.source = source;
        this.diagnostics = diagnostics;
        this.facts = facts;
        this.conditionals = conditionals;
    }

    /// <summary>
    /// The elements of one file without syntax errors, in declaration order; the template
    /// functions at the root of the file are added to <paramref name="templates"/>. With
    /// <paramref name="facts"/> every <c>#if</c> statement is replaced by the statements of the
    /// branch its condition chooses for that real mode (the other branch is not bound). Without
    /// it both branches are bound and the <c>#if</c> stays a <see cref="BoundConditional"/>; it is
    /// added to <paramref name="conditionals"/> with the element it is in (for the check of its
    /// condition and of the branches no real mode takes). The invariants of the file are added to
    /// <paramref name="invariants"/>.
    /// </summary>
    public static IReadOnlyList<Symbol> BindFile(
        SourceFile source,
        SyntaxTree tree,
        DiagnosticBag diagnostics,
        List<BoundTemplate>? templates = null,
        ModeFacts? facts = null,
        List<(BoundConditional Conditional, Symbol? Owner)>? conditionals = null,
        List<BoundInvariant>? invariants = null)
    {
        var binder = new Binder(source, diagnostics, facts, conditionals);
        var root = SyntaxNodes.Wrap(tree.Root) as FileSyntax
            ?? throw new InvalidOperationException("The root of the syntax tree is no file");
        foreach (var declaration in root.Declarations)
            binder.Declaration(declaration);
        binder.ReportMisplacedDocs(root.UnderlyingNode);
        templates?.AddRange(binder.templates);
        invariants?.AddRange(binder.invariants);
        return binder.symbols;
    }

    // ------------------------------------------------------------------------ doc comments

    /// <summary>The <c>///</c> lines before the token, each with its place.</summary>
    private List<(string Text, Location Location)> DocLines(SyntaxToken token)
    {
        var result = new List<(string, Location)>();
        var position = token.Position;
        foreach (var trivia in token.Leading)
        {
            // `////` is an ordinary comment
            if (trivia.Kind == (int)SyntaxKind.DocComment && !trivia.Text.StartsWith("////", StringComparison.Ordinal))
                result.Add((trivia.Text, new Location(source, new TextSpan(position, trivia.Text.Length))));
            position += trivia.Text.Length;
        }
        return result;
    }

    /// <summary>The doc comment before a declaration or member (the trivia of its first token).</summary>
    private DocComment? Doc(ITypedSyntax node)
    {
        if (node.UnderlyingNode is not SyntaxNode syntax || syntax.DescendantTokens().FirstOrDefault() is not { } token)
            return null;
        _ = documented.Add(token.Position);
        var lines = DocLines(token);
        return lines.Count == 0 ? null : DocComment.Parse(lines);
    }

    /// <summary>The doc comments in a construct that is not supported are not reported again.</summary>
    private void SkipDocs(ITypedSyntax node)
    {
        if (node.UnderlyingNode is SyntaxNode syntax)
            foreach (var token in syntax.DescendantTokens())
                _ = documented.Add(token.Position);
    }

    private void ReportMisplacedDocs(SyntaxNode root)
    {
        foreach (var token in root.DescendantTokens())
        {
            if (documented.Contains(token.Position) || DocLines(token) is not [var (_, location), ..])
                continue;
            diagnostics.Warning(DiagnosticCodes.DocComment, location,
                "A doc comment documents a declaration, func, step, with field, setting, template or invariant; there is none after it.");
        }
    }

    // ------------------------------------------------------------------------ inheritance

    /// <summary>Reports the bases that are not defined and the inheritance loops.</summary>
    public static void CheckInheritance(BoundProgram program)
    {
        foreach (var kind in Enum.GetValues(typeof(SymbolKind)).Cast<SymbolKind>())
            CheckInheritance(program.Table(kind), program.Diagnostics);
    }

    private static void CheckInheritance(IReadOnlyDictionary<string, Symbol> dict, DiagnosticBag diagnostics)
    {
        HashSet<string> finished = [];
        foreach (var (name, data) in dict.Select(x => (x.Key, x.Value)))
        {
            if (data.Bases.Count == 0 || finished.Contains(name))
            {
                _ = finished.Add(name);
                continue;
            }
            HashSet<string> active = [];
            Stack<(string, Symbol)> jobs = [];
            jobs.Push((name, data));
            while (jobs.TryPop(out var jobInfo))
            {
                var (jobName, jobData) = jobInfo;
                // check if finished
                if (active.Remove(jobName))
                {
                    _ = finished.Add(jobName);
                    continue;
                }

                _ = active.Add(jobName);
                jobs.Push((jobName, jobData));
                // add dependencies
                foreach (var @base in jobData.Bases)
                {
                    if (!dict.TryGetValue(@base.Text, out var depenData))
                    {
                        diagnostics.Error(DiagnosticCodes.Inheritance, @base, $"Base type `{@base.Text}` not found");
                        continue;
                    }
                    if (active.Contains(@base.Text))
                    {
                        diagnostics.Error(DiagnosticCodes.Inheritance, @base, $"Dependency loop found: {string.Join(" -> ", active)} -> {@base.Text}");
                        continue;
                    }
                    if (depenData.Bases.Count == 0)
                    {
                        _ = finished.Add(@base.Text);
                        continue;
                    }
                    jobs.Push((@base.Text, depenData));
                }
            }
        }
    }

    /// <summary>
    /// Merges the members of the bases into every element (abstract ones too: the code of an
    /// abstract element is checked with the members of its bases), each element once (<see cref="Symbol.Resolved"/>). Needs bases without errors
    /// (<see cref="CheckInheritance"/>). Reports the conflicts between the members (a
    /// <c>with</c> of a label with two types).
    /// </summary>
    public static void ResolveInheritance(BoundProgram program)
    {
        foreach (var symbol in program.All)
            _ = Resolve(program, symbol);
    }

    private static Symbol Resolve(BoundProgram program, Symbol symbol)
    {
        // the depth is the length of the inheritance chain
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        if (symbol.IsResolved)
            return symbol.Resolved;
        if (symbol.Bases.Count == 0)
        {
            symbol.SetResolved(symbol);
            return symbol;
        }
        var table = program.Table(symbol.Kind);
        var bases = symbol.Bases.Select(x => Resolve(program, table[x.Text])).ToList();
        var resolved = symbol.Merge(bases, program.Diagnostics) ?? symbol;
        symbol.SetResolved(resolved);
        return resolved;
    }

    // ------------------------------------------------------------------------ helpers

    private Location Loc(SyntaxElement element) => new(source, element.Span);

    private Location Loc(ITypedSyntax node) => Loc(node.UnderlyingNode);

    private static T Req<T>(T? value, ITypedSyntax parent, string field)
        where T : class
        => value ?? throw new InvalidOperationException($"{parent.GetType().Name} without {field}");

    private Identifier GetId(SyntaxToken token) => new(token.Text, Loc(token), token);

    private Identifier GetId(SyntaxToken? token, ITypedSyntax parent, string field)
        => GetId(Req(token, parent, field));

    private void NotSupported(ITypedSyntax node, string what)
        => diagnostics.Error(DiagnosticCodes.NotSupported, Loc(node), $"{what} is not supported yet.");

    private IEnumerable<Identifier> Bases(BaseListSyntax? bases)
        => bases is null ? [] : bases.Bases.Select(GetId);

    // ------------------------------------------------------------------------ declarations

    private void Declaration(IDeclarationSyntax declaration)
    {
        switch (declaration)
        {
            case AbstractSyntax node:
                Element(Req(node.Element, node, "element"), node, isAbstract: true);
                break;
            case TemplateSyntax node:
                templates.Add(Template(node, null));
                break;
            case InvariantSyntax node:
                invariants.Add(new BoundInvariant(GetId(node.Name, node, "name"), Block(Req(node.Body, node, "body")), Loc(node), node)
                {
                    Doc = Doc(node),
                });
                break;
            case CondDeclarationSyntax node:
                NotSupported(node, "`#if` around declarations");
                SkipDocs(node);
                break;
            default:
                Element(declaration, declaration, isAbstract: false);
                break;
        }
    }

    /// <param name="declaration">the element itself or the <c>abstract</c> declaration around it</param>
    private void Element(ITypedSyntax element, ITypedSyntax declaration, bool isAbstract)
    {
        var location = Loc(declaration);
        var firstConditional = conditionals?.Count ?? 0;
        Symbol symbol;
        switch (element)
        {
            case ModeSyntax node:
                var mode = new ModeSymbol(GetId(node.Name, node, "name"), isAbstract, location, declaration);
                var lists = node.Members.OfType<ModeMemberSyntax>().ToList();
                mode.Characters.AddRange(lists.Where(x => x.Kind?.Text == "character").SelectMany(x => x.Names.Select(GetId)));
                mode.Wins.AddRange(lists.Where(x => x.Kind?.Text == "win").SelectMany(x => x.Names.Select(GetId)));
                mode.Flags.AddRange(lists.Where(x => x.Kind?.Text == "flag").SelectMany(x => x.Names.Select(GetId)));
                mode.Settings.AddRange(node.Members.OfType<SettingSyntax>().Select(x => Setting(x, mode.Name)));
                symbol = WithBases(mode, node.Bases);
                break;
            case PhaseSyntax node:
                symbol = WithFuncs(new PhaseSymbol(GetId(node.Name, node, "name"), isAbstract, location, declaration), node.Bases, node.Members);
                break;
            case SceneSyntax node:
                symbol = Scene(node, location, declaration, isAbstract);
                break;
            case LabelSyntax node:
                symbol = Label(node, location, declaration, isAbstract);
                break;
            case CharacterSyntax node:
                symbol = WithFuncs(new CharacterSymbol(GetId(node.Name, node, "name"), isAbstract, location, declaration)
                {
                    Faction = MemberFaction(node.Members.OfType<FactionMemberSyntax>(), "character"),
                    Spare = Spare(node.Members.OfType<SpareMemberSyntax>()),
                }, node.Bases, node.Members);
                break;
            case VotingSyntax node:
                symbol = Voting(node, location, declaration, isAbstract);
                break;
            case OptionSyntax node:
                symbol = new OptionSymbol(GetId(node.Name, node, "name"), isAbstract, location, declaration);
                break;
            case FactionSyntax node:
                symbol = new FactionSymbol(GetId(node.Name, node, "name"), location, declaration);
                break;
            case WinSyntax node:
                symbol = WithFuncs(new WinSymbol(GetId(node.Name, node, "name"), isAbstract, location, declaration)
                {
                    Faction = MemberFaction(node.Members.OfType<FactionMemberSyntax>(), "win"),
                }, node.Bases, node.Members);
                break;
            case SequenceSyntax node:
                var sequence = new SequenceSymbol(GetId(node.Name, node, "name"), isAbstract, location, declaration);
                sequence.Steps.AddRange(SequenceMembers(sequence, node.Members));
                symbol = WithBases(sequence, node.Bases);
                break;
            case EventSyntax node:
                var @event = new EventSymbol(GetId(node.Name, node, "name"), isAbstract, location, declaration);
                @event.Targets.AddRange(node.Members.OfType<EventTargetSyntax>().Select(EventTarget));
                symbol = WithFuncs(@event, node.Bases, node.Members);
                break;
            default:
                throw new InvalidOperationException($"Unexpected declaration {element.GetType().Name}");
        }
        symbol.Doc = Doc(declaration);
        symbols.Add(symbol);
        for (var i = firstConditional; i < (conditionals?.Count ?? 0); i++)
            conditionals![i] = (conditionals[i].Conditional, symbol);
    }

    private T WithBases<T>(T symbol, BaseListSyntax? bases)
        where T : Symbol
    {
        symbol.Bases.AddRange(Bases(bases));
        return symbol;
    }

    private T WithFuncs<T>(T symbol, BaseListSyntax? bases, IEnumerable<ITypedSyntax> members)
        where T : CodeSymbol
    {
        symbol.Funcs.AddRange(CodeMembers(symbol, members));
        return WithBases(symbol, bases);
    }

    /// <summary>The funcs of the members; the templates are added to the element.</summary>
    private IEnumerable<BoundFunc> CodeMembers(Symbol symbol, IEnumerable<ITypedSyntax> members)
    {
        foreach (var member in members)
        {
            if (member is FuncSyntax func)
                yield return Func(func);
            else if (member is TemplateSyntax template)
                symbol.Templates.Add(Template(template, symbol));
        }
    }

    private IEnumerable<BoundStep> SequenceMembers(Symbol symbol, IEnumerable<ISequenceMemberSyntax> members)
    {
        foreach (var member in members)
        {
            if (member is StepSyntax step)
                yield return Step(step);
            else if (member is TemplateSyntax template)
                symbol.Templates.Add(Template(template, symbol));
        }
    }

    private BoundTemplate Template(TemplateSyntax node, Symbol? owner)
        => new(GetId(node.Name, node, "name"), [.. node.Parameters.Select(GetId)], Block(Req(node.Body, node, "body")), Loc(node), node, owner)
        {
            Doc = Doc(node),
        };

    /// <summary>The faction of the <c>faction Name;</c> line of a character or win; at most one.</summary>
    private Identifier? MemberFaction(IEnumerable<FactionMemberSyntax> members, string kind)
    {
        var list = members.ToList();
        foreach (var extra in list.Skip(1))
            diagnostics.Error(DiagnosticCodes.Faction, Loc(extra), $"A {kind} has at most one faction.");
        return list.Count == 0 ? null : GetId(list[0].Name, list[0], "name");
    }

    /// <summary>The most spare cards a role may bring (<c>spare N;</c>).</summary>
    private const int MaxSpare = 100;

    /// <summary>The number of spare cards of the <c>spare N;</c> line of a character; at most one, 1 ≤ N ≤ 100.</summary>
    private int? Spare(IEnumerable<SpareMemberSyntax> members)
    {
        var list = members.ToList();
        foreach (var extra in list.Skip(1))
            diagnostics.Error(DiagnosticCodes.InvalidForm, Loc(extra), "A character has at most one `spare`.");
        if (list.Count == 0)
            return null;
        if (list[0].Count is not { } token)
            return null;
        if (!int.TryParse(token.Text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count)
            || count < 1 || count > MaxSpare)
        {
            diagnostics.Error(DiagnosticCodes.InvalidForm, Loc(list[0]), $"`spare` needs a number from 1 to {MaxSpare}.");
            return null;
        }
        return count;
    }

    private SceneSymbol Scene(SceneSyntax node, Location location, ITypedSyntax declaration, bool isAbstract)
    {
        var phases = node.Members.OfType<ScenePhaseSyntax>().ToList();
        foreach (var extra in phases.Skip(1))
            diagnostics.Error(DiagnosticCodes.InvalidForm, Loc(extra), "Only one phase can be set for a scene.");
        var scene = new SceneSymbol(GetId(node.Name, node, "name"), isAbstract, location, declaration)
        {
            Phase = phases.Count == 0 ? null : GetId(phases[0].Name, phases[0], "name"),
        };
        scene.Before.AddRange(node.Members.OfType<CycleSyntax>().Where(x => x.Kind?.Text == "before").SelectMany(x => x.Names.Select(GetId)));
        scene.After.AddRange(node.Members.OfType<CycleSyntax>().Where(x => x.Kind?.Text == "after").SelectMany(x => x.Names.Select(GetId)));
        return WithFuncs(scene, node.Bases, node.Members);
    }

    private LabelSymbol Label(LabelSyntax node, Location location, ITypedSyntax declaration, bool isAbstract)
    {
        LogicTools.LabelTarget target = 0;
        foreach (var targets in node.Members.OfType<LabelTargetSyntax>())
        {
            if (!targets.Kinds.Any())
                NotSupported(targets, "An empty label target");
            foreach (var kind in targets.Kinds)
            {
                target |= Req(kind.Kind, kind, "kind").Text switch
                {
                    "mode" => LogicTools.LabelTarget.Mode,
                    "character" => LogicTools.LabelTarget.Character,
                    "phase" => LogicTools.LabelTarget.Phase,
                    "scene" => LogicTools.LabelTarget.Scene,
                    "voting" => LogicTools.LabelTarget.Voting,
                    var other => throw new InvalidOperationException($"Unexpected label target {other}"),
                };
            }
        }
        var roleBound = node.Members.OfType<RoleBoundSyntax>().ToList();
        foreach (var extra in roleBound.Skip(1))
            diagnostics.Error(DiagnosticCodes.InvalidForm, Loc(extra), "Only up to one role_bound specification was expected but multiple was found.");
        var label = new LabelSymbol(GetId(node.Name, node, "name"), isAbstract, location, declaration)
        {
            Target = target,
            RoleBound = roleBound.Count > 0,
        };
        label.Withs.AddRange(node.Members.OfType<WithSyntax>().Select(With));
        return WithFuncs(label, node.Bases, node.Members);
    }

    private VotingSymbol Voting(VotingSyntax node, Location location, ITypedSyntax declaration, bool isAbstract)
    {
        var targets = node.Members.OfType<VotingTargetSyntax>()
            .Select(x => GetId(x.Name, x, "name"))
            .ToList();
        VotingTarget? target = null;
        if (targets.Count > 1)
        {
            foreach (var token in targets)
                diagnostics.Error(DiagnosticCodes.InvalidForm, token, $"Only up to one target specification was expected but multiple was found.");
        }
        else if (targets.Count == 1)
        {
            switch (targets[0].Text)
            {
                case "all": target = VotingTarget.All; break;
                case "each": target = VotingTarget.Each; break;
                case "multi_each": target = VotingTarget.MultiEach; break;
                default:
                    diagnostics.Error(DiagnosticCodes.InvalidForm, targets[0], $"Invalid target `{targets[0].Text}`. Only `all`, `each` and `multi_each` are supported.");
                    break;
            }
        }
        var scopes = node.Members.OfType<VotingVotersSyntax>()
            .Select(x => GetId(x.Scope, x, "scope"))
            .ToList();
        VotingVoters? voters = null;
        if (scopes.Count > 1)
        {
            foreach (var token in scopes)
                diagnostics.Error(DiagnosticCodes.InvalidForm, token, $"Only up to one voters specification was expected but multiple was found.");
        }
        else if (scopes.Count == 1)
        {
            switch (scopes[0].Text)
            {
                case "enabled": voters = VotingVoters.Enabled; break;
                case "disabled": voters = VotingVoters.Disabled; break;
                case "all": voters = VotingVoters.All; break;
                default:
                    diagnostics.Error(DiagnosticCodes.InvalidForm, scopes[0], $"Invalid voters `{scopes[0].Text}`. Only `enabled`, `disabled` and `all` are supported.");
                    break;
            }
        }
        var voting = new VotingSymbol(GetId(node.Name, node, "name"), isAbstract, location, declaration)
        {
            Target = target,
            Voters = voters,
        };
        return WithFuncs(voting, node.Bases, node.Members);
    }

    private BoundEventTarget EventTarget(EventTargetSyntax node)
    {
        var scope = node.Scope?.Text switch
        {
            null => (TypeSpecifier?)null,
            "phase" => TypeSpecifier.Phase,
            "scene" => TypeSpecifier.Scene,
            var other => throw new InvalidOperationException($"Unexpected event target scope {other}"),
        };
        var target = new BoundEventTarget(GetId(node.Name, node, "name"), scope, Loc(node), node);
        target.Steps.AddRange(node.Steps.Select(Step));
        return target;
    }

    private BoundFunc Func(FuncSyntax node)
        => new(GetId(node.Name, node, "name"), Block(Req(node.Body, node, "body")), Loc(node), node) { Doc = Doc(node) };

    private BoundWith With(WithSyntax node)
        => new(GetId(node.Type, node, "type"), GetId(node.Name, node, "name"), Loc(node), node) { Doc = Doc(node) };

    private SettingSymbol Setting(SettingSyntax node, Identifier mode)
    {
        var restriction = node.Type?.Restriction;
        return new SettingSymbol(GetId(node.Name, node, "name"), Loc(node), node)
        {
            Doc = Doc(node),
            Mode = mode,
            KindName = node.Type is { } type ? GetId(type.Kind, type, "kind") : null,
            Restriction = restriction is null ? null
                : [.. new[] { restriction.First }.Concat(restriction.Items.Select(x => x.Value)).Select(x => x is null ? null : Constant(x))],
            RestrictionLocation = restriction is null ? null : Loc(restriction),
            Default = node.Value is { } value ? Constant(value) : null,
        };
    }

    /// <summary>
    /// A constant of a setting: a literal, a negative integer, <c>option Name</c> or a bare name;
    /// anything else is reported and gives a constant without a value.
    /// </summary>
    private SettingConstant Constant(IExprSyntax node)
    {
        switch (node)
        {
            case IntegerLiteralSyntax literal:
                return IntegerConstant(Integer(literal, literal, negative: false), node);
            case UnarySyntax { Op.Text: "-", Operand: IntegerLiteralSyntax literal }:
                return IntegerConstant(Integer(literal, node, negative: true), node);
            case StringLiteralSyntax literal:
                var text = SettingConstant.Unescape(Req(literal.Value, literal, "value").Text);
                if (text is null)
                    diagnostics.Error(DiagnosticCodes.InvalidForm, Loc(node), "The string has an escape beyond U+10FFFF.");
                return new(text, false, Loc(node));
            case BoolLiteralSyntax literal:
                return new(Req(literal.Value, literal, "value").Text == "true", false, Loc(node));
            case TypeRefSyntax { Kind.Text: "option", Name: { } name }:
                return new(GetId(name), true, Loc(node));
            case NameRefSyntax { Arguments: null } name:
                return new(GetId(name.Name, name, "name"), false, Loc(node));
            default:
                diagnostics.Error(DiagnosticCodes.Setting, Loc(node),
                    "A setting value is a constant: `true`, `false`, an integer, a string or `option Name`.");
                SkipDocs(node);
                return new(null, false, Loc(node));
        }
    }

    /// <summary>An integer constant; without a value if it is out of range (<see cref="Integer"/> reports that).</summary>
    private SettingConstant IntegerConstant(BoundInteger integer, IExprSyntax node)
        => new(long.TryParse(integer.Value.Text, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null,
            false, Loc(node));

    private BoundStep Step(StepSyntax node)
        => new(GetId(node.Name, node, "name"), node.Auto is not null, Block(Req(node.Body, node, "body")), Loc(node), node) { Doc = Doc(node) };

    // ------------------------------------------------------------------------ statements

    private BoundBlock Block(BlockSyntax node)
    {
        var block = new BoundBlock
        {
            Syntax = node.UnderlyingNode,
            Location = Loc(node),
        };
        block.Statements.AddRange(node.Statements.SelectMany(Statements));
        return block;
    }

    /// <summary>
    /// A statement; an <c>#if</c> that is resolved for a real mode gives the statements of its
    /// chosen branch (none, one or more), as if they were written in place of the <c>#if</c>.
    /// </summary>
    private IEnumerable<IBoundStatement> Statements(IStatementSyntax statement)
    {
        if (facts is null || statement is not CondStatementSyntax node)
            return [Statement(statement)];
        var condition = Expression(Req(node.Condition, node, "condition"));
        var branch = facts.Evaluate(condition) ? node.Statements : node.Else?.Statements ?? [];
        return [.. branch.SelectMany(Statements)];
    }

    private IBoundStatement Statement(IStatementSyntax statement)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (statement)
        {
            case ExpressionStatementSyntax node:
                return Expression(Req(node.Value, node, "value"));
            case BlockExpressionStatementSyntax node:
                return Expression(Req(node.Value, node, "value"));
            case LetSyntax node:
                return new BoundLet
                {
                    Syntax = node.UnderlyingNode,
                    Location = Loc(node),
                    Name = GetId(node.Name, node, "name"),
                    Value = Expression(Req(node.Value, node, "value")),
                };
            case SpawnSyntax node:
                return Spawn(node);
            case NotifySyntax node:
                return Notify(node);
            case CondStatementSyntax node:
                var conditional = new BoundConditional
                {
                    Syntax = node.UnderlyingNode,
                    Location = Loc(node),
                    Expression = Expression(Req(node.Condition, node, "condition")),
                };
                conditional.Success.AddRange(node.Statements.SelectMany(Statements));
                if (node.Else is not null)
                    conditional.Fail.AddRange(node.Else.Statements.SelectMany(Statements));
                conditionals?.Add((conditional, null));
                return conditional;
            default:
                throw new InvalidOperationException($"Unexpected statement {statement.GetType().Name}");
        }
    }

    private IBoundStatement Spawn(SpawnSyntax node)
    {
        switch (Req(node.Kind, node, "kind").Text)
        {
            case "voting":
                var voting = new BoundSpawnVoting
                {
                    Syntax = node.UnderlyingNode,
                    Location = Loc(node),
                    Name = GetId(node.Name, node, "name"),
                };
                foreach (var with in node.Withs)
                {
                    var name = GetId(with.Name, with, "name");
                    if (!voting.With.TryAdd(name.Text, Expression(Req(with.Value, with, "value"))))
                        diagnostics.Error(DiagnosticCodes.InvalidForm, name, $"The with clause `{name.Text}` is given twice.");
                }
                return voting;
            case "sequence":
                return new BoundSpawnSequence
                {
                    Syntax = node.UnderlyingNode,
                    Location = Loc(node),
                    Name = GetId(node.Name, node, "name"),
                    Value = Expression(Req(node.Value, node, "value")),
                };
            case "event":
                return new BoundSpawnEvent
                {
                    Syntax = node.UnderlyingNode,
                    Location = Loc(node),
                };
            case var other:
                throw new InvalidOperationException($"Unexpected spawn {other}");
        }
    }

    private IBoundStatement Notify(NotifySyntax node)
    {
        if (node.Kind?.Text == "character")
            return new BoundNotifyCharacters
            {
                Syntax = node.UnderlyingNode,
                Location = Loc(node),
                Name = GetId(node.Id, node, "id"),
                Value = Expression(Req(node.Players, node, "players")),
            };
        var id = GetId(node.Id, node, "id");
        return new BoundNotify
        {
            Syntax = node.UnderlyingNode,
            Location = Loc(node),
            Sequence = node.Kind?.Text == "sequence" ? GetId(node.Sequence, node, "sequence") : null,
            Name = id,
            Variable = id.Text.StartsWith('$')
                ? new BoundVariable { Syntax = id.Token, Location = id.Location, Name = id }
                : null,
        };
    }

    // ------------------------------------------------------------------------ expressions

    private IBoundExpression Expression(IExprSyntax expression)
    {
        // the parser limits the depth; this guards the stack of a host with less of it
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (expression)
        {
            case PipeSyntax node:
                return Pipe(node);
            case UnarySyntax node:
                return Req(node.Op, node, "op").Text switch
                {
                    "!" => new BoundNot
                    {
                        Syntax = node.UnderlyingNode,
                        Location = Loc(node),
                        Value = Expression(Req(node.Operand, node, "operand")),
                    },
                    "-" => Req(node.Operand, node, "operand") is IntegerLiteralSyntax literal
                        ? Integer(literal, node, negative: true)
                        : new BoundNegate
                        {
                            Syntax = node.UnderlyingNode,
                            Location = Loc(node),
                            Value = Expression(Req(node.Operand, node, "operand")),
                        },
                    var other => throw new InvalidOperationException($"Unexpected unary operator {other}"),
                };
            case BinarySyntax node:
                return Binary(node);
            case IntegerLiteralSyntax node:
                return Integer(node, node, negative: false);
            case StringLiteralSyntax node:
                return new BoundString
                {
                    Syntax = node.UnderlyingNode,
                    Location = Loc(node),
                    Value = GetId(node.Value, node, "value"),
                };
            case BoolLiteralSyntax node:
                return new BoundBool
                {
                    Syntax = node.UnderlyingNode,
                    Location = Loc(node),
                    Value = Req(node.Value, node, "value").Text == "true",
                };
            case VariableRefSyntax node:
                return new BoundVariable
                {
                    Syntax = node.UnderlyingNode,
                    Location = Loc(node),
                    Name = GetId(node.Name, node, "name"),
                };
            case GlobalRefSyntax node when Validator.BuiltinVariables.ContainsKey(Req(node.Name, node, "name").Text):
                // a built-in variable: the func or step decides if it has it
                return new BoundVariable
                {
                    Syntax = node.UnderlyingNode,
                    Location = Loc(node),
                    Name = GetId(node.Name, node, "name"),
                };
            case GlobalRefSyntax node:
                return new BoundGlobal
                {
                    Syntax = node.UnderlyingNode,
                    Location = Loc(node),
                    Name = GetId(node.Name, node, "name"),
                };
            case NameRefSyntax node:
                if (node.Arguments is null)
                    return new BoundName
                    {
                        Syntax = node.UnderlyingNode,
                        Location = Loc(node),
                        Name = GetId(node.Name, node, "name"),
                    };
                var call = new BoundCall
                {
                    Syntax = node.UnderlyingNode,
                    Location = Loc(node),
                    Name = GetId(node.Name, node, "name"),
                };
                call.Values.AddRange(node.Arguments.Arguments.Select(Argument));
                return call;
            case TemplateCallSyntax node:
            {
                var template = TemplateCall(node, Req(node.Name, node, "name"), piped: false);
                template.Args.AddRange(Req(node.Arguments, node, "arguments").Arguments.Select(Argument));
                return template;
            }
            case TypeRefSyntax { Name: null } node:
            {
                // only the name of an argument may be a kind keyword alone (`character = $x`)
                var kind = Req(node.Kind, node, "kind").Text;
                diagnostics.Error(DiagnosticCodes.InvalidForm, Loc(node),
                    $"`{kind}` needs the name of the {kind}: `{kind} Name`.");
                return new BoundTypedName
                {
                    Syntax = node.UnderlyingNode,
                    Location = Loc(node),
                    Name = new Identifier(""),
                };
            }
            case TypeRefSyntax node:
                return new BoundTypedName
                {
                    Syntax = node.UnderlyingNode,
                    Location = Loc(node),
                    Type = Req(node.Kind, node, "kind").Text switch
                    {
                        "mode" => NameType.Mode,
                        "character" => NameType.Character,
                        "win" => NameType.Win,
                        "phase" => NameType.Phase,
                        "scene" => NameType.Scene,
                        "voting" => NameType.Voting,
                        "sequence" => NameType.Sequence,
                        "event" => NameType.Event,
                        "option" => NameType.Option,
                        "label" => NameType.Label,
                        "faction" => NameType.Faction,
                        var other => throw new InvalidOperationException($"Unexpected type {other}"),
                    },
                    Name = GetId(node.Name, node, "name"),
                };
            case CollectionSyntax node:
                var collection = new BoundCollection
                {
                    Syntax = node.UnderlyingNode,
                    Location = Loc(node),
                };
                collection.Values.AddRange(node.Items.Select(Expression));
                return collection;
            case GroupSyntax node:
                return Expression(Req(node.Value, node, "value"));
            case IfSyntax node:
                return If(node);
            case ForSyntax node:
                return new BoundFor
                {
                    Syntax = node.UnderlyingNode,
                    Location = Loc(node),
                    Name = GetId(node.Name, node, "name"),
                    Value = Expression(Req(node.Collection, node, "collection")),
                    Loop = Block(Req(node.Body, node, "body")),
                };
            default:
                throw new InvalidOperationException($"Unexpected expression {expression.GetType().Name}");
        }
    }

    /// <summary>
    /// An integer literal; with <paramref name="negative"/> the literal after a <c>-</c>
    /// (<paramref name="node"/> is the <c>-</c> with the literal). The value must fit into the
    /// integer type of the logic (64 bit).
    /// </summary>
    private BoundInteger Integer(IntegerLiteralSyntax literal, ITypedSyntax node, bool negative)
    {
        var token = Req(literal.Value, literal, "value");
        var digits = token.Text.TrimStart('0');
        var limit = negative ? "9223372036854775808" : "9223372036854775807";
        if (digits.Length > limit.Length
            || (digits.Length == limit.Length && string.CompareOrdinal(digits, limit) > 0))
            diagnostics.Error(DiagnosticCodes.InvalidForm, Loc(node),
                $"The integer {(negative ? "-" : "")}{token.Text} is out of range: an integer is from -9223372036854775808 to 9223372036854775807.");
        if (digits.Length == 0)
            digits = "0";
        return new BoundInteger
        {
            Syntax = node.UnderlyingNode,
            Location = Loc(node),
            Value = new Identifier(negative ? "-" + digits : digits, Loc(node), token),
        };
    }

    /// <summary>
    /// <c>a | f() | g()</c> nests to the left in the syntax tree; the bound tree has one node with
    /// all calls. A template call <c>a | #t(b)</c> calls <c>#t(x, b)</c> for each element
    /// <c>x</c> of <c>a</c> (see <see cref="TemplateExpander"/>): the calls before it are the
    /// collection, the calls after it a pipe on the collection of its values.
    /// </summary>
    private IBoundExpression Pipe(PipeSyntax node)
    {
        var calls = new List<PipeSyntax>();
        IExprSyntax current = node;
        while (current is PipeSyntax pipe)
        {
            calls.Add(pipe);
            current = Req(pipe.Left, pipe, "left");
        }
        calls.Reverse();
        var left = Expression(current);
        // the calls after the last template call; the place of a pipe is the one of its last call
        var segment = new List<BoundPipeCall>();
        PipeSyntax? last = null;
        IBoundExpression Close()
        {
            if (last is null)
                return left;
            var result = new BoundPipe
            {
                Syntax = last.UnderlyingNode,
                Location = Loc(last),
                Left = left,
            };
            result.Right.AddRange(segment);
            segment.Clear();
            last = null;
            return result;
        }
        foreach (var pipe in calls)
        {
            var call = Req(pipe.Call, pipe, "call");
            var name = Req(call.Name, call, "name");
            if (!name.Text.StartsWith('#'))
            {
                segment.Add(PipeCall(call));
                last = pipe;
                continue;
            }
            var value = Close();
            var template = TemplateCall(pipe, name, piped: true);
            template.Args.Add(new BoundArgument
            {
                Syntax = (value as BoundNode)?.Syntax,
                Location = value.Location,
                Value = value,
            });
            template.Args.AddRange(Req(call.Arguments, call, "arguments").Arguments.Select(Argument));
            left = template;
        }
        return Close();
    }

    /// <summary>A call of a template function without its arguments.</summary>
    private BoundTemplateCall TemplateCall(ITypedSyntax node, SyntaxToken name, bool piped)
        => new()
        {
            Piped = piped,
            Syntax = node.UnderlyingNode,
            Location = Loc(node),
            Name = new Identifier(name.Text.Substring(1), Loc(name), name),
        };

    private BoundPipeCall PipeCall(PipeCallSyntax node)
    {
        var name = Req(node.Name, node, "name");
        var call = new BoundPipeCall
        {
            Syntax = node.UnderlyingNode,
            Location = Loc(node),
            Name = GetId(name),
        };
        call.Args.AddRange(PipeArguments(name.Text, Req(node.Arguments, node, "arguments").Arguments));
        return call;
    }

    /// <summary>
    /// The arguments of a pipe call in the order of the parameters of the function: the
    /// positional ones first, then the named ones at the place of their name. The arguments of an
    /// unknown function stay in their order (the function is reported later).
    /// </summary>
    private List<IBoundExpression> PipeArguments(string function, IEnumerable<ArgumentSyntax> arguments)
    {
        var parameters = Functions.Registry.PipedFunctions.TryGetValue(function, out var func) ? func.Parameters : null;
        var positional = new List<IBoundExpression>();
        var named = new SortedDictionary<int, IBoundExpression>();
        var namedSeen = false;
        foreach (var arg in arguments)
        {
            var expr = Req(arg.Expr, arg, "expr");
            if (arg.Value is null)
            {
                if (namedSeen)
                    diagnostics.Error(DiagnosticCodes.Call, Loc(arg), "A positional argument can't follow a named argument.");
                positional.Add(Expression(expr));
                continue;
            }
            namedSeen = true;
            var value = Expression(arg.Value);
            if (ArgumentName(expr) is not { } argName)
            {
                diagnostics.Error(DiagnosticCodes.InvalidForm, Loc(expr), "The name of an argument must be a plain name.");
                // kept at its place, so the number of arguments is right
                positional.Add(value);
                continue;
            }
            if (parameters is null)
            {
                positional.Add(value);
                continue;
            }
            var index = IndexOf(parameters, argName.Text);
            if (index < 0)
                diagnostics.Error(DiagnosticCodes.Call, argName, parameters.Count == 0
                    ? $"`{function}` takes no named arguments."
                    : $"`{function}` has no argument `{argName.Text}`. Arguments: {string.Join(", ", parameters.Select(x => $"`{x}`"))}");
            else if (index < positional.Count || named.ContainsKey(index))
                diagnostics.Error(DiagnosticCodes.Call, argName, $"The argument `{argName.Text}` is given twice.");
            else
                named.Add(index, value);
        }
        var result = positional;
        foreach (var pair in named)
        {
            if (pair.Key > result.Count)
            {
                diagnostics.Error(DiagnosticCodes.Call, pair.Value,
                    $"The argument `{parameters![result.Count]}` is missing before `{parameters[pair.Key]}`.");
                break;
            }
            result.Add(pair.Value);
        }
        return result;
    }

    private static int IndexOf(IReadOnlyList<string> list, string item)
    {
        for (var i = 0; i < list.Count; i++)
            if (list[i] == item)
                return i;
        return -1;
    }

    /// <summary>
    /// The name on the left of <c>name = value</c>: a plain name or a kind keyword
    /// (<c>character = $x</c>, parsed as a type reference without its name); <c>null</c> for
    /// anything else.
    /// </summary>
    private Identifier? ArgumentName(IExprSyntax expr)
        => expr switch
        {
            NameRefSyntax { Arguments: null } nameRef => GetId(nameRef.Name, nameRef, "name"),
            TypeRefSyntax { Name: null, Kind: { } kind } => GetId(kind),
            _ => null,
        };

    /// <summary><c>expr</c> or <c>name = value</c></summary>
    private BoundArgument Argument(ArgumentSyntax node)
    {
        var expr = Req(node.Expr, node, "expr");
        if (node.Value is null)
            return new BoundArgument
            {
                Syntax = node.UnderlyingNode,
                Location = Loc(node),
                Value = Expression(expr),
            };
        var name = ArgumentName(expr);
        if (name is null)
            diagnostics.Error(DiagnosticCodes.InvalidForm, Loc(expr), "The name of an argument must be a plain name.");
        return new BoundArgument
        {
            Syntax = node.UnderlyingNode,
            Location = Loc(node),
            Name = name,
            Value = Expression(node.Value),
        };
    }

    private IBoundExpression Binary(BinarySyntax node)
    {
        var op = Req(node.Op, node, "op").Text;
        var left = Expression(Req(node.Left, node, "left"));
        var right = Expression(Req(node.Right, node, "right"));
        if (op is "in")
            return new BoundIn
            {
                Syntax = node.UnderlyingNode,
                Location = Loc(node),
                Left = left,
                Right = right,
            };
        BoundExpression Comparison(CompOp compOp) => new BoundComparison
        {
            Syntax = node.UnderlyingNode,
            Location = Loc(node),
            Left = left,
            Op = compOp,
            Right = right,
        };
        BoundExpression Other(BinaryOp binaryOp) => new BoundBinary
        {
            Syntax = node.UnderlyingNode,
            Location = Loc(node),
            Left = left,
            Op = binaryOp,
            Right = right,
        };
        return op switch
        {
            "==" => Comparison(CompOp.Equal),
            "!=" => Comparison(CompOp.Unequal),
            ">=" => Comparison(CompOp.GreaterOrEqual),
            "<=" => Comparison(CompOp.LowerOrEqual),
            ">" => Comparison(CompOp.Greater),
            "<" => Comparison(CompOp.Lower),
            "||" => Other(BinaryOp.Or),
            "&&" => Other(BinaryOp.And),
            "+" => Other(BinaryOp.Add),
            "-" => Other(BinaryOp.Sub),
            "*" => Other(BinaryOp.Mul),
            "/" => Other(BinaryOp.Div),
            "%" => Other(BinaryOp.Mod),
            _ => throw new InvalidOperationException($"Unexpected binary operator {op}"),
        };
    }

    /// <summary>
    /// <c>if</c> and <c>if let</c>; <c>else if</c> becomes an <c>else</c> block with the inner
    /// <c>if</c> as its only statement.
    /// </summary>
    private IBoundExpression If(IfSyntax node)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        var success = Block(Req(node.Then, node, "then"));
        BoundBlock? fail = null;
        if (node.Else is { } @else)
        {
            if (@else.Body is { } body)
                fail = Block(body);
            else
            {
                var inner = Req(@else.If, @else, "if");
                fail = new BoundBlock
                {
                    Syntax = inner.UnderlyingNode,
                    Location = Loc(inner),
                };
                fail.Statements.Add(If(inner));
            }
        }
        var condition = Req(node.Condition, node, "condition");
        if (condition is LetConditionSyntax let)
            return new BoundIfLet
            {
                Syntax = node.UnderlyingNode,
                Location = Loc(node),
                Name = GetId(let.Name, let, "name"),
                Value = Expression(Req(let.Value, let, "value")),
                Success = success,
                Fail = fail,
            };
        return new BoundIf
        {
            Syntax = node.UnderlyingNode,
            Location = Loc(node),
            Expression = Expression((IExprSyntax)condition),
            Success = success,
            Fail = fail,
        };
    }
}
