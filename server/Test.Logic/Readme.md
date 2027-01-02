# Test setup for Logic Tests

The tests of the mode groups: `Modes/<Group>` has the tests of a mode group in `modes/<group>`
(the project references the mode group project, whose source generator compiles the logic),
`Scenarios` runs the scenario files of the mode groups and `Engine` tests parts of
`Werewolf.Theme.Base`. `dotnet test` builds everything that is needed.

The compiler fixtures (small logic files that test the code generation and the built-in
functions) are in `compiler/W5Logic.Fixtures.Tests/Basic`.

## Golden snapshots

The generated code of the mode logic and of every `Basic` fixture is compared byte by byte with
the snapshots in `compiler/W5Logic.Tests/Golden` (see `compiler/W5Logic.Tests/GoldenTest.cs`).
After an intended change, regenerate them and commit them with the change:

```bash
WW_GOLDEN_UPDATE=1 dotnet test compiler/W5Logic.Tests --filter FullyQualifiedName~GoldenTest
```

(PowerShell: `$env:WW_GOLDEN_UPDATE=1; dotnet test ...`.) An update run writes the snapshots and
reports the test as inconclusive, so it is never green; run the tests again without the variable.

## Scenario tests

A scenario test is a YAML file `modes/<group>/tests/**/*.test.yml` that plays a game step by
step. `ScenarioTest` runs every file as its own test case, once per real mode the file names
(`dotnet test server/Test.Logic --filter "Name~witch-heals"` runs one). The runner is in
`server/Test.Tools/Scenarios`; `modes/scenario.schema.json` gives editors completion and checks.

```yaml
# yaml-language-server: $schema=../../scenario.schema.json
name: The witch heals the victim of the werewolves
mode: BasicWerewolf                 # or modes: [A, B]
setup:
  seed: 42                          # random numbers of the game (default 0)
  config: { dead-see-all-roles: true }
  settings: { flutistTargets: 2 }   # mode settings (`with` in the logic), the rest keep their defaults
  players:                          # the first player is the leader
    - { name: anna, role: Villager }
    - { name: wanda, role: Witch }
    - { name: wolf, role: Werewolf }
steps:
  - do: start
    expect:
      scene: Werewolf
      votings: { Werewolf_SelectTarget: { voters: [wolf], options: [anna, wanda] } }
  - do: { vote: Werewolf_SelectTarget, by: wolf, target: anna }
    expect: { ... }
```

**Settings:** a value has the type of its declaration: `true`/`false`, a number, a text or option
id, or for a character setting a player name or `none`. The runner checks names and values as the
lobby does; a wrong one fails the setup.

**Cards:** the runner deals no cards, every player gets the role of `setup.players`. A role with
`spare N;` gets its spare cards from `spares: [Villager, Werewolf]` at the player (none without
it, else exactly N); `setup.unused: [Werewolf]` sets the cards nobody got, for the end screen.
Two equal spare cards are two equal options: `role:Villager` votes for the first one.

**Actions:** `start`; `continue` (every open voting ends as if its timeout ran out, with the
votes it has, which continues the game; without open votings the game just continues); `skip`
(the open votings are dropped without a result, like a forced continue of the leader);
`{ vote: <voting>, by: <player or list>, target: <player or option> }` (a role choice is
`role:<Role>`; the same checks as the server; with `error: <message>` the vote must be rejected); `{ finish: <voting> }`;
`{ continue-until: { phase | scene | voting: <name> } }` or `{ continue-until: game-end }`
(repeats `continue` at least once and at most 100 times; it fails if the target already holds,
or if the game ends first).

The game runs without its background timers (voting timeouts, the automatic continue after 5
seconds): the state changes only through the steps. A voting still ends as soon as the last
missing vote arrives, as in a real game.

**Expectations are a strict diff.** After every step the runner compares the state with the
state after the previous step: phase, scene, open votings, `alive`, `role`, `faction` (in a mode
with factions) and `labels` per player, the roles living players see of the others (`seen`), the
winner with the name of the win that ended the game (`win`), and the notifications sent in the
step. Every change must be listed in `expect` or be implied by the action:
- `start` implies the phase and the scene; `continue-until` the phase, scene or voting it waits
  for (and the phase or scene around it); `continue-until: game-end` the end of the phase, scene
  and votings, but not the winner and the win, which must be listed;
- an expected `scene` allows the phase to change (every scene belongs to one phase);
- a player who dies no longer sees roles (dead players see what the room options allow).

Listed values are checked even if they didn't change. The voters and options of a voting are
only checked when listed; who voted for what is not part of the state. `none` means no value,
e.g. `phase: none` after the game end, `labels: { anna: none }` (or `[]`), `winner: none`;
votings are `open` or `closed`. For notifications, `[]` means "sent, naming nobody" and `none`
"not sent"; for the winner, `[]` means "the game ended without winners".

All names are checked against the info JSON of the mode group
(`modes/<group>/obj/w5logic/<group>.json`, written by its build) before the game runs. Player
names have only letters, digits, `_` and `-` and must differ from the vote options. A failing
step prints the file, line, step, every problem and the full state after the step.

### Invariants

The invariants of the mode (`invariant Name { ... }` in its w5logic files, e.g.
`modes/werewolf/logic/invariants.w5logic`) run at every **stable point** of a scenario. A
stable point is a moment when the runner has no call into the game in progress and the game
waits for the next input:
- after the setup, before the first step;
- after `start`, `skip` and `finish`;
- after each single vote of a `vote` step (one per player in `by`);
- after each `continue`, also each one that `continue-until` makes (the game continued once, or
  all open votings were finished).

The moments inside a call into the game are no stable points: while a scene or phase starts,
between the votings one `continue` finishes, while a sequence or event runs. A failed `assert`
fails the step; the step lists every failure of its stable points once, with the point it first
failed at, the invariant, the w5logic file and line, the message and the arguments:

```text
invariants.yml(12): step 2 (vote Wait by alice for Skip) failed (Main):
  - after the vote of alice in Wait: invariant NobodySkips (invariants.w5logic:185): nobody skips
      voting = Wait (voters: alice, dave; votes: alice → Skip)
      voter = alice (Villager, enabled, labels: [])
state after the step:
  ...
```

(from the deliberately wrong invariant of the fixture `compiler/W5Logic.Fixtures.Tests/Basic/Invariants`).
A voting that the vote finished is gone from `@voting` at the next stable point, so an
invariant sees the choices of open votings only.

Characters show their player name, role, `enabled`/`disabled` and labels; a collection of
characters is sorted by that text. An invariant that throws fails with `threw <exception>` and
the first line of the stack trace, and the other invariants still run; arguments of an
`assert` that throw are reported in place of the arguments. `@game_running` is true while a game
runs (false before the first start and after the end); `@game_over` is true when the results of a
finished game are available (false before the first start and while a game runs). The engine
checks (the rules of `Werewolf.Theme.Base` itself) stay C# tests in `Engine`.
