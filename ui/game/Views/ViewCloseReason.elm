module Views.ViewCloseReason exposing (view)

import Dict
import Html exposing (Html, div, text)
import Html.Attributes exposing (class)
import Html.Events as HE
import Language exposing (Language)
import Maybe.Extra
import Network.NetworkManager exposing (DisruptionInfo)
import Time exposing (Posix)
import Views.ViewModal


view : Language -> Posix -> DisruptionInfo -> msg -> msg -> Html msg
view lang now info noop return =
    let
        -- milliseconds until the next reconnect attempt of the middleware
        remaining : Posix -> Int
        remaining latest =
            Maybe.withDefault 0 info.retryIn
                - (Time.posixToMillis now - Time.posixToMillis latest)
    in
    Views.ViewModal.viewCondClose False
        (Language.getTextOrPath lang
            [ "modals", "connection", "close", "title" ]
        )
        [ Language.getText lang
            [ "modals", "connection", "code", String.fromInt info.close.code ]
            |> Maybe.Extra.orElseLazy
                (\() ->
                    Language.getTextOrPath lang
                        [ "modals", "connection", "close", "desc" ]
                        |> Just
                )
            |> Maybe.withDefault ""
            |> text
            |> List.singleton
            |> div [ class "connection-error" ]
        , info.latest
            |> Maybe.map
                (\latest ->
                    div [ class "connection-reconnect" ]
                        [ text <|
                            if not <| Network.NetworkManager.canReconnect info then
                                Language.getTextOrPath lang
                                    [ "modals", "connection", "timeout" ]

                            else if remaining latest > 0 then
                                Dict.fromList
                                    [ ( "sec", String.fromInt <| (remaining latest + 999) // 1000 ) ]
                                    |> Language.getTextFormatOrPath lang
                                        [ "modals", "connection", "reconnect-in" ]

                            else
                                Language.getTextOrPath lang
                                    [ "modals", "connection", "reconnect" ]
                        ]
                )
            |> Maybe.withDefault (text "")
        , Html.button
            [ class "connection-go-back"
            , class "modal-button"
            , HE.onClick return
            ]
            [ Language.getTextOrPath lang
                [ "modals", "connection", "go-back" ]
                |> text
            ]
            |> List.singleton
            |> div [ class "modal-button-container" ]
        ]
        |> Html.map
            (\msg ->
                case msg of
                    Views.ViewModal.Close ->
                        noop

                    Views.ViewModal.Wrap x ->
                        x
            )
