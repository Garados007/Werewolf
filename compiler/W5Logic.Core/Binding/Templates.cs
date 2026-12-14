namespace W5Logic.Binding;

/// <summary>
/// The names of the variables that the compiler creates for the inlined template functions:
/// <c>$name'number</c>. A <c>'</c> can't be part of a name in the sources, so these names never
/// clash with the variables of the logic.
/// </summary>
internal static class CompilerNames
{
    public static string Create(string name, int number)
        => FormattableString.Invariant($"{name}'{number}");

    public static bool IsGenerated(string name) => name.IndexOf('\'') >= 0;

    /// <summary>The name as written in the sources (for the messages).</summary>
    public static string Display(string name)
        => IsGenerated(name) ? name.Substring(0, name.IndexOf('\'')) : name;

    /// <summary>
    /// The base of the C# name of a declared compiler variable (without <c>@</c>):
    /// <c>_t_name</c>. The names of the logic can't start with <c>_</c> (<c>$_x</c> is reserved).
    /// </summary>
    public static string CSharp(string name) => "_t_" + Display(name).Substring(1);

    /// <summary>
    /// The C# name of a compiler variable that is not declared by a <c>let</c>, <c>if let</c> or
    /// <c>for let</c> (the variable of a <c>filter</c>): unique with the number of its name.
    /// </summary>
    public static string CSharpUnique(string name)
        => CSharp(name) + "_" + name.Substring(name.IndexOf('\'') + 1);
}

/// <summary>
/// Inlines the template functions (<c>template func name($a) { ... }</c>, called as
/// <c>#name(...)</c>, issue #102) before the types are checked:
/// <list type="bullet">
/// <item>A name is looked up in the element of the call, then in its bases (the closest one
/// first; on the same distance the first listed base), then at the root. A call in a template
/// is looked up from the place of the template.</item>
/// <item>A call is replaced by the body. Every argument is computed exactly once into a
/// temporary variable at the start, in the order of the arguments in the call, even if the body
/// doesn't use it. A literal, a name or a variable is copied to each use instead, unless an
/// argument with an effect (it changes the game, takes random numbers or assigns a variable; see
/// <see cref="HasEffect"/>) assigns that variable. The variables that the body declares get
/// names that only the compiler can create (<see cref="CompilerNames"/>), so they never assign
/// or hide a variable of the caller; the other variables of the body are the ones of the place
/// of the call (<c>$this</c>, <c>$target</c>, ...).</item>
/// <item>A body of one expression without temporary variables replaces the call; otherwise the
/// call becomes a <see cref="BoundBlockExpression"/>. A body with a <c>spawn</c>,
/// <c>notify</c> or <c>#if</c> statement can only be called as a statement.</item>
/// <item>A pipe call <c>collection | #name(b)</c> is a loop that calls <c>#name(x, b)</c> for each
/// element <c>x</c> (see <see cref="Map"/>).</item>
/// <item>The inlined nodes keep their place in the template, with the call trace
/// (<see cref="TemplateTrace"/>): the diagnostics name the calls, and the <c>#line</c>
/// directives map the statements of the body to the template.</item>
/// </list>
/// The templates are checked once where they are declared: their names and parameters, unused
/// parameters, the calls in their bodies and calls in a loop.
/// </summary>
internal sealed class TemplateExpander
{
    /// <summary>The most calls that are inlined in one compilation (a guard against nesting
    /// that grows exponentially).</summary>
    private const int MaxExpansions = 10000;

    private static readonly string[] ReservedNames = ["if", "else", "end"];

    private readonly BoundProgram program;

    private readonly Dictionary<BoundTemplate, Info> infos = [];

    private int counter;

    private int expansions;

    private bool limitReported;

    /// <summary>Calls that were left without a reported error (a bug of the expander).</summary>
    private int silentFailures;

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

        /// <summary>The parameters that are used as the id of a <c>notify</c> (a variable).</summary>
        public HashSet<string> NeedsVariable { get; } = [];

        /// <summary>The names that the body declares (<c>let</c>, <c>if let</c>, <c>for let</c>, <c>filter</c>).</summary>
        public HashSet<string> Declared { get; } = [];

        /// <summary>The names of the declarations, in the order of the body.</summary>
        public List<Identifier> Declarations { get; } = [];

        /// <summary>The calls in the body; <c>Statement</c>: the call is a statement of the body.</summary>
        public List<(BoundTemplateCall Call, bool Statement)> Calls { get; } = [];

        /// <summary>The first statement of the body that needs a statement position (<c>spawn</c>, ...).</summary>
        public string? OwnStatementOnly { get; set; }

        /// <summary>The template has errors: its calls are not inlined.</summary>
        public bool HasErrors { get; set; }

        /// <summary>The template calls itself (directly or through other templates).</summary>
        public bool InCycle { get; set; }

        /// <summary><see cref="StatementOnly"/> is computed.</summary>
        public bool StatementOnlyDone { get; set; }

        public string? StatementOnly { get; set; }

        /// <summary>The templates of the calls in the body (in the order of the calls; <c>null</c> if not found).</summary>
        public List<BoundTemplate?> Targets { get; } = [];
    }

    /// <summary>The place of the inlined nodes and how their variables are replaced.</summary>
    private sealed class Env(Symbol? scope, TemplateTrace? trace, Dictionary<string, Func<Location?, IBoundExpression>>? parameters, Dictionary<string, string>? renames, bool report)
    {
        /// <summary>The element whose templates are visible; <c>null</c> at the root.</summary>
        public Symbol? Scope { get; } = scope;

        /// <summary>The call that inlines the nodes; <c>null</c> for the code of a func or step.</summary>
        public TemplateTrace? Trace { get; } = trace;

        /// <summary>The replacement of each parameter for a use at a place.</summary>
        public Dictionary<string, Func<Location?, IBoundExpression>>? Parameters { get; } = parameters;

        /// <summary>The compiler names of the declared variables.</summary>
        public Dictionary<string, string>? Renames { get; } = renames;

        /// <summary>Report the errors of the calls (they are reported once: in the code of the
        /// funcs and steps and where a template is declared).</summary>
        public bool Report { get; } = report;
    }

    /// <summary>Checks the templates and inlines the calls in the code of all elements.</summary>
    public static void Expand(BoundProgram program)
        => new TemplateExpander(program).Run();

    private void Run()
    {
        var all = program.Templates.Values.Concat(program.All.SelectMany(x => x.Templates)).ToList();
        CheckNames();
        foreach (var template in all)
            infos[template] = Analyze(template);
        foreach (var template in all)
            ResolveCalls(template);
        FindCycles(all);
        foreach (var template in all)
            CheckStatementCalls(template);
        CheckHiddenTemplates();

        foreach (var symbol in program.All)
        {
            if (symbol is CodeSymbol code)
                foreach (var func in code.Funcs)
                    ExpandBody(func.Body, symbol);
            if (symbol is SequenceSymbol sequence)
                foreach (var step in sequence.Steps)
                    ExpandBody(step.Body, symbol);
            if (symbol is EventSymbol @event)
                foreach (var step in @event.Targets.SelectMany(x => x.Steps))
                    ExpandBody(step.Body, symbol);
        }
        if (silentFailures > 0 && !Diagnostics.HasErrors)
            Diagnostics.Error(DiagnosticCodes.Internal, (Location?)null, "Internal compiler error: a template call was not inlined.");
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

    /// <summary>Finds the uses of the parameters, the declared names and the calls of the body.</summary>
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
                info.HasErrors = true;
                _ = reserved.Add(parameter.Text);
            }
            if (!parameters.Add(parameter.Text))
            {
                Diagnostics.Error(DiagnosticCodes.Variable, parameter, $"The template `{template.Display}` has the argument `{parameter.Text}` twice.");
                info.HasErrors = true;
            }
            info.Uses[parameter.Text] = 0;
        }
        foreach (var statement in template.Body.Statements)
        {
            info.OwnStatementOnly ??= StatementKind(statement);
            Walk(statement, true, info);
        }
        // the variables of the func or step can't be declared again, as in a func
        foreach (var name in info.Declarations.Where(x => Validator.ImplicitVariables.Contains(x.Text)))
        {
            Diagnostics.Error(DiagnosticCodes.Variable, name, $"Cannot redefine variable {name.Text}");
            info.HasErrors = true;
        }
        foreach (var parameter in template.Parameters)
        {
            if (reserved.Contains(parameter.Text))
                continue;
            if (info.Declared.Contains(parameter.Text))
            {
                Diagnostics.Error(DiagnosticCodes.Variable, parameter,
                    $"The argument `{parameter.Text}` of the template `{template.Display}` is declared again in its body.");
                info.HasErrors = true;
            }
            else if (info.Uses[parameter.Text] == 0)
            {
                Diagnostics.Error(DiagnosticCodes.Variable, parameter,
                    $"The argument `{parameter.Text}` of the template `{template.Display}` is never used.");
                info.HasErrors = true;
            }
        }
        return info;
    }

    /// <summary>The statements that need a statement position (they are no expressions).</summary>
    private static string? StatementKind(IBoundStatement statement) => statement switch
    {
        BoundSpawnVoting or BoundSpawnSequence or BoundSpawnEvent => "spawn",
        BoundNotify or BoundNotifyCharacters => "notify",
        BoundConditional => "#if",
        _ => null,
    };

    private static void Walk(IBoundStatement node, bool statement, Info info)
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
                {
                    info.Uses[variable.Name.Text] = count + 1;
                    _ = info.NeedsVariable.Add(variable.Name.Text);
                }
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
            case BoundTemplateCall call:
                info.Calls.Add((call, statement));
                break;
        }
        foreach (var (child, isStatement) in Children(node))
            Walk(child, isStatement, info);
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
            BoundTemplateCall x => Expressions([.. x.Args]),
            BoundBlockExpression x => Expressions(x.Block),
            _ => [],
        };
    }

    private static bool HasCall(IBoundStatement node)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        return node is BoundTemplateCall || Children(node).Any(x => HasCall(x.Node));
    }

    /// <summary>Reports the calls in the body of a template that are not found or have wrong arguments.</summary>
    private void ResolveCalls(BoundTemplate template)
    {
        var info = infos[template];
        foreach (var (call, _) in info.Calls)
        {
            var target = Resolve(call.Name.Text, template.Owner);
            info.Targets.Add(target);
            if (target is null)
            {
                Diagnostics.Error(DiagnosticCodes.UnknownReference, call.Name, $"Template `{call.Display}` not defined.");
                info.HasErrors = true;
            }
            else if (Match(target, call.Args, call.Piped, call.Location, report: true) is null)
                info.HasErrors = true;
        }
    }

    /// <summary>
    /// A step of <see cref="FindCycles"/>: enter <see cref="Template"/> (through the call
    /// <see cref="Call"/>, <c>null</c> for a start) or, with <see cref="Finish"/>, leave it.
    /// </summary>
    private readonly record struct CycleStep(BoundTemplate Template, bool Finish, BoundTemplateCall? Call);

    /// <summary>
    /// Reports the calls that close a loop of calls: a depth-first search over the calls in the
    /// order of the templates and of the calls in their bodies. The steps are kept on a stack on
    /// the heap, so a long chain of calls can't overflow the stack of the thread.
    /// </summary>
    private void FindCycles(List<BoundTemplate> all)
    {
        // entered: on the path or finished; finished: all calls of the template are searched
        var entered = new HashSet<BoundTemplate>();
        var finished = new HashSet<BoundTemplate>();
        var path = new List<BoundTemplate>();
        var steps = new Stack<CycleStep>();
        for (var i = all.Count - 1; i >= 0; i--)
            steps.Push(new CycleStep(all[i], Finish: false, Call: null));
        while (steps.Count > 0)
        {
            var step = steps.Pop();
            var template = step.Template;
            if (step.Finish)
            {
                _ = finished.Add(template);
                path.RemoveAt(path.Count - 1);
                continue;
            }
            if (entered.Contains(template))
            {
                if (!finished.Contains(template) && step.Call is { } call)
                {
                    var cycle = path.Skip(path.IndexOf(template)).ToList();
                    foreach (var member in cycle)
                        infos[member].InCycle = true;
                    Diagnostics.Error(DiagnosticCodes.Call, call.Location,
                        $"The template `{template.Display}` calls itself: {string.Join(" -> ", cycle.Append(template).Select(x => $"`{x.Display}`"))}.");
                }
                continue;
            }
            _ = entered.Add(template);
            path.Add(template);
            steps.Push(step with { Finish = true });
            // the calls are searched in their order: the first one is on the top
            var info = infos[template];
            for (var i = info.Calls.Count - 1; i >= 0; i--)
                if (info.Targets[i] is { } target)
                    steps.Push(new CycleStep(target, Finish: false, info.Calls[i].Call));
        }
    }

    /// <summary>
    /// Warns about a template that has the name of a template that the code of a base calls: the
    /// code of the base keeps calling its own one (the lookup starts where the code is written).
    /// </summary>
    private void CheckHiddenTemplates()
    {
        var calls = new Dictionary<Symbol, HashSet<string>>();
        foreach (var symbol in program.All)
        {
            var names = new HashSet<string>();
            IEnumerable<BoundBlock> bodies = [];
            if (symbol is CodeSymbol code)
                bodies = bodies.Concat(code.Funcs.Select(x => x.Body));
            if (symbol is SequenceSymbol sequence)
                bodies = bodies.Concat(sequence.Steps.Select(x => x.Body));
            if (symbol is EventSymbol @event)
                bodies = bodies.Concat(@event.Targets.SelectMany(x => x.Steps).Select(x => x.Body));
            foreach (var body in bodies)
                CalledNames(body, names);
            foreach (var template in symbol.Templates)
                names.UnionWith(infos[template].Calls.Select(x => x.Call.Name.Text));
            calls[symbol] = names;
        }
        foreach (var symbol in program.All)
        {
            var table = program.Table(symbol.Kind);
            foreach (var template in symbol.Templates)
            {
                var visited = new HashSet<Symbol> { symbol };
                var queue = new Queue<Symbol>(symbol.Bases.Select(x => table.TryGetValue(x.Text, out var y) ? y : null).OfType<Symbol>());
                while (queue.Count > 0)
                {
                    var @base = queue.Dequeue();
                    if (!visited.Add(@base))
                        continue;
                    if (calls.TryGetValue(@base, out var names) && names.Contains(template.Name.Text)
                        && Resolve(template.Name.Text, @base) is { } hidden)
                    {
                        Diagnostics.Warning(DiagnosticCodes.Redefinition, template.Name,
                            $"`{template.Display}` doesn't change the code of {@base.KindName} {@base.Name.Text}: it keeps calling {(hidden.Owner is { } owner ? $"the template of {owner.KindName} {owner.Name.Text}" : "the template at the root")} (a call looks for the template where the code is written).");
                        break;
                    }
                    foreach (var next in @base.Bases)
                        if (table.TryGetValue(next.Text, out var nextSymbol))
                            queue.Enqueue(nextSymbol);
                }
            }
        }
    }

    private static void CalledNames(IBoundStatement node, HashSet<string> names)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        if (node is BoundTemplateCall call)
            _ = names.Add(call.Name.Text);
        foreach (var (child, _) in Children(node))
            CalledNames(child, names);
    }

    /// <summary>
    /// The first statement that needs a statement position in the body of a template or in the
    /// templates that it calls as a statement; <c>null</c> if it can be called in an expression.
    /// </summary>
    private string? StatementOnly(BoundTemplate template)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        var info = infos[template];
        if (info.StatementOnlyDone)
            return info.StatementOnly;
        info.StatementOnlyDone = true;
        info.StatementOnly = info.OwnStatementOnly;
        for (var i = 0; i < info.Calls.Count && info.StatementOnly is null; i++)
        {
            // a call that is a statement of the body: its statements are statements of the body
            // (a pipe call is a loop: its body is a statement of the loop)
            if (info.Calls[i].Statement && !info.Calls[i].Call.Piped && template.Body.Statements.Contains(info.Calls[i].Call)
                && info.Targets[i] is { } target && !infos[target].InCycle)
                info.StatementOnly = StatementOnly(target);
        }
        return info.StatementOnly;
    }

    private void CheckStatementCalls(BoundTemplate template)
    {
        var info = infos[template];
        for (var i = 0; i < info.Calls.Count; i++)
            if (!info.Calls[i].Statement && !info.Calls[i].Call.Piped && info.Targets[i] is { } target && !infos[target].InCycle
                && StatementOnly(target) is { } kind)
            {
                ReportStatementOnly(info.Calls[i].Call.Location, target, kind);
                info.HasErrors = true;
            }
    }

    private void ReportStatementOnly(Location? location, BoundTemplate target, string kind)
        => Diagnostics.Error(DiagnosticCodes.Call, location,
            $"The template `{target.Display}` can only be called as a statement: its body has a `{kind}` statement.");

    /// <summary>
    /// The template of a name: in the element, then in its bases (the closest one first, on the
    /// same distance the first listed one), then at the root.
    /// </summary>
    private BoundTemplate? Resolve(string name, Symbol? scope)
    {
        if (scope is not null)
        {
            var table = program.Table(scope.Kind);
            var visited = new HashSet<Symbol> { scope };
            var queue = new Queue<Symbol>();
            queue.Enqueue(scope);
            while (queue.Count > 0)
            {
                var symbol = queue.Dequeue();
                if (symbol.Templates.Find(x => x.Name.Text == name) is { } found)
                    return found;
                foreach (var @base in symbol.Bases)
                    if (table.TryGetValue(@base.Text, out var baseSymbol) && visited.Add(baseSymbol))
                        queue.Enqueue(baseSymbol);
            }
        }
        return program.Templates.TryGetValue(name, out var global) ? global : null;
    }

    /// <summary>
    /// The value of each parameter: the positional arguments in order, then the named ones
    /// (<c>name = value</c> for the parameter <c>$name</c>); <c>null</c> if they don't fit.
    /// </summary>
    /// <param name="piped">the first argument is an element of the collection before the <c>|</c>: an error about it is reported at the call</param>
    private IBoundExpression[]? Match(BoundTemplate template, List<BoundArgument> args, bool piped, Location? call, bool report)
    {
        var values = new IBoundExpression?[template.Parameters.Count];
        var ok = true;
        void Error(ISourceNode? node, string message)
        {
            ok = false;
            if (report)
                Diagnostics.Error(DiagnosticCodes.Call, node?.Location ?? call, message);
        }
        var position = 0;
        var named = false;
        foreach (var arg in args)
        {
            if (arg.Value is null)
            {
                ok = false;
                continue;
            }
            if (arg.Name is null)
            {
                if (named)
                    Error(arg, "A positional argument can't follow a named argument.");
                else if (position >= values.Length)
                    Error(piped && arg == args[0] ? null : arg, $"`{template.Display}` takes {values.Length} argument{(values.Length == 1 ? "" : "s")}.");
                else
                    values[position++] = arg.Value;
                continue;
            }
            named = true;
            var index = -1;
            for (var i = 0; i < template.Parameters.Count; i++)
                if (template.Parameters[i].Text == "$" + arg.Name.Text)
                    index = i;
            if (index < 0)
                Error(arg.Name, template.Parameters.Count == 0
                    ? $"`{template.Display}` takes no arguments."
                    : $"`{template.Display}` has no argument `{arg.Name.Text}`. Arguments: {string.Join(", ", template.Parameters.Select(x => $"`{x.Text.Substring(1)}`"))}");
            else if (values[index] is not null)
                Error(arg.Name, $"The argument `{arg.Name.Text}` is given twice.");
            else
                values[index] = arg.Value;
        }
        for (var i = 0; i < values.Length; i++)
            if (values[i] is null && ok)
                Error(null, $"The argument `{template.Parameters[i].Text.Substring(1)}` of `{template.Display}` is missing.");
        return ok ? [.. values.Select(x => x!)] : null;
    }

    // ------------------------------------------------------------------------ inlining

    /// <summary>Inlines the calls in the statements of a func or step body (the block stays).</summary>
    private void ExpandBody(BoundBlock body, Symbol scope)
    {
        var env = new Env(scope, null, null, null, report: true);
        for (var i = 0; i < body.Statements.Count; i++)
            if (HasCall(body.Statements[i]))
                body.Statements[i] = Rewrite(body.Statements[i], env, statement: true);
    }

    private static Location? Loc(Location? location, Env env)
        => env.Trace is null ? location : location?.WithTrace(env.Trace);

    private static Identifier Id(Identifier id, Env env)
        => env.Trace is null ? id : new Identifier(id.Text, Loc(id.Location, env), id.Token);

    /// <summary>A name of a variable: the compiler name if the template declares it.</summary>
    private static Identifier Var(Identifier id, Env env)
        => env.Renames is not null && env.Renames.TryGetValue(id.Text, out var name)
            ? new Identifier(name, Loc(id.Location, env), id.Token)
            : Id(id, env);

    private IBoundExpression? Expr(IBoundExpression? node, Env env)
        => node is null ? null : (IBoundExpression)Rewrite(node, env, statement: false);

    private BoundBlock? Block(BoundBlock? block, Env env)
    {
        if (block is null)
            return null;
        var result = new BoundBlock { Syntax = block.Syntax, Location = Loc(block.Location, env) };
        result.Statements.AddRange(block.Statements.Select(x => Rewrite(x, env, statement: true)));
        return result;
    }

    private BoundArgument Argument(BoundArgument arg, Env env) => new()
    {
        Syntax = arg.Syntax,
        Location = Loc(arg.Location, env),
        Name = arg.Name is null ? null : Id(arg.Name, env),
        Value = Expr(arg.Value, env),
    };

    /// <summary>
    /// A copy of a node with the calls inlined, the parameters replaced, the declared variables
    /// renamed and the places with the call trace (see <see cref="Env"/>).
    /// </summary>
    private IBoundStatement Rewrite(IBoundStatement node, Env env, bool statement)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        var location = Loc(node.Location, env);
        var syntax = (node as BoundNode)?.Syntax;
        switch (node)
        {
            case BoundTemplateCall x:
                return Expand(x, env, statement);
            case BoundVariable x:
                if (env.Parameters is not null && env.Parameters.TryGetValue(x.Name.Text, out var parameter))
                    return parameter(location);
                return new BoundVariable { Syntax = syntax, Location = location, Name = Var(x.Name, env) };
            case BoundBlock x:
                return Block(x, env)!;
            case BoundBlockExpression x:
                return new BoundBlockExpression { Syntax = syntax, Location = location, Block = Block(x.Block, env)! };
            case BoundSpawnVoting x:
            {
                var result = new BoundSpawnVoting { Syntax = syntax, Location = location, Name = Id(x.Name, env) };
                foreach (var (name, value) in x.With)
                    result.With.Add(name, Expr(value, env)!);
                return result;
            }
            case BoundSpawnSequence x:
                return new BoundSpawnSequence { Syntax = syntax, Location = location, Name = Id(x.Name, env), Value = Expr(x.Value, env) };
            case BoundSpawnEvent:
                return new BoundSpawnEvent { Syntax = syntax, Location = location };
            case BoundNotifyCharacters x:
                return new BoundNotifyCharacters { Syntax = syntax, Location = location, Name = Id(x.Name, env), Value = Expr(x.Value, env) };
            case BoundNotify x:
            {
                var variable = x.Variable is null ? null : (BoundVariable)Rewrite(x.Variable, env, statement: false);
                return new BoundNotify
                {
                    Syntax = syntax,
                    Location = location,
                    Sequence = x.Sequence is null ? null : Id(x.Sequence, env),
                    Name = variable?.Name ?? Id(x.Name, env),
                    Variable = variable,
                };
            }
            case BoundConditional x:
            {
                var result = new BoundConditional { Syntax = syntax, Location = location, Expression = Expr(x.Expression, env) };
                result.Success.AddRange(x.Success.Select(y => Rewrite(y, env, statement: true)));
                result.Fail.AddRange(x.Fail.Select(y => Rewrite(y, env, statement: true)));
                return result;
            }
            case BoundIfLet x:
                return new BoundIfLet
                {
                    Syntax = syntax,
                    Location = location,
                    Name = Var(x.Name, env),
                    Value = Expr(x.Value, env),
                    Success = Block(x.Success, env),
                    Fail = Block(x.Fail, env),
                };
            case BoundIf x:
                return new BoundIf
                {
                    Syntax = syntax,
                    Location = location,
                    Expression = Expr(x.Expression, env),
                    Success = Block(x.Success, env),
                    Fail = Block(x.Fail, env),
                };
            case BoundFor x:
                return new BoundFor
                {
                    Syntax = syntax,
                    Location = location,
                    Name = Var(x.Name, env),
                    Value = Expr(x.Value, env),
                    Loop = Block(x.Loop, env),
                    Template = x.Template,
                };
            case BoundLet x:
                return new BoundLet { Syntax = syntax, Location = location, Name = Var(x.Name, env), Value = Expr(x.Value, env), IsTemporary = x.IsTemporary };
            case BoundPipe x:
            {
                var result = new BoundPipe { Syntax = syntax, Location = location, Left = Expr(x.Left, env) };
                foreach (var call in x.Right)
                {
                    var copy = new BoundPipeCall { Syntax = call.Syntax, Location = Loc(call.Location, env), Name = Id(call.Name, env) };
                    copy.Args.AddRange(call.Args.Select(y => Expr(y, env)!));
                    result.Right.Add(copy);
                }
                return result;
            }
            case BoundComparison x:
                return new BoundComparison { Syntax = syntax, Location = location, Left = Expr(x.Left, env), Op = x.Op, Right = Expr(x.Right, env) };
            case BoundIn x:
                return new BoundIn { Syntax = syntax, Location = location, Left = Expr(x.Left, env), Right = Expr(x.Right, env) };
            case BoundBinary x:
                return new BoundBinary { Syntax = syntax, Location = location, Left = Expr(x.Left, env), Op = x.Op, Right = Expr(x.Right, env) };
            case BoundNot x:
                return new BoundNot { Syntax = syntax, Location = location, Value = Expr(x.Value, env) };
            case BoundNegate x:
                return new BoundNegate { Syntax = syntax, Location = location, Value = Expr(x.Value, env) };
            case BoundCollection x:
            {
                var result = new BoundCollection { Syntax = syntax, Location = location };
                result.Values.AddRange(x.Values.Select(y => Expr(y, env)!));
                return result;
            }
            case BoundCall x:
            {
                var result = new BoundCall { Syntax = syntax, Location = location, Name = Id(x.Name, env) };
                result.Values.AddRange(x.Values.Select(y => Argument(y, env)));
                return result;
            }
            case BoundArgument x:
                return Argument(x, env);
            case BoundGlobal x:
                return new BoundGlobal { Syntax = syntax, Location = location, Name = Id(x.Name, env) };
            case BoundName x:
                return new BoundName { Syntax = syntax, Location = location, Name = Id(x.Name, env) };
            case BoundTypedName x:
                return new BoundTypedName { Syntax = syntax, Location = location, Type = x.Type, Name = Id(x.Name, env) };
            case BoundBool x:
                return new BoundBool { Syntax = syntax, Location = location, Value = x.Value };
            case BoundString x:
                return new BoundString { Syntax = syntax, Location = location, Value = Id(x.Value, env) };
            case BoundInteger x:
                return new BoundInteger { Syntax = syntax, Location = location, Value = Id(x.Value, env) };
            default:
                throw new InvalidOperationException($"Unexpected node {node.GetType().Name}");
        }
    }

    /// <summary>
    /// The expression has an effect: a function that changes the game or takes random numbers
    /// (<see cref="Functions.IEffectFunction"/>), a <c>let</c>, <c>spawn</c> or <c>notify</c>.
    /// </summary>
    private static bool HasEffect(IBoundStatement node)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        var own = node switch
        {
            BoundCall x => x.Function is Functions.IEffectFunction f && f.HasEffect(x.Values.Count),
            BoundPipe x => x.Right.Any(y => y.Function is Functions.IEffectFunction f && f.HasEffect(y.Args.Count)),
            BoundLet or BoundSpawnVoting or BoundSpawnSequence or BoundSpawnEvent
                or BoundNotify or BoundNotifyCharacters or BoundConditional or BoundTemplateCall => true,
            _ => false,
        };
        return own || Children(node).Any(x => HasEffect(x.Node));
    }

    /// <summary>The variables that a <c>let</c> in the expression assigns.</summary>
    private static void Assigned(IBoundStatement node, HashSet<string> names)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        if (node is BoundLet let)
            _ = names.Add(let.Name.Text);
        foreach (var (child, _) in Children(node))
            Assigned(child, names);
    }

    /// <summary>The expression reads one of the variables.</summary>
    private static bool Reads(IBoundStatement node, HashSet<string> names)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        return (node is BoundVariable variable && names.Contains(variable.Name.Text))
            || (node is BoundNotify { Variable: { } id } && names.Contains(id.Name.Text))
            || Children(node).Any(x => Reads(x.Node, names));
    }

    /// <summary>A value that can be copied to each use: computing it has no effect.</summary>
    private static bool IsAtom(IBoundExpression value)
        => value is BoundVariable or BoundName or BoundTypedName or BoundBool or BoundString or BoundInteger;

    /// <summary>A call that is left: it has errors.</summary>
    private BoundTemplateCall Failed(BoundTemplateCall call, Location? location, List<BoundArgument> args, Env env)
    {
        if (!env.Report && !Diagnostics.HasErrors)
            silentFailures++;
        var result = new BoundTemplateCall { Syntax = call.Syntax, Location = location, Name = Id(call.Name, env), Piped = call.Piped };
        result.Args.AddRange(args);
        return result;
    }

    /// <summary>
    /// The body of the template of a call with its arguments (see <see cref="TemplateExpander"/>);
    /// a pipe call is a loop over the value before the <c>|</c> (see <see cref="Map"/>).
    /// </summary>
    private IBoundExpression Expand(BoundTemplateCall call, Env env, bool statement)
    {
        var location = Loc(call.Location, env);
        // the arguments belong to the place of the call: inlined there
        var args = call.Args.Select(x => Argument(x, env)).ToList();
        return call.Piped ? Map(call, location, args, env) : Inline(call, location, args, env, statement);
    }

    /// <summary>
    /// <c>value | #t(b)</c> maps each element of the collection <c>value</c>: it is the loop
    /// <c>for let $item'n = value { #t($item'n, b) }</c>. The loop variable has a name that only
    /// the compiler can create; the other arguments are computed for each element, like the
    /// arguments of a call in the loop. With a value the loop is the collection of the values,
    /// otherwise a statement.
    /// </summary>
    private BoundFor Map(BoundTemplateCall call, Location? location, List<BoundArgument> args, Env env)
    {
        var item = CompilerNames.Create("$item", ++counter);
        var collection = args[0];
        var element = new BoundArgument
        {
            Syntax = collection.Syntax,
            Location = collection.Location,
            Value = new BoundVariable { Location = collection.Location, Name = new Identifier(item, collection.Location) },
        };
        var loop = new BoundBlock { Syntax = call.Syntax, Location = location };
        loop.Statements.Add(Inline(call, location, [element, .. args.Skip(1)], env, statement: true));
        return new BoundFor
        {
            Syntax = call.Syntax,
            Location = location,
            Name = new Identifier(item, location),
            Value = collection.Value,
            Loop = loop,
            Template = call.Display,
        };
    }

    /// <summary>The body of the template of a call with its arguments.</summary>
    private IBoundExpression Inline(BoundTemplateCall call, Location? location, List<BoundArgument> args, Env env, bool statement)
    {
        var template = Resolve(call.Name.Text, env.Scope);
        if (template is null)
        {
            if (env.Report)
                Diagnostics.Error(DiagnosticCodes.UnknownReference, Id(call.Name, env), $"Template `{call.Display}` not defined.");
            return Failed(call, location, args, env);
        }
        var info = infos[template];
        if (info.HasErrors || info.InCycle)
            return Failed(call, location, args, env);
        if (!statement && StatementOnly(template) is { } kind)
        {
            if (env.Report)
                ReportStatementOnly(location, template, kind);
            return Failed(call, location, args, env);
        }
        if (Match(template, args, call.Piped, location, env.Report) is not { } values)
            return Failed(call, location, args, env);
        if (++expansions > MaxExpansions)
        {
            if (!limitReported)
                Diagnostics.Error(DiagnosticCodes.Call, location,
                    $"Too many template calls to inline (more than {MaxExpansions}); the templates call each other too often.");
            limitReported = true;
            return Failed(call, location, args, env);
        }

        // every argument is computed exactly once, at the start, in the order of the call. A
        // literal, name or variable is copied to its uses instead: that can't be told apart,
        // unless another argument assigns the variable.
        var assigned = new HashSet<string>();
        foreach (var value in values)
            if (HasEffect(value))
                Assigned(value, assigned);
        var temporary = new bool[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            var copy = info.NeedsVariable.Contains(template.Parameters[i].Text) ? values[i] is BoundVariable : IsAtom(values[i]);
            temporary[i] = !copy || (assigned.Count > 0 && Reads(values[i], assigned));
        }
        var temporaries = new List<IBoundStatement>();
        var parameters = new Dictionary<string, Func<Location?, IBoundExpression>>();
        // the parameters in the order of their arguments in the call
        var order = args
            .Select(arg => Array.FindIndex(values, x => ReferenceEquals(x, arg.Value)))
            .Where(x => x >= 0)
            .Distinct()
            .ToList();
        foreach (var i in order.Concat(Enumerable.Range(0, values.Length).Except(order)))
        {
            var name = template.Parameters[i].Text;
            var value = values[i];
            if (!temporary[i])
            {
                parameters[name] = _ => (IBoundExpression)Rewrite(value, new Env(env.Scope, null, null, null, report: false), statement: false);
                continue;
            }
            // computed once: `let $name'n = value;` at the start of the block
            var variable = CompilerNames.Create(name, ++counter);
            temporaries.Add(new BoundLet
            {
                Syntax = (value as BoundNode)?.Syntax,
                Location = value.Location,
                Name = new Identifier(variable, value.Location),
                Value = value,
                IsTemporary = true,
            });
            parameters[name] = place => new BoundVariable { Location = place, Name = new Identifier(variable, place) };
        }
        var renames = info.Declared.OrderBy(x => x, StringComparer.Ordinal).ToDictionary(x => x, x => CompilerNames.Create(x, ++counter));
        var inner = new Env(template.Owner, new TemplateTrace(template.Name.Text, location!), parameters, renames, report: false);
        var body = template.Body.Statements.Select(x => Rewrite(x, inner, statement: true)).ToList();
        if (temporaries.Count == 0 && body.Count == 1 && body[0] is IBoundExpression expression)
            return expression;
        var block = new BoundBlock { Syntax = template.Body.Syntax, Location = Loc(template.Body.Location, inner) };
        block.Statements.AddRange(temporaries);
        block.Statements.AddRange(body);
        return new BoundBlockExpression { Syntax = call.Syntax, Location = location, Block = block };
    }
}
