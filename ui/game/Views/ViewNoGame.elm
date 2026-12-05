module Views.ViewNoGame exposing (view)

import Html exposing (Html, div, text)
import Html.Attributes exposing (class)
import Html.Events as HE
import Language exposing (Language)


view : Language -> Bool -> Html ()
view lang isLoading =
    if isLoading then
        text ""

    else
        div [ class "frame-status" ]
            [ Language.getTextOrPath lang
                [ "game"
                , "loading"
                , "not-found"
                ]
                |> text
            , Html.button
                [ class "frame-go-back"
                , HE.onClick ()
                ]
                [ Language.getTextOrPath lang
                    [ "game", "loading", "go-back" ]
                    |> text
                ]
            ]
            |> List.singleton
            |> div [ class "frame-status-box" ]
