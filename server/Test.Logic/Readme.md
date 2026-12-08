# Test setup for Logic Tests

The directory `Basic` contains all generall tests that checks if the code
generation works at all and if the build in functions works. All other
directories contain tests for their respective modes.

To run these tests, you have to build it first using `dotnet build` to let all
the required code generate. After that a simple `dotnet test` is sufficient.

If one directory contains a `*.w5logic` file, then this directory will be
handled as a single mode and all `*.w5logic` files (inclusive the
subdirectories) will be compiled into a single file `Logic.cs`. An empty
testfile with the name of the directory and `Test.cs` appended to it, will be
generated if none was found.

## Golden snapshots

The directory `Golden` contains the generated `Logic.cs` (as `Logic.cs.txt`) and the info JSON
of the mode logic and of every `Basic` fixture. `GoldenTest` runs the compiler and compares its
output byte by byte with these snapshots, so every change of the generated code is visible in a
review. After an intended change, regenerate them with
`WW_GOLDEN_UPDATE=1 dotnet test server/Test.Logic --filter FullyQualifiedName~GoldenTest` and
commit them with the change.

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

**Actions:** `start`; `continue` (every open voting ends as if its timeout ran out, with the
votes it has, which continues the game; without open votings the game just continues); `skip`
(the open votings are dropped without a result, like a forced continue of the leader);
`{ vote: <voting>, by: <player or list>, target: <player or option> }` (the same checks as the
server; with `error: <message>` the vote must be rejected); `{ finish: <voting> }`;
`{ continue-until: { phase | scene | voting: <name> } }` or `{ continue-until: game-end }`
(repeats `continue` at least once and at most 100 times; it fails if the target already holds,
or if the game ends first).

The game runs without its background timers (voting timeouts, the automatic continue after 5
seconds): the state changes only through the steps. A voting still ends as soon as the last
missing vote arrives, as in a real game.

**Expectations are a strict diff.** After every step the runner compares the state with the
state after the previous step: phase, scene, open votings, `alive`, `role` and `labels` per
player, the roles living players see of the others (`seen`), the winner, and the notifications
sent in the step. Every change must be listed in `expect` or be implied by the action:
- `start` implies the phase and the scene; `continue-until` the phase, scene or voting it waits
  for (and the phase or scene around it); `continue-until: game-end` the end of the phase, scene
  and votings, but not the winner, which must be listed;
- an expected `scene` allows the phase to change (every scene belongs to one phase);
- a player who dies no longer sees roles (dead players see what the room options allow).

Listed values are checked even if they didn't change. The voters and options of a voting are
only checked when listed; who voted for what is not part of the state. `none` means no value,
e.g. `phase: none` after the game end, `labels: { anna: none }` (or `[]`), `winner: none`;
votings are `open` or `closed`. For notifications, `[]` means "sent, naming nobody" and `none`
"not sent".

All names are checked against the info JSON of the mode group
(`modes/<group>/obj/w5logic/<group>.json`, written by its build) before the game runs. Player
names have only letters, digits, `_` and `-` and must differ from the vote options. A failing
step prints the file, line, step, every problem and the full state after the step.
