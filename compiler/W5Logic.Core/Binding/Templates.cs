namespace W5Logic.Binding;

/// <summary>
/// Checks the template functions (<c>template func name($a) { ... }</c>, issue #102) before the
/// types are checked: their names, their parameters and the variables that their bodies declare.
/// </summary>
internal sealed class TemplateExpander
{
    private static readonly string[] ReservedNames = ["if", "else", "end"];

    private readonly BoundProgram program;

    private TemplateExpander(BoundProgram program)
    {
        this.program = program;
    }

    private DiagnosticBag Diagnostics => program.Diagnostics;

    /// <summary>What a template needs: found once in its body.</summary>
    private sealed class Info
    {
        /// <summary>The number of uses of each parameter.</summary>
        public Dictionary<string, int> Uses { get; } = [];

        /// <summary>The names that the body declares (<c>let</c>, <c>if let</c>, <c>for let</c>, <c>filter</c>).</summary>
        public HashSet<string> Declared { get; } = [];

        /// <summary>The names of the declarations, in the order of the body.</summary>
        public List<Identifier> Declarations { get; } = [];
    }

    /// <summary>Checks the templates.</summary>
    public static void Expand(BoundProgram program)
        => new TemplateExpander(program).Run();

    private void Run()
    {
        var all = program.Templates.Values.Concat(program.All.SelectMany(x => x.Templates)).ToList();
        CheckNames();
        foreach (var template in all)
            _ = Analyze(template);
    }

    // ------------------------------------------------------------------------ declarations

    private void CheckNames()
    {
        foreach (var template in program.Templates.Values)
            CheckName(template);
        foreach (var symbol in program.All)
        {
            var names = new HashSet<string>();
            foreach (var template in symbol.Templates)
            {
                CheckName(template);
                if (!names.Add(template.Name.Text))
                    Diagnostics.Error(DiagnosticCodes.Redefinition, template.Name,
                        $"Redefinition of template `{template.Display}` in {symbol.KindName} {symbol.Name.Text}.");
            }
        }
    }

    private void CheckName(BoundTemplate template)
    {
        if (ReservedNames.Contains(template.Name.Text))
            Diagnostics.Error(DiagnosticCodes.InvalidForm, template.Name,
                $"`{template.Name.Text}` can't be the name of a template: `#{template.Name.Text}` is a pragma.");
    }

    /// <summary>Finds the uses of the parameters and the declared names of the body.</summary>
    private Info Analyze(BoundTemplate template)
    {
        var info = new Info();
        var parameters = new HashSet<string>();
        var reserved = new HashSet<string>();
        foreach (var parameter in template.Parameters)
        {
            if (parameter.Text == "$game" || parameter.Text.StartsWith("$_", StringComparison.Ordinal))
            {
                Diagnostics.Error(DiagnosticCodes.Variable, parameter, $"Cannot use reserved variable `{parameter.Text}` as an argument.");
                _ = reserved.Add(parameter.Text);
            }
            if (!parameters.Add(parameter.Text))
                Diagnostics.Error(DiagnosticCodes.Variable, parameter, $"The template `{template.Display}` has the argument `{parameter.Text}` twice.");
            info.Uses[parameter.Text] = 0;
        }
        foreach (var statement in template.Body.Statements)
            Walk(statement, info);
        // the variables of the func or step can't be declared again, as in a func
        foreach (var name in info.Declarations.Where(x => Validator.ImplicitVariables.Contains(x.Text)))
            Diagnostics.Error(DiagnosticCodes.Variable, name, $"Cannot redefine variable {name.Text}");
        foreach (var parameter in template.Parameters)
        {
            if (reserved.Contains(parameter.Text))
                continue;
            if (info.Declared.Contains(parameter.Text))
                Diagnostics.Error(DiagnosticCodes.Variable, parameter,
                    $"The argument `{parameter.Text}` of the template `{template.Display}` is declared again in its body.");
            else if (info.Uses[parameter.Text] == 0)
                Diagnostics.Error(DiagnosticCodes.Variable, parameter,
                    $"The argument `{parameter.Text}` of the template `{template.Display}` is never used.");
        }
        return info;
    }

    private static void Walk(IBoundStatement node, Info info)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (node)
        {
            case BoundVariable variable:
                if (info.Uses.TryGetValue(variable.Name.Text, out var uses))
                    info.Uses[variable.Name.Text] = uses + 1;
                break;
            case BoundNotify notify when notify.Variable is { } variable:
                if (info.Uses.TryGetValue(variable.Name.Text, out var count))
                    info.Uses[variable.Name.Text] = count + 1;
                break;
            case BoundLet let:
                Declare(let.Name, info);
                break;
            case BoundIfLet ifLet:
                Declare(ifLet.Name, info);
                break;
            case BoundFor @for:
                Declare(@for.Name, info);
                break;
            case BoundPipe pipe:
                foreach (var call in pipe.Right)
                    if (call.Name.Text == "filter" && call.Args.Count > 0 && call.Args[0] is BoundVariable variable)
                        Declare(variable.Name, info);
                break;
        }
        foreach (var (child, _) in Children(node))
            Walk(child, info);
    }

    private static void Declare(Identifier name, Info info)
    {
        // `$_` is the discard; a `let $game` is reported with its name
        if (name.Text is "$_" or "$game")
            return;
        _ = info.Declared.Add(name.Text);
        info.Declarations.Add(name);
    }

    /// <summary>The children of a node; <c>true</c> for the statements of a block.</summary>
    private static IEnumerable<(IBoundStatement Node, bool Statement)> Children(IBoundStatement node)
    {
        IEnumerable<(IBoundStatement, bool)> Expressions(params IBoundStatement?[] nodes)
            => nodes.Where(x => x is not null).Select(x => (x!, false));
        return node switch
        {
            BoundBlock x => x.Statements.Select(y => (y, true)),
            BoundSpawnVoting x => Expressions([.. x.With.Values]),
            BoundSpawnSequence x => Expressions(x.Value),
            BoundNotifyCharacters x => Expressions(x.Value),
            BoundConditional x => Expressions(x.Expression).Concat(x.Success.Concat(x.Fail).Select(y => (y, true))),
            BoundIfLet x => Expressions(x.Value, x.Success, x.Fail),
            BoundIf x => Expressions(x.Expression, x.Success, x.Fail),
            BoundFor x => Expressions(x.Value, x.Loop),
            BoundLet x => Expressions(x.Value),
            BoundPipe x => Expressions([x.Left, .. x.Right.SelectMany(y => y.Args)]),
            BoundComparison x => Expressions(x.Left, x.Right),
            BoundIn x => Expressions(x.Left, x.Right),
            BoundBinary x => Expressions(x.Left, x.Right),
            BoundNot x => Expressions(x.Value),
            BoundNegate x => Expressions(x.Value),
            BoundCollection x => Expressions([.. x.Values]),
            BoundCall x => Expressions([.. x.Values]),
            BoundArgument x => Expressions(x.Value),
            _ => [],
        };
    }
}
