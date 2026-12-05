module ReviewConfig exposing (config)

{-| Rules for `elm-review`, run by CI (.github/workflows/tests.yml) and locally with
`npx elm-review@2.13.5` from the repository root.

All rules of the installed review packages are enabled, except NoConfusingPrefixOperator: the
project prepends with `|> (++) prefix`, which that rule reports.

-}

import NoDebug.Log
import NoDebug.TodoOrToString
import NoDeprecated
import NoExposingEverything
import NoImportingEverything
import NoMissingTypeAnnotation
import NoMissingTypeAnnotationInLetIn
import NoMissingTypeExpose
import NoMultilineLeftPipe
import NoPrematureLetComputation
import NoUnused.CustomTypeConstructorArgs
import NoUnused.CustomTypeConstructors
import NoUnused.Dependencies
import NoUnused.Exports
import NoUnused.Modules
import NoUnused.Parameters
import NoUnused.Patterns
import NoUnused.Variables
import Review.Rule as Rule exposing (Rule)
import Simplify


config : List Rule
config =
    [ NoDebug.Log.rule
    , NoDebug.TodoOrToString.rule
        -- debug helpers and test programs; the optimized build strips ui/common/Debug
        |> Rule.ignoreErrorsForDirectories [ "ui/common/Debug/", "ui/dev/" ]
    , NoDeprecated.rule NoDeprecated.defaults
    , NoExposingEverything.rule
    , NoImportingEverything.rule []
    , NoMissingTypeAnnotation.rule
    , NoMissingTypeAnnotationInLetIn.rule
    , NoMissingTypeExpose.rule
    , NoPrematureLetComputation.rule
    , NoUnused.CustomTypeConstructorArgs.rule
        -- shows the parsed tokens with Debug.toString, which the rule can't see
        |> Rule.ignoreErrorsForFiles [ "ui/dev/Test/SystemChatParser.elm" ]
    , NoUnused.CustomTypeConstructors.rule []
    , NoUnused.Dependencies.rule
    , NoUnused.Exports.rule
        -- vendored library (bburdette/websocket): keep its API as published
        |> Rule.ignoreErrorsForDirectories [ "ui/vendor/" ]
    , NoUnused.Modules.rule
    , NoUnused.Parameters.rule
    , NoUnused.Patterns.rule
    , NoUnused.Variables.rule
    , Simplify.rule Simplify.defaults

    -- own rule: elm-format can't be configured to write multi-line `<|` chains as `|>`
    , NoMultilineLeftPipe.rule
        |> Rule.ignoreErrorsForDirectories [ "ui/vendor/" ]
    ]
