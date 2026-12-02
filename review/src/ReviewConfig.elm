module ReviewConfig exposing (config)

{-| Rules for `elm-review`, run by CI (.github/workflows/tests.yml) and locally with

    npx elm-review@2.13.5

from the repository root.

Only rules that pass on the whole UI are enabled. Stricter rules (unused code, missing type
annotations, Simplify, ...) need a cleanup first and are added one at a time.

-}

import NoDebug.Log
import NoUnused.Dependencies
import NoUnused.Modules
import Review.Rule exposing (Rule)


config : List Rule
config =
    [ NoDebug.Log.rule
    , NoUnused.Dependencies.rule
    , NoUnused.Modules.rule
    ]
