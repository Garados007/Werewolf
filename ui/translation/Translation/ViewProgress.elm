module Translation.ViewProgress exposing (view)

import Html exposing (Html, div, text)
import Html.Attributes exposing (class, style)


view : String -> Int -> Int -> Html msg
view title min max =
    div [ class "loading-box" ]
        [ div
            [ String.fromInt (100 * min // max)
                ++ "%"
                |> style "width"
            ]
            []
            |> List.singleton
            |> div [ class "loading-progress" ]
        , div [ class "loading-state" ]
            [ text title ]
        ]
        |> List.singleton
        |> div [ class "loading-full" ]
