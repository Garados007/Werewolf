using W5Logic.Binding;

namespace W5Logic;

/// <summary>
/// The semantic checks: the inheritance, the funcs and steps of the elements with the types of
/// their code (see <see cref="BoundBlock"/>), the references and the scene order (<see cref="Flow"/>).
/// Writes the docs of the funcs if <c>docs</c> is given.
/// </summary>
internal sealed class Validator(BoundProgram data, Output? docs)
{
    /// <summary>
    /// The built-in variables (<c>@this</c>, <c>@target</c>, ...) that the funcs, steps and
    /// invariants get from the engine, with their names in the generated C#. Each func or step has
    /// only some of them (<see cref="Method"/>). They start with <c>@</c> like the built-in
    /// collections (<see cref="Functions.Registry.Globals"/>), so the two lists must not share a
    /// name; the variables of the code (<c>$x</c>) are free to use any name.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> BuiltinVariables = new Dictionary<string, string>
    {
        ["@game"] = "game",
        ["@this"] = "this",
        ["@target"] = "target",
        ["@participant"] = "character",
        ["@current"] = "current",
        ["@viewer"] = "viewer",
        ["@voter"] = "voter",
        ["@label"] = "label",
        ["@count"] = "count",
        ["@old"] = "old",
        ["@choice"] = "choice",
        ["@choices"] = "choices",
        ["@chosen_character"] = "character",
        ["@chosen_characters"] = "characters",
        ["@chosen_role"] = "role",
        ["@members"] = "winner",
        ["@phase"] = "phase",
        ["@scene"] = "scene",
        ["@game_running"] = "game_running",
        ["@game_over"] = "game_over",
        ["@win"] = "win",
        ["@pool"] = "pool",
    };

    /// <summary>
    /// Names of built-in variables whose <c>@</c> name differs: an unknown <c>$x</c> with one of
    /// these names points to the built-ins of the right, the others to <c>@x</c>.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> RenamedBuiltinVariables = new Dictionary<string, string[]>
    {
        ["$character"] = ["@chosen_character", "@participant"],
        ["$characters"] = ["@chosen_characters"],
        ["$winner"] = ["@members"],
    };

    /// <summary>
    /// The funcs that the invariants run through their built-ins (<c>seen_role</c>,
    /// <c>voters</c>, the debug form of a voting), the weight of a vote, which is computed
    /// whenever a voting is counted or sent, and the choice of the spare cards at the deal: like an
    /// invariant they only read the game.
    /// </summary>
    private static readonly HashSet<string> ReadOnlyFuncs = ["view", "can_vote", "can_view", "weight", "select_spares"];

    /// <summary>
    /// The funcs that can't change a role (<c>change_role</c>): the checks the engine asks while
    /// it decides what comes next, and the label hooks, which also run while a role change
    /// prepares the new role. The <c>func create</c> of a character is checked apart: the
    /// <c>create</c> of a voting may change roles.
    /// </summary>
    private static readonly HashSet<string> NoRoleChangeFuncs =
        ["check", "has_one", "winner", "enable", "run_on", "can_message", "voting_option", "targets", "valid_usage"];

    /// <summary>
    /// The variables of an invariant besides <c>@game</c>, with their types. Only an invariant
    /// has them, so only an invariant can't declare them again; other code may use the names.
    /// <c>@phase</c> and <c>@scene</c> are optional: the game has none before the start and
    /// after the end, and no scene between two scenes.
    /// </summary>
    public static readonly IReadOnlyList<(string Name, Binding.Type Type, string Doc)> InvariantVariables =
    [
        ("@phase", Binding.ValueType.Phase | Binding.ValueType.Optional,
            "The current phase; empty before the start and after the end of the game."),
        ("@scene", Binding.ValueType.Scene | Binding.ValueType.Optional,
            "The current scene; empty without a phase."),
        ("@game_running", Binding.ValueType.Bool,
            "True while a game runs; false before the first start and after the end."),
        ("@game_over", Binding.ValueType.Bool,
            "True if the results of a finished game are available; false before the first start and while a game runs."),
        ("@win", Binding.ValueType.WinType | Binding.ValueType.Optional,
            "The win condition that ended the game (compare it with `win Name`); empty while the game runs and when the game ended without one of the wins of the mode group."),
    ];

    private readonly BoundProgram data = data;

    private readonly Output? docs = docs;

    public IReadOnlyList<LogicDiagnostic> Validate()
    {
        // the checks use the members of the bases: the inheritance is resolved first if it has no
        // errors (resolving finds more, e.g. a `with` of a label redefined with another type)
        var count = data.Diagnostics.Items.Count;
        Binder.CheckInheritance(data);
        if (!data.Diagnostics.Items.Skip(count).Any(x => x.IsError))
            Binder.ResolveInheritance(data);

        RestrictNames(data.Phases, [
            new Method(this, "start", Binding.ValueType.Bool)
                .Doc(
                    """
                    Returns true if this is the current start phase. Exactly one phase has to return
                    true and all other ones has to return false. If this is not the case the mode is
                    not allowed to start in this configuration.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Phase),
            new Method(this, "next", Binding.ValueType.PhaseType)
                .Doc(
                    """
                    Returns the type of the next phase that will be executed after this one. There
                    is no need that the next phase has a scene that can be executed. The runner will
                    just ask for the next phase again. If during this process a phase is returned
                    twice and no executable scene could be found, the game is aborted and doesn't
                    count to any highscores. If you want to finish a game, you have to use the win
                    conditions. Win conditions are checked **before** any phase `next` call.
                    """)
                .Required()
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Phase),
            new Method(this, "background", Binding.ValueType.String)
                .Doc("The resource path to the background image for the current phase.")
                .Required()
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Phase),
            new Method(this, "theme", Binding.ValueType.String)
                .Doc("The current color theme for this phase. Must be in the rgb format '#abcdef'.")
                .Required()
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Phase),
        ]);
        RestrictNames(data.Scenes, [
            new Method(this, "enable", Binding.ValueType.Bool)
                .Doc(
                    """
                    Returns true if this scene belongs to the game, e.g. because a player has its
                    role. It is checked each time the phase reaches the scene, before `run_on`, so a
                    role a player gets during the game (`change_role`) brings its scenes along.
                    """)
                .Add("@game", Binding.ValueType.Mode),
            new Method(this, "run_on", Binding.ValueType.Bool)
                .Doc(
                    """
                    Checks if this scene can be executed right now. If not the game cycle will check
                    the next scene and so on.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Scene),
            new Method(this, "can_message", Binding.ValueType.Bool)
                .Doc(
                    """
                    Returns true if `@participant` can send a message in the current scene.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Scene)
                .Add("@participant", Binding.ValueType.Character),
            new Method(this, "start", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc("Executed everytime when this scene starts")
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Scene),
            new Method(this, "stop", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc(
                    """
                    Executed everytime when this scene is finished and transitioned to the next one.
                    This wont be executed if the game was finished in this scene.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Scene),
        ]);
        RestrictNames(data.Labels, [
            new Method(this, "view", Binding.ValueType.Bool)
                .Doc(
                    """
                    Returns true, if this label can be seen by `@viewer`. This label is attached to
                    the character `@current`. `@viewer` is empty for a guest: a user without a
                    character, e.g. someone who joined the lobby during a game or a player who opened
                    the game a second time as a guest. A guest may only see public knowledge.

                    The game master who doesn't play, and a dead player who is allowed to see all
                    roles, see every label; this method is never called for them.

                    This method is only available if target is set to `character`.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Label)
                .Add("@current", Binding.ValueType.Character)
                .Add("@viewer", Binding.ValueType.Character | Binding.ValueType.Optional),
            new Method(this, "attach_character", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc(
                    """
                    The action that is executed if this label is attached to the character
                    `@target`.

                    This method is only available if target is set to `character`.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Label)
                .Add("@target", Binding.ValueType.Character),
            new Method(this, "attach_phase", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc(
                    """
                    The action that is executed if this label is attached to the phase `@target`.

                    This method is only available if target is set to `phase`.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Label)
                .Add("@target", Binding.ValueType.Phase),
            new Method(this, "attach_scene", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc(
                    """
                    The action that is executed if this label is attached to the scene `@target`.

                    This method is only available if target is set to `scene`.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Label)
                .Add("@target", Binding.ValueType.Scene),
            new Method(this, "attach_voting", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc(
                    """
                    The action that is executed if this label is attached to the voting `@target`.

                    This method is only available if target is set to `voting`.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Label)
                .Add("@target", Binding.ValueType.Voting),
            new Method(this, "detach_character", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc(
                    """
                    The action that is executed if this label is detached from the character
                    `@target`.

                    This method is only available if target is set to `character`.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Label)
                .Add("@target", Binding.ValueType.Character),
            new Method(this, "detach_phase", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc(
                    """
                    The action that is executed if this label is detached from the phase `@target`.

                    This method is only available if target is set to `phase`.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Label)
                .Add("@target", Binding.ValueType.Phase),
            new Method(this, "detach_scene", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc(
                    """
                    The action that is executed if this label is detached from the scene `@target`.

                    This method is only available if target is set to `scene`.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Label)
                .Add("@target", Binding.ValueType.Scene),
            new Method(this, "detach_voting", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc(
                    """
                    The action that is executed if this label is detached from the voting `@target`.

                    This method is only available if target is set to `voting`.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Label)
                .Add("@target", Binding.ValueType.Voting),
        ]);
        RestrictNames(data.Characters, [
            new Method(this, "enable", Binding.ValueType.Bool)
                .Doc(
                    """
                    Returns true if the current character configuration is allowed and the game can
                    be start. This method is called for each character prototype that is a part of
                    the current game. Non selected characters are not checked.

                    If this method is not defined, the current configuration will always be
                    accepted.
                    """)
                .Add("@game", Binding.ValueType.Mode),
            new Method(this, "valid_usage", Binding.ValueType.Int)
                .Doc(
                    """
                    Similar to `enable` is this executed before the game to check if the
                    preconditions are met to start a game. This function is called everytime when
                    someone changes the current number of characters for this type. There is no
                    `@game` instance for this function and every method that rely on this cannot be
                    used; `setting(name)` reads the settings the lobby chose.

                    Returning a value differnet to `@count` is considered as an user error, will be
                    reported and the number will be changed to the returned one. `@old` will contain
                    the value before any change was done.
                    """)
                .Add("@count", Binding.ValueType.Int)
                .Add("@old", Binding.ValueType.Int),
            new Method(this, "create", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc(
                    """
                    Will be executed when this character is part of the game and the game starts.
                    At this point is this character always enabled.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Character),
            new Method(this, "select_spares", Binding.ValueType.CharacterType | Binding.ValueType.Collection)
                .Doc(
                    """
                    Chooses the spare cards of a role with `spare N;` at the deal. `@pool` has the
                    cards nobody has, shuffled; the deal takes the first N roles of the result that
                    are in `@pool`. Fewer than N: the game doesn't start and names the role. Without
                    this func the deal takes N random cards. It may only read the game (no random
                    numbers either: `@pool` is already shuffled); the players have no roles yet.
                    Without `spare N;` the func never runs.

                    ```
                    character Thief {
                        spare 2;
                        func select_spares { @pool | filter($r, has_not_faction($r, faction Wolves)) }
                    }
                    ```
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@pool", Binding.ValueType.CharacterType | Binding.ValueType.Collection),
            new Method(this, "view", Binding.ValueType.CharacterType)
                .Doc(
                    """
                    Returns the character type that is visible to the respective viewer. By default
                    this will return the current character type but you can specify this function to
                    overwrite this behavior and let them see a different character type. Can be used
                    to hide the character role from the player.

                    This function can be overwritten by the game rules `AllCanSeeRoleOfDead` and
                    `DeadCanSeeAllRoles`. The game master (if he has no character) and the character
                    itself can always see the true character type. Guests that just joined the lobby
                    can never see the real character.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Character)
                .Add("@viewer", Binding.ValueType.Character),
            new Method(this, "attach", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc("Will be executed if `@label` is added to this character.")
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Character)
                .Add("@label", Binding.ValueType.Label),
            new Method(this, "detach", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc("Will be executed if `@label` is removed from this character.")
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Character)
                .Add("@label", Binding.ValueType.Label),
        ]);
        RestrictNames(data.Votings, [
            new Method(this, "targets", Binding.ValueType.Character | Binding.ValueType.Collection)
                .Doc(
                    """
                    The list of character that are used as a target for this voting. Only used if
                    `target` is set to `each` or `multi_each`.

                    ```
                    voting VotingName {
                        target each;
                        // The list of all targets. For each one is a voting created that is
                        // assigned to only this character.
                        func targets { @character }
                    }
                    ```
                    """)
                .Add("@game", Binding.ValueType.Mode),
            new Method(this, "voting_option", Binding.ValueType.Character | Binding.ValueType.OptionType | Binding.ValueType.Collection)
                .Doc(
                    """
                    Returns a list of options that will be displayed if not otherwise specified at
                    spawn.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Voting)
                .Add<VotingSymbol>("@target", Binding.ValueType.Character, x => x.Target is VotingTarget.Each or VotingTarget.MultiEach),
            new Method(this, "can_vote", Binding.ValueType.Bool)
                .Doc(
                    """
                    Returns true if the character `@voter` is allowed to vote in this voting
                    instance. If `target each` or `target multi_each` was set, `@target` will
                    contain the target character for this voting. Otherwise, is the variable
                    `@target` not available.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Voting)
                .Add<VotingSymbol>("@target", Binding.ValueType.Character, x => x.Target is VotingTarget.Each or VotingTarget.MultiEach)
                .Add("@voter", Binding.ValueType.Character),
            new Method(this, "weight", Binding.ValueType.Int)
                .Doc(
                    """
                    Returns the weight of the vote of `@voter` (default 1): the result of the voting
                    is the option with the highest sum of weights. A weight below 1 counts 0: the
                    vote doesn't count, but it is still cast: it counts for finishing the voting.
                    A voter who left the game keeps the weight 1. It is computed whenever the votes
                    are counted or shown, so a change (e.g. a new mayor) counts at once. It may
                    only read the game.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Voting)
                .Add<VotingSymbol>("@target", Binding.ValueType.Character, x => x.Target is VotingTarget.Each or VotingTarget.MultiEach)
                .Add("@voter", Binding.ValueType.Character),
            new Method(this, "can_view", Binding.ValueType.Bool)
                .Doc(
                    """
                    Returns true if the character `@viewer` is allowed to view this voting instance.
                    If `target each` or `target multi_each` was set, `@target` will contain the
                    target character for this voting. Otherwise, is the variable `@target` not
                    available.

                    The game master (if he has no character) can always view any voting. Guests that
                    just joined the lobby and have no character can never see any voting.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Voting)
                .Add<VotingSymbol>("@target", Binding.ValueType.Character, x => x.Target is VotingTarget.Each or VotingTarget.MultiEach)
                .Add("@viewer", Binding.ValueType.Character),
            new Method(this, "create", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc("Executed when this voting is created and attached to the game.")
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Voting)
                .Add<VotingSymbol>("@target", Binding.ValueType.Character, x => x.Target is VotingTarget.Each or VotingTarget.MultiEach),
            new Method(this, "can_finish", Binding.ValueType.Bool)
                .Doc(
                    """
                    Checks if the current voting can be finished. Only used if `target multi_each`
                    was set. This function will be called everytime the submit button was pressed.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Voting)
                .Add("@target", Binding.ValueType.Character)
                .Add("@chosen_characters", Binding.ValueType.Character | Binding.ValueType.Collection)
                .Add("@choices", Binding.ValueType.Option | Binding.ValueType.Collection),
            new Method(this, "choice", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc(
                    """
                    **Required.** Executed with the result of the voting.

                    Without a target or with `target each`: executed if a single option got the
                    most votes. `@choice` contains the selected option, `@chosen_character` the selected
                    character if the option is one, `@chosen_role` the selected role if the option is a
                    role (`with choices(spares(...))`). If several options have the most votes,
                    `func unanimous` is executed instead.

                    With `target multi_each`: executed with all options the voter selected.
                    `@choices` contains them (without the submit option), `@chosen_characters` the
                    selected characters out of `@choices`. There is no `func unanimous`.

                    If nobody voted, `func empty` is executed instead. If the voting was cancelled
                    prematurely, no handler is executed.

                    If `target each` or `target multi_each` was set, `@target` will contain the
                    target character for this voting. Otherwise, is the variable `@target` not
                    available.
                    """)
                .Required()
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Voting)
                .Add<VotingSymbol>("@target", Binding.ValueType.Character, x => x.Target is VotingTarget.Each or VotingTarget.MultiEach)
                .Add<VotingSymbol>("@chosen_character", Binding.ValueType.Character | Binding.ValueType.Optional, x => x.Target is not VotingTarget.MultiEach)
                .Add<VotingSymbol>("@choice", Binding.ValueType.Option | Binding.ValueType.Character, x => x.Target is not VotingTarget.MultiEach)
                .Add<VotingSymbol>("@chosen_role", Binding.ValueType.CharacterType | Binding.ValueType.Optional, x => x.Target is not VotingTarget.MultiEach)
                .Add<VotingSymbol>("@chosen_characters", Binding.ValueType.Character | Binding.ValueType.Collection, x => x.Target is VotingTarget.MultiEach)
                .Add<VotingSymbol>("@choices", Binding.ValueType.Option | Binding.ValueType.Collection, x => x.Target is VotingTarget.MultiEach),
            new Method(this, "unanimous", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc(
                    """
                    Executed if several options got the most votes (a tie). `@choices` contains
                    these options, `@chosen_characters` the characters out of `@choices`.

                    Optional. If not defined, the voting is repeated with only the tied options
                    (and the same target, voters and viewers).

                    Not allowed with `target multi_each`: `func choice` gets all results there.

                    If `target each` was set, `@target` will contain the target character for this
                    voting. Otherwise, is the variable `@target` not available.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Voting)
                .Add<VotingSymbol>("@target", Binding.ValueType.Character, x => x.Target is VotingTarget.Each or VotingTarget.MultiEach)
                .Add("@chosen_characters", Binding.ValueType.Character | Binding.ValueType.Collection)
                .Add("@choices", Binding.ValueType.Option | Binding.ValueType.Collection),
            new Method(this, "empty", Binding.ValueType.Void | Binding.ValueType.Mutable)
                .Doc(
                    """
                    **Required.** Executed if nobody voted, e.g. when the voting timed out or the
                    voter of a `target multi_each` voting submitted without selecting anything.
                    Defines the result of the voting in this case; an empty body (`func empty { }`)
                    means that nothing happens.

                    If `target each` or `target multi_each` was set, `@target` will contain the
                    target character for this voting. Otherwise, is the variable `@target` not
                    available.
                    """)
                .Required()
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Voting)
                .Add<VotingSymbol>("@target", Binding.ValueType.Character, x => x.Target is VotingTarget.Each or VotingTarget.MultiEach),
        ]);
        foreach (var (_, voting) in data.Votings)
        {
            if (voting.Merged().Target is not VotingTarget.MultiEach)
                continue;
            foreach (var func in voting.Funcs.Where(x => x.Name.Text == "unanimous"))
                data.Diagnostics.Error(DiagnosticCodes.Member, func.Name,
                    "`func unanimous` is not allowed with `target multi_each`; `func choice` gets all results");
            if (!voting.IsAbstract && voting.Funcs.All(x => x.Name.Text != "unanimous")
                && voting.Merged().Funcs.Any(x => x.Name.Text == "unanimous"))
                data.Diagnostics.Error(DiagnosticCodes.Member, voting.Name,
                    "`func unanimous` of a base is not allowed with `target multi_each`; `func choice` gets all results");
        }
        RestrictNames(data.Wins, [
            new Method(this, "check", Binding.ValueType.Bool)
                .Doc(
                    """
                    Returns true if the win condition is successfull and the game is now finished.
                    """)
                .Add("@game", Binding.ValueType.Mode),
            new Method(this, "winner", Binding.ValueType.Character | Binding.ValueType.Collection)
                .Doc(
                    """
                    Returns a collection of all character that won this game right now. If this
                    function is not defined, no winner is selected.

                    In a win shorthand (`faction Name;`) `@members` holds every character of the
                    faction, the dead ones too; the function returns the final list (e.g. with an
                    extra character). Without this function the members of the faction win.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add<WinSymbol>("@members", Binding.ValueType.Character | Binding.ValueType.Collection, x => x.Faction is not null),
            new Method(this, "has_one", Binding.ValueType.Character | Binding.ValueType.Collection)
                .Doc(
                    """
                    Checks if there is one or more winner. The winner will be returned using this
                    function. If an empty collection is returned, the game is considered as
                    unfinished and will be continued.

                    If this function is defined, it replaces the functions `check` and `winner`.
                    Those two will be ignored and only this will be handled.
                    """)
                .Add("@game", Binding.ValueType.Mode),
        ]);
        RestrictNames(data.Events, [
            new Method(this, "enable", Binding.ValueType.Bool)
                .Doc("Returns true if this event is allowed to be triggered at this time.")
                .Add("@game", Binding.ValueType.Mode),
            new Method(this, "finished", Binding.ValueType.Bool)
                .Doc(
                    """
                    Returns true if this event is finished and can be removed from the current event
                    list. As long as an event is still contained in the event list, all listed
                    sequences will trigger as long as the specified phase or scene is entered.
                    """)
                .Add("@game", Binding.ValueType.Mode)
                .Add("@this", Binding.ValueType.Event),
        ]);
        RestrictNames(data.Events, ["now"]);

        HandleModes(data.Modes);
        CheckFactions();
        CheckRoleBound();
        CheckSelectSpares();
        CheckSteps(data.Sequences);
        CheckSteps(data.Events);
        CheckInvariants();

        data.Flow = new Flow(data);

        return data.Diagnostics.Items;
    }

    private void RestrictNames<T>(Dictionary<string, T> dict, List<Method> methods)
        where T : CodeSymbol
    {
        if (docs != null)
        {
            // the published docs name the sections PhaseNode, SceneNode, ...
            docs.WriteLine($"## {typeof(T).Name.Replace("Symbol", "Node")}");
            docs.WriteLine();
            foreach (var method in methods)
                method.WriteDoc(docs);
        }
        // the element that declares a func body
        var owners = new Dictionary<BoundBlock, T>();
        foreach (var (_, item) in dict)
        {
            foreach (var func in item.Funcs)
            {
                var method = methods.Find(x => x.Name == func.Name.Text);
                if (method is null)
                {
                    data.Diagnostics.Error(DiagnosticCodes.Member, func.Name,
                        $"Unsupported name `{func.Name.Text}`. Expected: {string.Join(", ", methods.Select(x => $"`{x.Name}`"))}");
                    continue;
                }
                owners[func.Body] = item;
                HandleCodeBlock(func, func.Body, method.GetContext(item.Merged()), method.Type);
                if (ReadOnlyFuncs.Contains(func.Name.Text))
                    CheckReadOnly(func.Body, $"A `{func.Name.Text}` func",
                        $"`func {func.Name.Text}` of {item.KindName} `{item.Name.Text}`", data.Diagnostics);
                else if (NoRoleChangeFuncs.Contains(func.Name.Text) || func.Name.Text.StartsWith("attach", StringComparison.Ordinal)
                    || func.Name.Text.StartsWith("detach", StringComparison.Ordinal)
                    || (func.Name.Text == "create" && item is Binding.CharacterSymbol))
                    CheckNoRoleChange(func.Body, $"`func {func.Name.Text}` of {item.KindName} `{item.Name.Text}`", data.Diagnostics);
            }
        }
        foreach (var (_, item) in dict)
        {
            // an abstract element is only a base: the elements that use it need the funcs
            if (item.IsAbstract)
                continue;
            CheckInheritedFuncs(item, methods, owners);
            foreach (var method in methods.Where(x => x.IsRequired))
            {
                if (item.Merged().Funcs.Any(x => x.Name.Text == method.Name))
                    continue;
                data.Diagnostics.Error(DiagnosticCodes.Member, item, $"required function `{method.Name}` not defined");
            }
        }
    }

    /// <summary>
    /// A func of a base is also code of the element that inherits it, whose variables may differ
    /// (a voting with another target has no <c>@target</c>): every inherited part is checked again
    /// in the context of the element. The types of the part are then computed again in the
    /// context of the base that declares it (the code is written with them).
    /// </summary>
    private void CheckInheritedFuncs<T>(T item, List<Method> methods, Dictionary<BoundBlock, T> owners)
        where T : CodeSymbol
    {
        foreach (var func in item.Merged().Funcs)
        {
            if (methods.Find(x => x.Name == func.Name.Text) is not { } method)
                continue;
            foreach (var part in func.Body.Parts.Count > 0 ? func.Body.Parts : [func.Body])
            {
                if (!owners.TryGetValue(part, out var owner) || owner == item)
                    continue;
                var count = data.Diagnostics.Items.Count;
                HandleCodeBlock(part, part, method.GetContext(item.Merged()), method.Type);
                if (data.Diagnostics.Items.Skip(count).Any(x => x.IsError))
                    data.Diagnostics.Error(DiagnosticCodes.Inheritance, item.Name,
                        $"`func {func.Name.Text}` of {owner.KindName} {owner.Name.Text} doesn't fit {item.KindName} {item.Name.Text}; see the errors there.");
                HandleCodeBlock(part, part, method.GetContext(owner.Merged()), method.Type);
            }
        }
    }

    private void RestrictNames(Dictionary<string, EventSymbol> dict, HashSet<string> allowedNames)
    {
        foreach (var (_, @event) in dict)
        {
            foreach (var target in @event.Targets)
            {
                switch (target.TargetSpecifier)
                {
                    case null:
                        if (!allowedNames.Contains(target.Target.Text))
                        {
                            data.Diagnostics.Error(DiagnosticCodes.Member, target.Target,
                                $"Unsupported name `{target.Target.Text}`. Expected: {string.Join(", ", allowedNames.Select(x => $"`{x}`"))}");
                        }
                        break;
                    case TypeSpecifier.Phase:
                        if (!data.Phases.ContainsKey(target.Target.Text))
                        {
                            data.Diagnostics.Error(DiagnosticCodes.UnknownReference, target.Target,
                                $"Phase `{target.Target.Text}` not found");
                        }
                        break;
                    case TypeSpecifier.Scene:
                        if (!data.Scenes.ContainsKey(target.Target.Text))
                        {
                            data.Diagnostics.Error(DiagnosticCodes.UnknownReference, target.Target,
                                $"Scene `{target.Target.Text}` not found");
                        }
                        break;
                }
            }
        }
    }

    private void CheckSteps(Dictionary<string, SequenceSymbol> sequences)
    {
        var context = new Context(data);
        context.Add("@game", Binding.ValueType.Mode);
        context.Add("@this", Binding.ValueType.Sequence);
        context.Add("@target", Binding.ValueType.Character);
        foreach (var (_, node) in sequences)
        {
            foreach (var step in node.Steps)
            {
                HandleCodeBlock(step, step.Body, context, Binding.ValueType.Void);
                CheckAutoStep(step, data.Diagnostics);
            }
        }
    }

    private void CheckSteps(Dictionary<string, EventSymbol> events)
    {
        var context = new Context(data);
        context.Add("@game", Binding.ValueType.Mode);
        context.Add("@this", Binding.ValueType.Sequence);
        foreach (var (_, @event) in events)
            foreach (var target in @event.Targets)
            {
                foreach (var step in target.Steps)
                {
                    HandleCodeBlock(step, step.Body, context, Binding.ValueType.Void);
                    CheckAutoStep(step, data.Diagnostics);
                }
            }
    }

    /// <summary>
    /// An auto step runs at once and is hidden from the players. It must not start anything that
    /// waits for the players, otherwise the sequence would continue while a voting or another
    /// sequence is still running.
    /// </summary>
    private static void CheckAutoStep(BoundStep step, DiagnosticBag diagnostics)
    {
        if (!step.IsAuto)
            return;
        foreach (var node in step.Body.GetAll(x => x is BoundSpawnVoting or BoundSpawnSequence))
        {
            var what = node is BoundSpawnVoting ? "voting" : "sequence";
            diagnostics.Error(DiagnosticCodes.Call, node, $"auto step `{step.Name.Text}` must not spawn a {what}");
        }
    }

    /// <summary>
    /// The invariants: their code has the variables of <see cref="InvariantVariables"/> and only
    /// reads the game (<see cref="CheckReadOnly"/>).
    /// </summary>
    private void CheckInvariants()
    {
        var context = new Context(data, isInvariant: true);
        context.Add("@game", Binding.ValueType.Mode);
        foreach (var (name, type, _) in InvariantVariables)
            context.Add(name, type);
        if (docs is not null)
        {
            docs.WriteLine("## Invariant");
            docs.WriteLine();
            docs.WriteLine(
                """
                `invariant name { ... }` at the root of a file: a rule that holds at every stable
                point of a game. The body reads the game and reports broken rules with `assert`; it
                must not change the game or use random numbers. The tests run the invariants, the
                server never does.
                """);
            docs.WriteLine();
            docs.WriteLine("Variables:");
            docs.WriteLine();
            docs.Write("- `@game`: ");
            ((Binding.Type)Binding.ValueType.Mode).WriteDoc(docs);
            docs.WriteLine();
            foreach (var (name, type, doc) in InvariantVariables)
            {
                docs.Write($"- `{name}`: ");
                type.WriteDoc(docs);
                docs.WriteLine($". {doc}");
            }
            docs.WriteLine();
        }
        foreach (var (_, invariant) in data.Invariants)
        {
            HandleCodeBlock(invariant, invariant.Body, context, Binding.ValueType.Void);
            var where = $"invariant `{invariant.Name.Text}`";
            CheckReadOnly(invariant.Body, "An invariant", where, data.Diagnostics);
        }
    }

    /// <summary>
    /// Code that only reads the game, an invariant or a func that the invariants run (see
    /// <see cref="ReadOnlyFuncs"/>): no <c>spawn</c>, no <c>notify</c>, no function that changes
    /// the game (<c>add</c>, <c>remove</c>, ...) and no random numbers (they would change the
    /// seeded generator of the test). Its own variables may change (<c>let</c> again).
    /// </summary>
    /// <param name="body">the code</param>
    /// <param name="what">the start of the message: <c>An invariant</c>, <c>A `view` func</c></param>
    /// <param name="where">the code by its name: <c>invariant `X`</c></param>
    /// <param name="diagnostics">the diagnostics</param>
    private static void CheckReadOnly(BoundBlock body, string what, string where, DiagnosticBag diagnostics)
    {
        foreach (var node in body.GetAll(_ => true))
        {
            switch (node)
            {
                case BoundSpawnVoting or BoundSpawnSequence or BoundSpawnEvent:
                    diagnostics.Error(DiagnosticCodes.Call, node, $"{what} can't change the game: `spawn` is not allowed in {where}.");
                    break;
                case BoundNotify or BoundNotifyCharacters:
                    diagnostics.Error(DiagnosticCodes.Call, node, $"{what} can't change the game: `notify` is not allowed in {where}.");
                    break;
                case BoundCall { Function: Functions.IEffectFunction effect } call when effect.HasEffect(call.Values.Count):
                    diagnostics.Error(DiagnosticCodes.Call, call.Name, effect is Functions.AllFunctions.Rand or Functions.AllFunctions.Shuffle
                        ? $"{what} can't use random numbers: `{call.Name.Text}` is not allowed in {where}."
                        : $"{what} can't change the game: `{call.Name.Text}`{(call.Name.Text == "enabled" ? " with a new state" : "")} is not allowed in {where}.");
                    break;
                case BoundPipeCall { Function: Functions.IEffectFunction effect } call when effect.HasEffect(call.Args.Count + 1):
                    diagnostics.Error(DiagnosticCodes.Call, call.Name, effect is Functions.AllFunctions.Shuffle
                        ? $"{what} can't use random numbers: `{call.Name.Text}` is not allowed in {where}."
                        : $"{what} can't change the game: `{call.Name.Text}` is not allowed in {where}.");
                    break;
            }
        }
    }

    /// <summary>Code that may change the game but not a role: no <c>change_role</c>.</summary>
    /// <param name="body">the code</param>
    /// <param name="where">the code by its name: <c>`func check` of win `X`</c></param>
    /// <param name="diagnostics">the diagnostics</param>
    private static void CheckNoRoleChange(BoundBlock body, string where, DiagnosticBag diagnostics)
    {
        foreach (var node in body.GetAll(_ => true))
        {
            if (node is BoundCall { Function: Functions.AllFunctions.ChangeRole } call)
                diagnostics.Error(DiagnosticCodes.Call, call.Name, $"`change_role` is not allowed in {where}.");
        }
    }

    private static void HandleCodeBlock(ISourceNode source, BoundBlock code, Context context, Binding.Type expected)
    {
        var ctx = new Context(context);
        var result = code.GetPreType(ctx);
        ctx.Check();
        // The statements are checked against the type of the func (SetPostType); only an empty
        // body is checked here. An empty body of a function without result is an explicit "do
        // nothing" (e.g. `func empty { }`), not a statement without effect.
        if (code.Statements.Count == 0 && !expected.Flag.HasFlag(Binding.ValueType.Void))
            TypeHelper.Check(context.Diagnostics, source, result, expected);
        code.SetPostType(ctx, expected);
    }

    private void HandleModes(Dictionary<string, ModeSymbol> modes)
    {
        foreach (var (_, mode) in modes)
        {
            // an abstract element has no class: it can't be played
            foreach (var character in mode.Characters)
            {
                if (!data.Characters.TryGetValue(character.Text, out var symbol))
                    data.Diagnostics.Error(DiagnosticCodes.UnknownReference, character, $"Character {character.Text} not found");
                else if (symbol.IsAbstract)
                    data.Diagnostics.Error(DiagnosticCodes.UnknownReference, character, $"Character {character.Text} is abstract and can't be part of a mode");
            }
            foreach (var win in mode.Wins)
            {
                if (!data.Wins.TryGetValue(win.Text, out var symbol))
                    data.Diagnostics.Error(DiagnosticCodes.UnknownReference, win, $"Win {win.Text} not found");
                else if (symbol.IsAbstract)
                    data.Diagnostics.Error(DiagnosticCodes.UnknownReference, win, $"Win {win.Text} is abstract and can't be part of a mode");
            }
            CheckSettings(mode);
        }
    }

    /// <summary>
    /// The settings a mode declares (type, restriction, default) and the defaults it changes,
    /// which must fit the inherited setting.
    /// </summary>
    private void CheckSettings(ModeSymbol mode)
    {
        // with errors in the inheritance the mode has no resolved form
        var effective = (mode.IsResolved ? mode.Resolved : mode).ResolveSettings(data.Diagnostics);
        foreach (var setting in mode.Settings)
        {
            if (!setting.IsOverride)
            {
                CheckDeclaration(setting);
                continue;
            }
            var declaration = effective.FirstOrDefault(x => x.Name == setting.Name.Text)?.Declaration;
            if (declaration is null)
                continue;
            if (declaration.Kind == SettingKind.Character)
                data.Diagnostics.Error(DiagnosticCodes.Setting, setting.Name, $"The character setting `{setting.Name.Text}` has no default: the lobby chooses a player.");
            else if (setting.Default is null)
                data.Diagnostics.Error(DiagnosticCodes.Setting, setting.Name, $"`with {setting.Name.Text}` without a type changes the default: write `with {setting.Name.Text} = value;`.");
            else CheckValue(declaration, setting.Default);
        }
    }

    private void CheckDeclaration(SettingSymbol setting)
    {
        var name = setting.Name.Text;
        var restriction = setting.Restriction;
        void RestrictionError(string message)
            => data.Diagnostics.Error(DiagnosticCodes.Setting, setting.RestrictionLocation, message);
        switch (setting.Kind)
        {
            case SettingKind.Bool or SettingKind.Character when restriction is not null:
                RestrictionError($"A `{setting.KindName!.Text}` setting has no restriction: write `with {setting.KindName.Text} {name}`.");
                break;
            case SettingKind.Int when restriction is not null:
                if (restriction.Count != 2)
                    RestrictionError($"An `int` setting has the restriction `int{{min, max}}` (each may be empty), not {restriction.Count} item{(restriction.Count == 1 ? "" : "s")}.");
                foreach (var item in restriction.Take(2).OfType<SettingConstant>().Where(x => x.Value is not null and not long))
                    data.Diagnostics.Error(DiagnosticCodes.Setting, item, $"The bounds of `int{{min, max}}` are integers, not `{item.Display}`.");
                if (setting.Min > setting.Max)
                    RestrictionError($"The smallest value {setting.Min} of `{name}` is larger than its largest value {setting.Max}.");
                break;
            case SettingKind.String when restriction is not null:
                foreach (var (item, index) in restriction.Select((x, i) => (x, i)))
                {
                    if (item is null)
                        RestrictionError("The restriction of a `string` setting lists patterns: `string{\"^[a-z]+$\"}`; an item is empty.");
                    else if (item.Value is not string pattern)
                        data.Diagnostics.Error(DiagnosticCodes.Setting, item, $"The restriction of a `string` setting lists patterns (strings), not `{item.Display}`.");
                    else
                    {
                        try
                        {
                            _ = new System.Text.RegularExpressions.Regex(pattern);
                        }
                        catch (ArgumentException e)
                        {
                            data.Diagnostics.Error(DiagnosticCodes.Setting, item, $"The pattern {item.Display} is no valid regular expression: {e.Message}");
                        }
                    }
                }
                break;
            case SettingKind.Option:
                if (restriction is null || restriction.All(x => x is null))
                {
                    data.Diagnostics.Error(DiagnosticCodes.Setting, setting.RestrictionLocation ?? setting.KindName!.Location,
                        $"An `option` setting lists its options: `with option{{A, B}} {name} = option A;`.");
                    break;
                }
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in restriction)
                {
                    if (item is null)
                        RestrictionError("The restriction of an `option` setting lists option names; an item is empty.");
                    else if (item.Value is not Identifier option)
                        data.Diagnostics.Error(DiagnosticCodes.Setting, item, $"The restriction of an `option` setting lists option names, not `{item.Display}`.");
                    else if (!data.Options.ContainsKey(option.Text))
                        data.Diagnostics.Error(DiagnosticCodes.UnknownReference, item, $"There is no option `{option.Text}` (`option {option.Text};`).");
                    else if (!seen.Add(option.Text))
                        data.Diagnostics.Error(DiagnosticCodes.Setting, item, $"The option `{option.Text}` is listed twice.");
                }
                break;
        }
        if (setting.Kind == SettingKind.Character)
        {
            if (setting.Default is not null)
                data.Diagnostics.Error(DiagnosticCodes.Setting, setting.Default, $"A character setting has no default: the lobby chooses a player (`with character {name};`).");
            return;
        }
        if (setting.Default is null)
        {
            data.Diagnostics.Error(DiagnosticCodes.Setting, setting.Name, $"The setting `{name}` needs a default: `with {setting.KindName!.Text} {name} = value;`.");
            return;
        }
        CheckValue(setting, setting.Default);
    }

    /// <summary>Reports a default that doesn't fit the type or the restriction of <paramref name="setting"/>.</summary>
    private void CheckValue(SettingSymbol setting, SettingConstant value)
    {
        if (value.Value is null)
            return;
        var name = setting.Name.Text;
        void Error(string message) => data.Diagnostics.Error(DiagnosticCodes.Setting, value, message);
        switch (setting.Kind)
        {
            case SettingKind.Bool when value.Value is not bool:
                Error($"The default of the `bool` setting `{name}` is `true` or `false`, not `{value.Display}`.");
                break;
            case SettingKind.Int when value.Value is not long:
                Error($"The default of the `int` setting `{name}` is an integer, not `{value.Display}`.");
                break;
            case SettingKind.Int when value.Value is long x && !(setting.Min > setting.Max) && (x < setting.Min || x > setting.Max):
                Error($"The default {x} of `{name}` is outside of {setting.Min?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "…"} to {setting.Max?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "…"}.");
                break;
            case SettingKind.String when value.Value is not string:
                Error($"The default of the `string` setting `{name}` is a string, not `{value.Display}`.");
                break;
            case SettingKind.String when value.Value is string x:
                foreach (var pattern in setting.Patterns)
                {
                    bool matches;
                    try
                    {
                        matches = System.Text.RegularExpressions.Regex.IsMatch(x, pattern);
                    }
                    catch (ArgumentException)
                    {
                        // reported with the declaration
                        continue;
                    }
                    if (!matches)
                        Error($"The default {value.Display} of `{name}` doesn't match the pattern \"{pattern}\".");
                }
                break;
            case SettingKind.Option when value.Value is not Identifier || !value.IsOption:
                Error($"The default of the `option` setting `{name}` is `option Name`, not `{value.Display}`.");
                break;
            case SettingKind.Option when value.Value is Identifier x && setting.Options.Any() && !setting.Options.Any(y => y.Text == x.Text):
                Error($"The default `option {x.Text}` of `{name}` is none of its options ({string.Join(", ", setting.Options.Select(y => y.Text))}).");
                break;
        }
    }

    /// <summary><c>role_bound;</c> only makes sense for a label on characters.</summary>
    private void CheckRoleBound()
    {
        foreach (var label in data.Labels.Values)
        {
            if (label.IsAbstract || label.Merged() is not Binding.LabelSymbol merged || !merged.RoleBound
                || merged.Target.HasFlag(LogicTools.LabelTarget.Character))
                continue;
            data.Diagnostics.Error(DiagnosticCodes.InvalidForm, label.Name,
                "`role_bound` is only for a label on characters (`target { character }`).");
        }
    }

    /// <summary>
    /// <c>func select_spares</c> only runs for a role with spare cards: without a <c>spare N;</c>
    /// (its own or one of a base) it is dead code.
    /// </summary>
    private void CheckSelectSpares()
    {
        foreach (var character in data.Characters.Values)
        {
            if (character.IsAbstract || character.Merged() is not Binding.CharacterSymbol merged
                || merged.Spare is not null || merged.Get("select_spares") is not { } func)
                continue;
            data.Diagnostics.Warning(DiagnosticCodes.Unused, func.Name,
                $"`select_spares` of {character.Name.Text} never runs: the character has no `spare N;`.");
        }
    }

    /// <summary>
    /// The factions: without a <c>faction</c> element a mode group can't use them. With factions
    /// every character a mode lists needs a faction (its own or one of a base), the faction lines
    /// name declared factions, and a win shorthand has no check of its own.
    /// </summary>
    private void CheckFactions()
    {
        var lines = data.Characters.Values.Select(x => x.Faction)
            .Concat(data.Wins.Values.Select(x => x.Faction))
            .OfType<Identifier>();
        if (data.Factions.Count == 0)
        {
            foreach (var line in lines)
                data.Diagnostics.Error(DiagnosticCodes.Faction, line,
                    "The mode group declares no faction (`faction Name;`), so it can't use factions.");
            foreach (var with in data.Labels.Values.SelectMany(x => x.Withs).Where(x => x.Type.Text == "faction"))
                data.Diagnostics.Error(DiagnosticCodes.Faction, with.Type,
                    "The mode group declares no faction (`faction Name;`), so it can't use factions.");
            return;
        }
        foreach (var line in lines.Where(x => !data.Factions.ContainsKey(x.Text)))
            data.Diagnostics.Error(DiagnosticCodes.UnknownReference, line, $"Faction {line.Text} not found");
        // the characters a mode can deal; the others (e.g. a role that is only shown) need none
        var dealt = new HashSet<string>(data.Modes.Values.SelectMany(x => x.Merged().Characters).Select(x => x.Text));
        foreach (var character in data.Characters.Values)
        {
            if (character.IsAbstract || !dealt.Contains(character.Name.Text) || character.Merged().Faction is not null)
                continue;
            data.Diagnostics.Error(DiagnosticCodes.Faction, character.Name,
                $"Character {character.Name.Text} has no faction: a mode deals it, and the mode group declares factions. Add `faction Name;` to it or to a base.");
        }
        foreach (var win in data.Wins.Values.Where(x => x.Merged().Faction is not null))
            foreach (var func in win.Merged().Funcs.Where(x => x.Name.Text is "check" or "has_one"))
            {
                // a base that is a shorthand with this func already reports it
                if (win.Bases.Any(x => data.Wins.TryGetValue(x.Text, out var other)
                    && other.Merged().Faction is not null && other.Merged().Get(func.Name.Text) is not null))
                    continue;
                data.Diagnostics.Error(DiagnosticCodes.Faction, win.Get(func.Name.Text) is not null ? func.Name : win.Name,
                    $"The win shorthand `faction {win.Merged().Faction!.Text};` decides when win {win.Name.Text} ends the game: `func {func.Name.Text}` is not allowed. Only `func winner` may change the winners.");
            }
        CheckGameEnd();
        // without an own faction line the first base with one decides: bases with different
        // factions are likely a mistake
        CheckBaseFactions(data.Characters, x => x.Faction, "character");
        CheckBaseFactions(data.Wins, x => x.Faction, "win");
    }

    /// <summary>
    /// With factions the engine doesn't end a game in which nobody is alive, and a win shorthand
    /// needs a living player. So a real mode whose wins are all shorthands may never end, e.g. when
    /// the last players die together. Whether every game of a mode ends can't be decided in general
    /// (it is the halting problem), so this only warns when no win of the mode has a check of its
    /// own (a mode without wins included); the mode author makes sure that the wins cover every end.
    /// </summary>
    private void CheckGameEnd()
    {
        foreach (var mode in data.Modes.Values.Where(x => !x.IsAbstract))
        {
            var wins = mode.Merged().Wins
                .Select(x => data.Wins.TryGetValue(x.Text, out var win) ? win.Merged() : null)
                .OfType<WinSymbol>()
                .ToList();
            if (wins.Any(x => x.Faction is null && x.Funcs.Any(y => y.Name.Text is "check" or "has_one")))
                continue;
            data.Diagnostics.Warning(DiagnosticCodes.Faction, mode.Name,
                $"No win of mode {mode.Name.Text} has a check of its own, and a faction shorthand needs a living player: a game in which the last players die together never ends. Add a win with a check of its own, e.g. `win Empty {{ func check {{ empty(@character) }} }}`. The compiler can't tell in general whether every game ends; make sure that the wins cover every end.");
        }
    }

    private void CheckBaseFactions<T>(Dictionary<string, T> symbols, Func<T, Identifier?> faction, string kind)
        where T : Symbol
    {
        foreach (var symbol in symbols.Values.Where(x => faction(x) is null))
        {
            var names = symbol.Bases
                .Select(x => symbols.TryGetValue(x.Text, out var other) ? faction(other.Merged())?.Text : null)
                .OfType<string>()
                .Distinct()
                .ToList();
            if (names.Count > 1)
                data.Diagnostics.Warning(DiagnosticCodes.Faction, symbol.Name,
                    $"The bases of {kind} {symbol.Name.Text} have different factions ({string.Join(", ", names)}); it takes {names[0]}. Add `faction Name;` to it to choose.");
        }
    }

    private sealed class Method(Validator validator, string name, Binding.Type type)
    {
        public string Name { get; } = name;

        public Binding.Type Type { get; } = type;

        public string? DocText { get; set; }

        public bool IsRequired { get; private set; }

        private readonly Context context = new(validator.data);

        public Dictionary<string, Func<object, bool>> Conditions { get; } = [];

        public Context GetContext<T>(T value)
            where T : notnull
        {
            if (Conditions.Count == 0)
                return context;
            var ctx = new Context(context);
            foreach (var (name, func) in Conditions)
                if (!func(value))
                    ctx.Delete(name);
            return ctx;
        }

        public Method Add(string name, Binding.ValueType type)
        {
            context.Add(name, type);
            return this;
        }

        public Method Add<T>(string name, Binding.ValueType type, Func<T, bool> condition)
        {
            context.Add(name, type);
            Conditions.Add(name, x => x is T value && condition(value));
            return this;
        }

        public Method Required()
        {
            IsRequired = true;
            return this;
        }

        public Method Doc(string docText)
        {
            DocText = docText;
            return this;
        }

        public void WriteDoc(Output output)
        {
            output.WriteLine($"### func `{Name}`");
            output.WriteLine();
            if (DocText is not null)
            {
                output.WriteLine(DocText);
                output.WriteLine();
            }
            output.WriteLine("| Info | Value |");
            output.WriteLine("|-|-|");
            output.Write($"| Return Type | ");
            Type.WriteDoc(output);
            output.WriteLine(" |");
            output.WriteLine($"| Required | {IsRequired} |");
            output.WriteLine();
            output.WriteLine("Variables:");
            output.WriteLine();
            if (context.Variables.Count == 0)
                output.WriteLine("- *none*");
            foreach (var (name, info) in context.Variables)
            {
                output.Write($"- `{name}`: ");
                info.Type.WriteDoc(output);
                output.WriteLine();
            }
            output.WriteLine();
        }
    }
}
