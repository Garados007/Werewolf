module Markup exposing (Block(..), Inline(..), parse, view)

{-| A small subset of Markdown for texts from the language files:

  - `*emphasis*` and `**strong**` (not nested),
  - a line break stays a line break, an empty line starts a new paragraph,
  - lines that start with `-` are the items of a list.

A marker without its partner stays as it is. The result only has text nodes, so a text can't add
HTML of its own.

-}

import Html exposing (Html)


{-| A paragraph (its lines) or a list (its items).
-}
type Block
    = Paragraph (List (List Inline))
    | BulletList (List (List Inline))


type Inline
    = Plain String
    | Emphasis String
    | Strong String


type Line
    = TextLine String
    | ItemLine String
    | EmptyLine


parse : String -> List Block
parse text =
    let
        classify : String -> Line
        classify line =
            let
                trimmed : String
                trimmed =
                    String.trim line
            in
            if trimmed == "" then
                EmptyLine

            else if String.startsWith "- " trimmed then
                ItemLine (String.trim <| String.dropLeft 2 trimmed)

            else
                TextLine trimmed

        close : Maybe Block -> List Block -> List Block
        close current blocks =
            case current of
                Just (Paragraph lines) ->
                    Paragraph (List.reverse lines) :: blocks

                Just (BulletList items) ->
                    BulletList (List.reverse items) :: blocks

                Nothing ->
                    blocks

        step : Line -> ( Maybe Block, List Block ) -> ( Maybe Block, List Block )
        step line ( current, blocks ) =
            case ( line, current ) of
                ( EmptyLine, _ ) ->
                    ( Nothing, close current blocks )

                ( TextLine x, Just (Paragraph lines) ) ->
                    ( Just <| Paragraph (inlines x :: lines), blocks )

                ( TextLine x, _ ) ->
                    ( Just <| Paragraph [ inlines x ], close current blocks )

                ( ItemLine x, Just (BulletList items) ) ->
                    ( Just <| BulletList (inlines x :: items), blocks )

                ( ItemLine x, _ ) ->
                    ( Just <| BulletList [ inlines x ], close current blocks )
    in
    String.lines text
        |> List.map classify
        |> List.foldl step ( Nothing, [] )
        |> (\( current, blocks ) -> close current blocks)
        |> List.reverse


inlines : String -> List Inline
inlines text =
    splitPairs "**" text
        |> List.concatMap
            (\( strong, part ) ->
                if strong then
                    [ Strong part ]

                else
                    splitPairs "*" part
                        |> List.map
                            (\( emphasis, x ) ->
                                if emphasis then
                                    Emphasis x

                                else
                                    Plain x
                            )
            )


{-| The parts of a text between pairs of markers; `True` for a part inside a pair. A last marker
without a partner stays in the text.
-}
splitPairs : String -> String -> List ( Bool, String )
splitPairs marker text =
    let
        parts : List String
        parts =
            String.split marker text

        count : Int
        count =
            List.length parts

        paired : List String
        paired =
            if modBy 2 count == 0 then
                List.take (count - 2) parts ++ [ String.join marker (List.drop (count - 2) parts) ]

            else
                parts
    in
    paired
        |> List.indexedMap (\index part -> ( modBy 2 index == 1, part ))
        |> List.filter (\( _, part ) -> part /= "")


view : String -> List (Html msg)
view text =
    let
        viewInline : Inline -> Html msg
        viewInline inline =
            case inline of
                Plain x ->
                    Html.text x

                Emphasis x ->
                    Html.em [] [ Html.text x ]

                Strong x ->
                    Html.strong [] [ Html.text x ]

        viewLine : List Inline -> List (Html msg)
        viewLine =
            List.map viewInline
    in
    parse text
        |> List.map
            (\block ->
                case block of
                    Paragraph lines ->
                        lines
                            |> List.map viewLine
                            |> List.intersperse [ Html.br [] [] ]
                            |> List.concat
                            |> Html.p []

                    BulletList items ->
                        items
                            |> List.map (viewLine >> Html.li [])
                            |> Html.ul []
            )
