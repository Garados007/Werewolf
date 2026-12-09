namespace W5Logic.Ast;

internal abstract class AstNode : ISourceNode
{
    public Location? Location { get; set; }
}

internal interface ISourceNode
{
    /// <summary>The place in the source; <c>null</c> for nodes that the compiler creates.</summary>
    Location? Location { get; }
}

internal interface ICodeContainer
{
    List<Func> Funcs { get; }
}

internal sealed class Id : AstNode
{
    public string Text { get; set; } = "";
}

internal abstract class NodeBase : AstNode
{
    public bool IsAbstract { get; set; }

    public Id Name { get; set; } = new();

    public List<Id> Inherits { get; } = [];
}

internal interface IResolvable<T>
    where T : NodeBase
{
    T Resolve(Dictionary<string, T> dict, DiagnosticBag diagnostics);
}

internal static class Utils
{
    public static void Minify(List<Id> ids)
    {
        var removals = new HashSet<Id>();
        var names = new HashSet<string>();
        foreach (var id in ids)
        {
            if (!names.Add(id.Text))
                _ = removals.Add(id);
        }
        _ = ids.RemoveAll(x => removals.Contains(x));
    }
}

internal sealed class ModeNode : NodeBase, IResolvable<ModeNode>
{
    public List<Id> Character { get; } = [];

    public List<Id> Win { get; } = [];

    public ModeNode Resolve(Dictionary<string, ModeNode> dict, DiagnosticBag diagnostics)
    {
        if (Inherits.Count == 0)
            return this;
        var result = new ModeNode
        {
            Location = Location,
            IsAbstract = IsAbstract,
            Name = Name,
            Character = { Character },
            Win = { Win },
        };
        foreach (var name in Inherits)
        {
            var other = dict[name.Text].Resolve(dict, diagnostics);
            result.Character.AddRange(other.Character);
            result.Win.AddRange(other.Win);
        }
        Utils.Minify(result.Character);
        Utils.Minify(result.Win);
        return result;
    }
}

internal sealed class PhaseNode : NodeBase, IResolvable<PhaseNode>, ICodeContainer
{
    public List<Func> Funcs { get; } = [];

    public PhaseNode Resolve(Dictionary<string, PhaseNode> dict, DiagnosticBag diagnostics)
    {
        if (Inherits.Count == 0)
            return this;
        var result = new PhaseNode
        {
            Location = Location,
            IsAbstract = IsAbstract,
            Name = Name,
        };
        var rawFuncs = new List<Func> { Funcs };
        foreach (var name in Inherits)
        {
            var other = dict[name.Text].Resolve(dict, diagnostics);
            rawFuncs.AddRange(other.Funcs);
        }
        result.Funcs.AddRange(Func.Combine(rawFuncs));
        return result;
    }
}

internal sealed class SceneNode : NodeBase, IResolvable<SceneNode>, ICodeContainer
{
    public Id? Phase { get; set; }

    public List<Id> Before { get; } = [];

    public List<Id> After { get; } = [];

    public List<Func> Funcs { get; } = [];

    public SceneNode Resolve(Dictionary<string, SceneNode> dict, DiagnosticBag diagnostics)
    {
        if (Inherits.Count == 0)
            return this;
        var result = new SceneNode
        {
            Location = Location,
            IsAbstract = IsAbstract,
            Name = Name,
            Phase = Phase,
            Before = { Before },
            After = { After },
        };
        var rawFuncs = new List<Func> { Funcs };
        foreach (var name in Inherits)
        {
            var other = dict[name.Text].Resolve(dict, diagnostics);
            result.Phase ??= other.Phase;
            result.Before.AddRange(other.Before);
            result.After.AddRange(other.After);
            rawFuncs.AddRange(other.Funcs);
        }
        Utils.Minify(result.Before);
        Utils.Minify(result.After);
        result.Funcs.AddRange(Func.Combine(rawFuncs));
        return result;
    }
}

internal sealed class LabelNode : NodeBase, IResolvable<LabelNode>, ICodeContainer
{
    public LogicTools.LabelTarget Target { get; set; }

    public List<Func> Funcs { get; } = [];

    public List<With> Withs { get; } = [];

    public With? GetWith(string name)
    => Withs.FirstOrDefault(x => x.Name.Text == name);

    public LabelNode Resolve(Dictionary<string, LabelNode> dict, DiagnosticBag diagnostics)
    {
        if (Inherits.Count == 0)
            return this;
        var result = new LabelNode
        {
            Location = Location,
            IsAbstract = IsAbstract,
            Name = Name,
            Target = Target,
        };
        var rawFuncs = new List<Func> { Funcs };
        var rawWiths = new List<With> { Withs };
        foreach (var name in Inherits)
        {
            var other = dict[name.Text].Resolve(dict, diagnostics);
            result.Target |= other.Target;
            rawFuncs.AddRange(other.Funcs);
            rawWiths.AddRange(other.Withs);
        }
        result.Funcs.AddRange(Func.Combine(rawFuncs));
        result.Withs.AddRange(With.Combine(rawWiths, diagnostics));
        return result;
    }
}

internal sealed class CharacterNode : NodeBase, IResolvable<CharacterNode>, ICodeContainer
{
    public List<Func> Funcs { get; } = [];

    public CharacterNode Resolve(Dictionary<string, CharacterNode> dict, DiagnosticBag diagnostics)
    {
        if (Inherits.Count == 0)
            return this;
        var result = new CharacterNode
        {
            Location = Location,
            IsAbstract = IsAbstract,
            Name = Name,
        };
        var rawFuncs = new List<Func> { Funcs };
        foreach (var name in Inherits)
        {
            var other = dict[name.Text].Resolve(dict, diagnostics);
            rawFuncs.AddRange(other.Funcs);
        }
        result.Funcs.AddRange(Func.Combine(rawFuncs));
        return result;
    }
}

internal enum VotingTarget
{
    All,
    Each,
    MultiEach,
}

internal sealed class VotingNode : NodeBase, IResolvable<VotingNode>, ICodeContainer
{
    public VotingTarget? Target { get; set; }

    public List<Func> Funcs { get; } = [];

    public VotingNode Resolve(Dictionary<string, VotingNode> dict, DiagnosticBag diagnostics)
    {
        if (Inherits.Count == 0)
            return this;
        var result = new VotingNode
        {
            Location = Location,
            IsAbstract = IsAbstract,
            Name = Name,
            Target = Target,
        };
        var rawFuncs = new List<Func> { Funcs };
        foreach (var name in Inherits)
        {
            var other = dict[name.Text].Resolve(dict, diagnostics);
            result.Target ??= other.Target;
            rawFuncs.AddRange(other.Funcs);
        }
        result.Funcs.AddRange(Func.Combine(rawFuncs));
        return result;
    }
}

internal sealed class OptionNode : NodeBase
{
}

internal sealed class WinNode : NodeBase, IResolvable<WinNode>, ICodeContainer
{
    public List<Func> Funcs { get; } = [];

    public WinNode Resolve(Dictionary<string, WinNode> dict, DiagnosticBag diagnostics)
    {
        if (Inherits.Count == 0)
            return this;
        var result = new WinNode
        {
            Location = Location,
            IsAbstract = IsAbstract,
            Name = Name,
        };
        var rawFuncs = new List<Func> { Funcs };
        foreach (var name in Inherits)
        {
            var other = dict[name.Text].Resolve(dict, diagnostics);
            rawFuncs.AddRange(other.Funcs);
        }
        result.Funcs.AddRange(Func.Combine(rawFuncs));
        return result;
    }
}

internal sealed class SequenceNode : NodeBase, IResolvable<SequenceNode>
{
    public List<Step> Steps { get; } = [];

    public SequenceNode Resolve(Dictionary<string, SequenceNode> dict, DiagnosticBag diagnostics)
    {
        if (Inherits.Count == 0)
            return this;
        var result = new SequenceNode
        {
            Location = Location,
            IsAbstract = IsAbstract,
            Name = Name,
        };
        var rawSteps = new List<Step> { Steps };
        foreach (var name in Inherits)
        {
            var other = dict[name.Text].Resolve(dict, diagnostics);
            rawSteps.AddRange(other.Steps);
        }
        result.Steps.AddRange(Step.Combine(rawSteps));
        return result;
    }
}

internal sealed class EventNode : NodeBase, IResolvable<EventNode>, ICodeContainer
{
    public List<EventTarget> Targets { get; } = [];

    public List<Func> Funcs { get; } = [];

    public EventNode Resolve(Dictionary<string, EventNode> dict, DiagnosticBag diagnostics)
    {
        if (Inherits.Count == 0)
            return this;
        var result = new EventNode
        {
            Location = Location,
            IsAbstract = IsAbstract,
            Name = Name,
        };
        var rawTargets = new List<EventTarget> { Targets };
        var rawFuncs = new List<Func> { Funcs };
        foreach (var name in Inherits)
        {
            var other = dict[name.Text].Resolve(dict, diagnostics);
            rawTargets.AddRange(other.Targets);
            rawFuncs.AddRange(other.Funcs);
        }
        result.Targets.AddRange(EventTarget.Combine(rawTargets));
        return result;
    }
}

internal enum TypeSpecifier
{
    Phase,
    Scene,
}

internal sealed class EventTarget : AstNode
{
    public Id Target { get; set; } = new();

    public TypeSpecifier? TargetSpecifier { get; set; }

    public List<Step> Steps { get; } = [];

    public static IEnumerable<EventTarget> Combine(IEnumerable<EventTarget> targets)
    {
        return targets.GroupBy(x => (x.Target.Text, x.TargetSpecifier))
            .Select(x => new EventTarget
            {
                Target = { Text = x.Key.Text },
                TargetSpecifier = x.Key.TargetSpecifier,
                Steps = { x.SelectMany(x => x.Steps) },
            });
    }
}

internal sealed class With : AstNode
{
    public Id Type { get; set; } = new();

    public Id Name { get; set; } = new();

    public static IEnumerable<With> Combine(IEnumerable<With> withs, DiagnosticBag diagnostics)
    {
        var dict = new Dictionary<string, With>();
        foreach (var with in withs)
            if (!dict.TryAdd(with.Name.Text, with))
            {
                var other = dict[with.Name.Text];
                if (with.Type.Text == other.Type.Text)
                    continue;
                diagnostics.Error(DiagnosticCodes.Redefinition, with, $"Cannot redefine member {with.Name.Text} with type {with.Type.Text} ...");
                diagnostics.Warning(DiagnosticCodes.Redefinition, other, $"... when it was defined with type {other.Type.Text} here.");
            }
        return dict.Values;
    }

    public Ast.Type GetValueType()
    {
        return Type.Text switch
        {
            "character" => Ast.ValueType.Character,
            "string" => Ast.ValueType.String,
            "int" => Ast.ValueType.Int,
            "bool" => Ast.ValueType.Bool,
            _ => throw new InvalidOperationException($"Cannot convert type {Type.Text}"),
        };
    }
}

internal sealed class Func : AstNode
{
    public Id Id { get; set; } = new();

    public CodeBlock Code { get; set; } = new();

    public static IEnumerable<Func> Combine(IEnumerable<Func> trigger)
    {
        return trigger.GroupBy(x => x.Id.Text)
            .Select(x => new Func
            {
                Id = { Text = x.Key },
                Code = CodeBlock.Combine(x.Select(x => x.Code))
            });
    }
}

internal sealed class Step : AstNode
{
    public Id Id { get; set; } = new();

    /// <summary>
    /// An auto step (`auto step name { ... }`) does only bookkeeping: it runs without waiting for
    /// the game master or the auto continue delay and is not shown to the players.
    /// </summary>
    public bool IsAuto { get; set; }

    public CodeBlock Code { get; set; } = new();

    public static IEnumerable<Step> Combine(IEnumerable<Step> steps)
    {
        return steps.GroupBy(x => x.Id.Text)
            .Select(x => new Step
            {
                Location = x.First().Location,
                Id = { Text = x.Key },
                // a merged step is only auto if every part is auto, otherwise it would hide a
                // step that needs the players
                IsAuto = x.All(y => y.IsAuto),
                Code = CodeBlock.Combine(x.Select(x => x.Code))
            });
    }
}

internal sealed class CodeBlock : AstNode, IStatement
{
    public List<IStatement> Statements { get; } = [];
    public Type PreType { get; set; }
    public Type PostType { get; set; }
    public Dictionary<string, Type> ContextVariables { get; } = [];

    public static CodeBlock Combine(IEnumerable<CodeBlock> blocks)
    {
        var result = new CodeBlock();
        foreach (var block in blocks.Reverse())
        {
            result.Location ??= block.Location;
            result.Statements.AddRange(block.Statements);
        }
        return result;
    }

    public IEnumerable<ISourceNode> GetChildren()
    {
        return Statements;
    }

    public Type GetPreType(Context context)
    {
        context = new(context);
        Type type = ValueType.Void;
        var mut = ValueType.None;
        foreach (var stmt in Statements)
        {
            type = stmt.GetPreType(context);
            mut |= type.Flag & ValueType.Mutable;
        }
        context.Check();
        return PreType = type | mut;
    }

    public void SetPostType(Context context, Type type)
    {
        context.Flatten(ContextVariables);
        context = new(context);
        for (int i = 0; i < Statements.Count - 1; i++)
            Statements[i].SetPostType(context, ValueType.Void | ValueType.Mutable);
        if (Statements.Count > 0)
            Statements[^1].SetPostType(context, type);
        PostType = type;
    }

    public void Write(Output output, bool hasReturn)
    {
        output.WriteLine($"// pre:  {PreType}");
        output.WriteLine($"// post: {PostType}");
        output.BeginMapping();
        for (int i = 0; i < Statements.Count; i++)
        {
            output.MapLine(Statements[i]);
            if (hasReturn && i + 1 == Statements.Count)
                output.Write("return ");
            Statements[i].Write(output);
            if (Statements[i] is IExpression ||
                (Statements[i] is IfLetStatement ifLetStmt && !ifLetStmt.PostType.HasFlag(ValueType.Void)) ||
                (Statements[i] is IfStatement ifStmt && !ifStmt.PostType.HasFlag(ValueType.Void))
            )
                output.WriteLine(";");
        }
        output.EndMapping();
    }

    public void Write(Output output)
    {
        Write(output, !PostType.HasFlag(ValueType.Void));
    }
}
