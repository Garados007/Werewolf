using W5Logic.Parsing;
using W5Logic.Syntax;

namespace W5Logic.Ast;

/// <summary>
/// Maps the syntax tree of a file without syntax errors to the AST. Syntax that the AST can't
/// express yet is reported as <see cref="DiagnosticCodes.NotSupported"/>; the AST is then
/// incomplete and must not be compiled.
/// </summary>
internal sealed class SyntaxMapper
{
    private readonly SourceFile source;
    private readonly DiagnosticBag diagnostics;
    private readonly File file;

    private SyntaxMapper(SourceFile source, DiagnosticBag diagnostics)
    {
        this.source = source;
        this.diagnostics = diagnostics;
        file = new File(source.Path);
    }

    public static File Map(SourceFile source, SyntaxTree tree, DiagnosticBag diagnostics)
    {
        var mapper = new SyntaxMapper(source, diagnostics);
        var root = SyntaxNodes.Wrap(tree.Root) as FileSyntax
            ?? throw new InvalidOperationException("The root of the syntax tree is no file");
        foreach (var declaration in root.Declarations)
            mapper.Declaration(declaration);
        return mapper.file;
    }

    // ------------------------------------------------------------------------ helpers

    private Location Loc(SyntaxElement element) => new(source, element.Span);

    private Location Loc(ITypedSyntax node) => Loc(node.UnderlyingNode);

    private static T Req<T>(T? value, ITypedSyntax parent, string field)
        where T : class
        => value ?? throw new InvalidOperationException($"{parent.GetType().Name} without {field}");

    private Id GetId(SyntaxToken token) => new()
    {
        Location = Loc(token),
        Text = token.Text,
    };

    private Id GetId(SyntaxToken? token, ITypedSyntax parent, string field)
        => GetId(Req(token, parent, field));

    private void NotSupported(ITypedSyntax node, string what)
        => diagnostics.Error(DiagnosticCodes.NotSupported, Loc(node), $"{what} is not supported yet.");

    private IEnumerable<Id> Bases(BaseListSyntax? bases)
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
                NotSupported(node, "A template function");
                break;
            case InvariantSyntax node:
                NotSupported(node, "An invariant");
                break;
            case CondDeclarationSyntax node:
                NotSupported(node, "`#if` around declarations");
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
        switch (element)
        {
            case ModeSyntax node:
                file.Modes.Add(new ModeNode
                {
                    Location = location,
                    IsAbstract = isAbstract,
                    Name = GetId(node.Name, node, "name"),
                    Inherits = { Bases(node.Bases) },
                    Character = { node.Members.Where(x => x.Kind?.Text == "character").SelectMany(x => x.Names.Select(GetId)) },
                    Win = { node.Members.Where(x => x.Kind?.Text == "win").SelectMany(x => x.Names.Select(GetId)) },
                });
                break;
            case PhaseSyntax node:
                file.Phases.Add(new PhaseNode
                {
                    Location = location,
                    IsAbstract = isAbstract,
                    Name = GetId(node.Name, node, "name"),
                    Inherits = { Bases(node.Bases) },
                    Funcs = { CodeMembers(node.Members) },
                });
                break;
            case SceneSyntax node:
                file.Scenes.Add(Scene(node, location, isAbstract));
                break;
            case LabelSyntax node:
                file.Labels.Add(Label(node, location, isAbstract));
                break;
            case CharacterSyntax node:
                file.Characters.Add(new CharacterNode
                {
                    Location = location,
                    IsAbstract = isAbstract,
                    Name = GetId(node.Name, node, "name"),
                    Inherits = { Bases(node.Bases) },
                    Funcs = { CodeMembers(node.Members) },
                });
                break;
            case VotingSyntax node:
                file.Votings.Add(Voting(node, location, isAbstract));
                break;
            case OptionSyntax node:
                file.Options.Add(new OptionNode
                {
                    Location = location,
                    IsAbstract = isAbstract,
                    Name = GetId(node.Name, node, "name"),
                });
                break;
            case WinSyntax node:
                file.Wins.Add(new WinNode
                {
                    Location = location,
                    IsAbstract = isAbstract,
                    Name = GetId(node.Name, node, "name"),
                    Inherits = { Bases(node.Bases) },
                    Funcs = { CodeMembers(node.Members) },
                });
                break;
            case SequenceSyntax node:
                file.Sequences.Add(new SequenceNode
                {
                    Location = location,
                    IsAbstract = isAbstract,
                    Name = GetId(node.Name, node, "name"),
                    Inherits = { Bases(node.Bases) },
                    Steps = { SequenceMembers(node.Members) },
                });
                break;
            case EventSyntax node:
                file.Events.Add(Event(node, location, isAbstract));
                break;
            default:
                throw new InvalidOperationException($"Unexpected declaration {element.GetType().Name}");
        }
    }

    /// <summary>The funcs of the members; a template is reported as not supported.</summary>
    private IEnumerable<Func> CodeMembers(IEnumerable<ITypedSyntax> members)
    {
        foreach (var member in members)
        {
            if (member is FuncSyntax func)
                yield return Func(func);
            else if (member is TemplateSyntax template)
                NotSupported(template, "A template function");
        }
    }

    private IEnumerable<Step> SequenceMembers(IEnumerable<ISequenceMemberSyntax> members)
    {
        foreach (var member in members)
        {
            if (member is StepSyntax step)
                yield return Step(step);
            else if (member is TemplateSyntax template)
                NotSupported(template, "A template function");
        }
    }

    private SceneNode Scene(SceneSyntax node, Location location, bool isAbstract)
    {
        var phases = node.Members.OfType<ScenePhaseSyntax>().ToList();
        foreach (var extra in phases.Skip(1))
            diagnostics.Error(DiagnosticCodes.InvalidForm, Loc(extra), "Only one phase can be set for a scene.");
        return new SceneNode
        {
            Location = location,
            IsAbstract = isAbstract,
            Name = GetId(node.Name, node, "name"),
            Inherits = { Bases(node.Bases) },
            Phase = phases.Count == 0 ? null : GetId(phases[0].Name, phases[0], "name"),
            Before = { node.Members.OfType<CycleSyntax>().Where(x => x.Kind?.Text == "before").SelectMany(x => x.Names.Select(GetId)) },
            After = { node.Members.OfType<CycleSyntax>().Where(x => x.Kind?.Text == "after").SelectMany(x => x.Names.Select(GetId)) },
            Funcs = { CodeMembers(node.Members) },
        };
    }

    private LabelNode Label(LabelSyntax node, Location location, bool isAbstract)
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
        return new LabelNode
        {
            Location = location,
            IsAbstract = isAbstract,
            Name = GetId(node.Name, node, "name"),
            Inherits = { Bases(node.Bases) },
            Target = target,
            Withs = { node.Members.OfType<WithSyntax>().Select(With) },
            Funcs = { CodeMembers(node.Members) },
        };
    }

    private VotingNode Voting(VotingSyntax node, Location location, bool isAbstract)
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
        return new VotingNode
        {
            Target = target,
            Location = location,
            IsAbstract = isAbstract,
            Name = GetId(node.Name, node, "name"),
            Inherits = { Bases(node.Bases) },
            Funcs = { CodeMembers(node.Members) },
        };
    }

    private EventNode Event(EventSyntax node, Location location, bool isAbstract)
    {
        return new EventNode
        {
            Location = location,
            IsAbstract = isAbstract,
            Name = GetId(node.Name, node, "name"),
            Inherits = { Bases(node.Bases) },
            Targets = { node.Members.OfType<EventTargetSyntax>().Select(EventTarget) },
            Funcs = { CodeMembers(node.Members) },
        };
    }

    private EventTarget EventTarget(EventTargetSyntax node)
    {
        return new EventTarget
        {
            Location = Loc(node),
            TargetSpecifier = node.Scope?.Text switch
            {
                null => null,
                "phase" => TypeSpecifier.Phase,
                "scene" => TypeSpecifier.Scene,
                var other => throw new InvalidOperationException($"Unexpected event target scope {other}"),
            },
            Target = GetId(node.Name, node, "name"),
            Steps = { node.Steps.Select(Step) },
        };
    }

    private Func Func(FuncSyntax node)
    {
        return new Func
        {
            Location = Loc(node),
            Id = GetId(node.Name, node, "name"),
            Code = Block(Req(node.Body, node, "body")),
        };
    }

    private With With(WithSyntax node)
    {
        return new With
        {
            Location = Loc(node),
            Type = GetId(node.Type, node, "type"),
            Name = GetId(node.Name, node, "name"),
        };
    }

    private Step Step(StepSyntax node)
    {
        return new Step
        {
            Location = Loc(node),
            Id = GetId(node.Name, node, "name"),
            IsAuto = node.Auto is not null,
            Code = Block(Req(node.Body, node, "body")),
        };
    }

    // ------------------------------------------------------------------------ statements

    private CodeBlock Block(BlockSyntax node)
    {
        return new CodeBlock
        {
            Location = Loc(node),
            Statements = { node.Statements.Select(Statement) },
        };
    }

    private IStatement Statement(IStatementSyntax statement)
    {
        switch (statement)
        {
            case ExpressionStatementSyntax node:
                return Expression(Req(node.Value, node, "value"));
            case BlockExpressionStatementSyntax node:
                return Expression(Req(node.Value, node, "value"));
            case LetSyntax node:
                return new LetStatement
                {
                    Location = Loc(node),
                    Name = GetId(node.Name, node, "name"),
                    Value = Expression(Req(node.Value, node, "value")),
                };
            case SpawnSyntax node:
                return Spawn(node);
            case NotifySyntax node:
                return Notify(node);
            case CondStatementSyntax node:
                return new ConditionalIfStatement
                {
                    Location = Loc(node),
                    Expression = Expression(Req(node.Condition, node, "condition")),
                    Success = { node.Statements.Select(Statement) },
                    Fail = { node.Else is null ? [] : node.Else.Statements.Select(Statement) },
                };
            default:
                throw new InvalidOperationException($"Unexpected statement {statement.GetType().Name}");
        }
    }

    private IStatement Spawn(SpawnSyntax node)
    {
        switch (Req(node.Kind, node, "kind").Text)
        {
            case "voting":
                return new VotingSpawnStatement
                {
                    Location = Loc(node),
                    Name = GetId(node.Name, node, "name"),
                    With =
                    {
                        node.Withs.Select(x => (
                            Req(x.Name, x, "name").Text,
                            Expression(Req(x.Value, x, "value"))))
                    },
                };
            case "sequence":
                return new SequenceSpawnStatement
                {
                    Location = Loc(node),
                    Name = GetId(node.Name, node, "name"),
                    Value = Expression(Req(node.Value, node, "value")),
                };
            case "event":
                return new AnyEventSpawnStatement
                {
                    Location = Loc(node),
                };
            case var other:
                throw new InvalidOperationException($"Unexpected spawn {other}");
        }
    }

    private IStatement Notify(NotifySyntax node)
    {
        if (node.Kind?.Text == "character")
            return new NotifyPlayerStatement
            {
                Location = Loc(node),
                Name = GetId(node.Id, node, "id"),
                Value = Expression(Req(node.Players, node, "players")),
            };
        return new NotifyStatement
        {
            Location = Loc(node),
            Sequence = node.Kind?.Text == "sequence" ? GetId(node.Sequence, node, "sequence") : null,
            Name = GetId(node.Id, node, "id"),
        };
    }

    // ------------------------------------------------------------------------ expressions

    /// <summary>A placeholder for an expression that was reported as not supported.</summary>
    private IExpression Unsupported(ITypedSyntax node, string what)
    {
        NotSupported(node, what);
        return new IdExpression { Location = Loc(node) };
    }

    private IExpression Expression(IExprSyntax expression)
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
                    "!" => new NegateExpression
                    {
                        Location = Loc(node),
                        Value = Expression(Req(node.Operand, node, "operand")),
                    },
                    "-" => Unsupported(node, "The unary minus"),
                    var other => throw new InvalidOperationException($"Unexpected unary operator {other}"),
                };
            case BinarySyntax node:
                return Binary(node);
            case IntegerLiteralSyntax node:
                return new IntExpression
                {
                    Location = Loc(node),
                    Value = GetId(node.Value, node, "value"),
                };
            case StringLiteralSyntax node:
                return new StringExpression
                {
                    Location = Loc(node),
                    Value = GetId(node.Value, node, "value"),
                };
            case BoolLiteralSyntax node:
                // the AST knows `true` and `false` as names
                return new IdExpression
                {
                    Location = Loc(node),
                    Name = GetId(node.Value, node, "value"),
                };
            case VariableRefSyntax node:
                return new VariableExpression
                {
                    Location = Loc(node),
                    Name = GetId(node.Name, node, "name"),
                };
            case GlobalRefSyntax node:
                return new GlobalExpression
                {
                    Location = Loc(node),
                    Name = GetId(node.Name, node, "name"),
                };
            case NameRefSyntax node:
                if (node.Arguments is null)
                    return new IdExpression
                    {
                        Location = Loc(node),
                        Name = GetId(node.Name, node, "name"),
                    };
                return new CallExpression
                {
                    Location = Loc(node),
                    Name = GetId(node.Name, node, "name"),
                    Values = { node.Arguments.Arguments.Select(Argument) },
                };
            case TemplateCallSyntax node:
                return Unsupported(node, "A template call");
            case TypeRefSyntax node:
                return new TypedNameExpression
                {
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
                        var other => throw new InvalidOperationException($"Unexpected type {other}"),
                    },
                    Name = GetId(node.Name, node, "name"),
                };
            case CollectionSyntax node:
                return new GroupExpression
                {
                    Location = Loc(node),
                    Values = { node.Items.Select(Expression) },
                };
            case GroupSyntax node:
                return Expression(Req(node.Value, node, "value"));
            case IfSyntax node:
                return If(node);
            case ForSyntax node:
                return new ForLetStatement
                {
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
    /// <c>a | f() | g()</c> nests to the left in the syntax tree; the AST has one node with all
    /// calls.
    /// </summary>
    private IExpression Pipe(PipeSyntax node)
    {
        var calls = new List<PipeCallSyntax>();
        IExprSyntax current = node;
        while (current is PipeSyntax pipe)
        {
            calls.Add(Req(pipe.Call, pipe, "call"));
            current = Req(pipe.Left, pipe, "left");
        }
        calls.Reverse();
        return new PipeExpression
        {
            Location = Loc(node),
            Left = Expression(current),
            Right = { calls.Select(PipeCall) },
        };
    }

    private PipeCall PipeCall(PipeCallSyntax node)
    {
        var name = Req(node.Name, node, "name");
        if (name.Text.StartsWith('#'))
            NotSupported(node, "A template call");
        var args = new List<IExpression>();
        foreach (var arg in Req(node.Arguments, node, "arguments").Arguments)
        {
            if (arg.Value is not null)
                NotSupported(arg, "A named argument in a pipe call");
            args.Add(Expression(Req(arg.Expr, arg, "expr")));
        }
        return new PipeCall
        {
            Location = Loc(node),
            Name = GetId(name),
            Args = { args },
        };
    }

    /// <summary><c>expr</c> or <c>name = value</c></summary>
    private Argument Argument(ArgumentSyntax node)
    {
        var expr = Req(node.Expr, node, "expr");
        if (node.Value is null)
            return new Argument
            {
                Location = Loc(node),
                Value = Expression(expr),
            };
        Id? name = null;
        if (expr is NameRefSyntax { Arguments: null } nameRef)
            name = GetId(nameRef.Name, nameRef, "name");
        else
            diagnostics.Error(DiagnosticCodes.InvalidForm, Loc(expr), "The name of an argument must be a plain name.");
        return new Argument
        {
            Location = Loc(node),
            Name = name,
            Value = Expression(node.Value),
        };
    }

    private IExpression Binary(BinarySyntax node)
    {
        var location = Loc(node);
        var op = Req(node.Op, node, "op").Text;
        if (op is "%" or "in")
            return Unsupported(node, $"The operator `{op}`");
        var left = Expression(Req(node.Left, node, "left"));
        var right = Expression(Req(node.Right, node, "right"));
        return op switch
        {
            "==" => new CompExpression { Location = location, Left = left, Op = CompOp.Equal, Right = right },
            "!=" => new CompExpression { Location = location, Left = left, Op = CompOp.Unequal, Right = right },
            ">=" => new CompExpression { Location = location, Left = left, Op = CompOp.GreaterOrEqual, Right = right },
            "<=" => new CompExpression { Location = location, Left = left, Op = CompOp.LowerOrEqual, Right = right },
            ">" => new CompExpression { Location = location, Left = left, Op = CompOp.Greater, Right = right },
            "<" => new CompExpression { Location = location, Left = left, Op = CompOp.Lower, Right = right },
            "||" => new OrExpression { Location = location, Left = left, Right = right },
            "&&" => new AndExpression { Location = location, Left = left, Right = right },
            "+" => new AddExpression { Location = location, Left = left, Right = right },
            "-" => new SubExpression { Location = location, Left = left, Right = right },
            "*" => new MulExpression { Location = location, Left = left, Right = right },
            "/" => new DivExpression { Location = location, Left = left, Right = right },
            _ => throw new InvalidOperationException($"Unexpected binary operator {op}"),
        };
    }

    /// <summary>
    /// <c>if</c> and <c>if let</c>; <c>else if</c> becomes an <c>else</c> block with the inner
    /// <c>if</c> as its only statement.
    /// </summary>
    private IExpression If(IfSyntax node)
    {
        var success = Block(Req(node.Then, node, "then"));
        CodeBlock? fail = null;
        if (node.Else is { } @else)
        {
            if (@else.Body is { } body)
                fail = Block(body);
            else
            {
                var inner = Req(@else.If, @else, "if");
                fail = new CodeBlock
                {
                    Location = Loc(inner),
                    Statements = { If(inner) },
                };
            }
        }
        var condition = Req(node.Condition, node, "condition");
        if (condition is LetConditionSyntax let)
            return new IfLetStatement
            {
                Location = Loc(node),
                Name = GetId(let.Name, let, "name"),
                Value = Expression(Req(let.Value, let, "value")),
                Success = success,
                Fail = fail,
            };
        return new IfStatement
        {
            Location = Loc(node),
            Expression = Expression((IExprSyntax)condition),
            Success = success,
            Fail = fail,
        };
    }
}
