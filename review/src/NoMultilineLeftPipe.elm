module NoMultilineLeftPipe exposing (rule)

{-| Reports `<|` chains that span several lines and rewrites them as `|>` chains.

elm-format puts a multi-line `<|` at the end of the line and indents the rest, which hides the
operator. A `|>` chain starts every step on its own line instead:

    -- reported
    Just <|
        Views.ViewThemeEditor.init <|
            model.bufferedConfig

    -- fixed
    model.bufferedConfig
        |> Views.ViewThemeEditor.init
        |> Just

Not reported:

  - chains that fit on one line, like `text <| String.fromInt count`;
  - chains whose last argument is a lambda, `if`, `case` or `let` (e.g. `test "name" <| \() -> ...`),
    because these would need parentheses at the start of a `|>` chain.

A chain with a comment between its steps is reported without a fix.

-}

import Elm.Syntax.Expression as Expression exposing (Expression)
import Elm.Syntax.Node as Node exposing (Node)
import Elm.Syntax.Range exposing (Range)
import Review.Fix as Fix
import Review.Rule as Rule exposing (Rule)


type alias Context =
    { extract : Range -> String
    , chainMembers : List Range
    }


rule : Rule
rule =
    Rule.newModuleRuleSchemaUsingContextCreator "NoMultilineLeftPipe" initialContext
        |> Rule.withExpressionEnterVisitor expressionVisitor
        |> Rule.providesFixesForModuleRule
        |> Rule.fromModuleRuleSchema


initialContext : Rule.ContextCreator () Context
initialContext =
    Rule.initContextCreator
        (\extract () -> { extract = extract, chainMembers = [] })
        |> Rule.withSourceCodeExtractor


expressionVisitor : Node Expression -> Context -> ( List (Rule.Error {}), Context )
expressionVisitor node context =
    case Node.value node of
        Expression.OperatorApplication "<|" _ left right ->
            if List.member (Node.range node) context.chainMembers then
                ( [], context )

            else
                let
                    ( functions, innerRanges, argument ) =
                        collectChain [ left ] [] right
                in
                ( checkChain context node (List.reverse functions) argument
                , { context | chainMembers = innerRanges ++ context.chainMembers }
                )

        _ ->
            ( [], context )


{-| Splits `f1 <| f2 <| ... <| arg` into the functions (innermost first), the ranges of the
nested `<|` nodes and the argument.
-}
collectChain : List (Node Expression) -> List Range -> Node Expression -> ( List (Node Expression), List Range, Node Expression )
collectChain functions innerRanges right =
    case Node.value right of
        Expression.OperatorApplication "<|" _ left next ->
            collectChain (left :: functions) (Node.range right :: innerRanges) next

        _ ->
            ( functions, innerRanges, right )


{-| `functions` is outermost first.
-}
checkChain : Context -> Node Expression -> List (Node Expression) -> Node Expression -> List (Rule.Error {})
checkChain context node functions argument =
    let
        operands : List ( Node Expression, Node Expression )
        operands =
            List.map2 Tuple.pair functions (List.drop 1 functions ++ [ argument ])

        multiline : Bool
        multiline =
            List.any
                (\( fn, next ) -> (Node.range fn).end.row /= (Node.range next).start.row)
                operands

        onlyOperators : Bool
        onlyOperators =
            List.all
                (\( fn, next ) ->
                    context.extract { start = (Node.range fn).end, end = (Node.range next).start }
                        |> String.replace "<|" ""
                        |> String.trim
                        |> String.isEmpty
                )
                operands
    in
    if not multiline || needsParentheses argument then
        []

    else
        let
            range : Range
            range =
                Node.range node

            reportRange : Range
            reportRange =
                List.head functions
                    |> Maybe.map Node.range
                    |> Maybe.withDefault range

            indent : String
            indent =
                String.repeat (range.start.column - 1 + 4) " "

            replacement : String
            replacement =
                context.extract (Node.range argument)
                    ++ String.concat
                        (List.map
                            (\fn -> "\n" ++ indent ++ "|> " ++ context.extract (Node.range fn))
                            (List.reverse functions)
                        )

            details : List String
            details =
                [ "elm-format puts a multi-line `<|` at the end of the line, where it is easy to miss. Write the chain with `|>`, so every step starts its own line."
                , "`<|` on one line and `<|` before a lambda, `if`, `case` or `let` are fine."
                ]
        in
        if onlyOperators then
            [ Rule.errorWithFix
                { message = "Multi-line `<|` chain, use `|>` instead", details = details }
                reportRange
                [ Fix.replaceRangeBy range replacement ]
            ]

        else
            [ Rule.error
                { message = "Multi-line `<|` chain, use `|>` instead"
                , details = details ++ [ "There is a comment between the steps, so this has to be fixed by hand." ]
                }
                reportRange
            ]


needsParentheses : Node Expression -> Bool
needsParentheses node =
    case Node.value node of
        Expression.LambdaExpression _ ->
            True

        Expression.IfBlock _ _ _ ->
            True

        Expression.CaseExpression _ ->
            True

        Expression.LetExpression _ ->
            True

        _ ->
            False
