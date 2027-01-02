# Structure of basic tests

> These lists are not exhaustive. It is enough to have *some* tests listed for
> each function to ensure full coverage.

Each group tests a specific part of the `w5logic` language and the core systems.

- `BasicRoles`: Checks if we can transition between phases and have a basic
  voting system setup.
- `ChatRooms`: Checks the chat room functions: rooms by name, id and ids,
  members, pinned rooms that end with their scene, and `ChatId` comparisons.
- `Expressions`: Checks the operators: precedence, grouping and their results; an `if` and an
  `if let` without `else` as optional values; `min` and `max`
- `Factions`: Checks factions: the default faction of a character (own line or
  inherited from a base), undealt characters without one, comparisons, `in`,
  labels with a faction value, changing a faction in a game, and the win
  shorthand `faction Name;` with and without `func winner`; the winner keeps
  the name of its win.
- `Filter`: Checks filter operations
- `Inheritance`: Checks that elements inherit the members of their bases
- `Invariants`: Checks the invariants: the built-ins only an invariant may use
  (`role`, `seen_role`, `voters`, `choice`, `options`, `$phase`, `$scene`,
  `$game_running`, `$game_over`, `@winner`, `$win`), `assert` with the debug form of
  its arguments, and `#if` in an invariant.
- `LabelVisibility`: Checks if the visibility settings of label works.
- `ModeSettings`: Checks mode settings: a setting of every type with its
  restriction and default, inherited settings and changed defaults, a setting of
  only one real mode behind `#if`, `setting(name)` in a scene, a `view` and
  `valid_usage`, the validation of the values and the reset when the mode
  changes.
- `RandomStuff`: Checks any rng related functions
- `RoleChange`: Checks `change_role`: labels move to the new role unless they
  are `role_bound`, the faction, views, chat rooms, votings and sequences follow
  the player, and a role change inside `create` is refused.
- `Seating`: Checks `left_of`, `right_of` and `neighbours`: the circle of seats,
  disabled players skipped on both sides, a disabled character's own neighbours,
  two and one living players, and the seating order of a scenario (`seat:`).
- `RealModes`: Two real modes in one group: a class set per mode with only the
  classes the mode uses, and `#if` on the facts of a mode (its base, characters
  and flags), resolved at compile time.
- `Spares`: Checks spare cards: `spare N;`, the deal in the engine with
  `select_spares`, `spares($c)`, `has_faction` on role values, role values as
  voting choices (`@chosen_role`) and the spare and unused cards of a scenario.
- `SimpleGeneration`: Check if code generation works at all and we get usuable
  output.
- `Templates`: Checks template functions: inlined calls in expressions, pipes
  that call a template for each element, named arguments, nested and inherited
  templates, arguments computed once.
- `WinLock`: Checks `unlock_win()`: a mode that calls it starts each game with
  its win conditions locked until the first call.

The following language functions are tested in ...

| Name | Group |
|-|-|
| `... \| filter` | `Filter`, `LabelVisibility` |
| `... \| get` | `LabelVisibility` |
| `... \| has` | `Filter` |
| `... \| has_character` | `Filter` |
| `... \| has_faction` | `Factions`, `Spares` |
| `... \| has_not` | `Filter` |
| `... \| has_not_character` | `Filter` |
| `... \| has_not_faction` | `Factions`, `Spares` |
| `add` | `BasicRoles`, `Filter`, `LabelVisibility`, `RandomStuff` |
| `add_to_chat` | `ChatRooms` |
| `change_role` | `RoleChange`, `Spares` |
| `assert` (invariant only) | `Invariants` |
| `choice` (invariant only) | `Invariants` |
| `empty` | `Filter` |
| `faction_of` | `Factions` |
| `get` | `LabelVisibility`, `RandomStuff` |
| `get_chat_members` | `ChatRooms` |
| `get_chats` | `ChatRooms` |
| `get_with` | `LabelVisibility` |
| `get2` | `RandomStuff` |
| `has` | `Filter` |
| `has_character` | `Filter` |
| `has_faction` | `Factions` |
| `has_not` | `Filter` |
| `has_not_character` | `Filter` |
| `has_not_faction` | `Factions` |
| `labels` | `LabelVisibility` |
| `left_of` | `Seating` |
| `length` | `Filter`, `RandomStuff` |
| `max` | `Expressions` |
| `min` | `Expressions` |
| `neighbours` | `Seating` |
| `options` (invariant only) | `Invariants` |
| `pin_chat_to_current_scene` | `ChatRooms` |
| `rand` | `RandomStuff` |
| `remove_chat` | `ChatRooms` |
| `remove_from_chat` | `ChatRooms` |
| `right_of` | `Seating` |
| `role` (invariant only) | `Invariants` |
| `seen_role` (invariant only) | `Invariants` |
| `setting` | `ModeSettings` |
| `set_faction` | `Factions` |
| `set_invisible` | `LabelVisibility` |
| `set_visible` | `LabelVisibility` |
| `shuffle` | `RandomStuff` |
| `spares` | `Spares` |
| `spawn_chat` | `ChatRooms` |
| `split` | `RandomStuff` |
| `unlock_win` | `WinLock` |
| `voters` (invariant only) | `Invariants` |

The following language statements are tested in ...

| Name | Group |
|-|-|
| `for let ...` | `RandomStuff` |
| `if let ...` | `BasicRoles`, `LabelVisibility`, `RandomStuff` |
| `spawn voting ...` | `BasicRoles` |
| `spawn voting ... with choices` | `BasicRoles`, `Spares` (role values) |
