module Views.ViewPlayerNotification exposing (view)

import Avatar
import Data
import Dict exposing (Dict)
import Html exposing (Html, div, text)
import Html.Attributes as HA exposing (class)
import Language exposing (Language)
import Maybe.Extra


view :
    Language
    -> Avatar.AvatarStorage
    -> Maybe Data.Game
    -> Dict String Data.GameUser
    -> String
    -> List String
    -> Html Never
view lang avatar game removedUser notificationId player =
    div [ class "notification-box" ]
        [ player
            |> List.filterMap
                (\id ->
                    Maybe.map .user game
                        |> Maybe.withDefault Dict.empty
                        |> Dict.get id
                        |> Maybe.map .user
                        |> Maybe.Extra.orElseLazy
                            (\() ->
                                Dict.get id removedUser
                            )
                        |> Maybe.map
                            (\user ->
                                div [ class "player" ]
                                    [ div [ class "player-image" ]
                                        [ Avatar.viewOrImg avatar user.img
                                        , if user.isGuest then
                                            Language.getTextOrPath lang
                                                [ "user-stats", "guest" ]
                                                |> text
                                                |> List.singleton
                                                |> div [ class "guest" ]

                                          else
                                            text ""
                                        ]
                                    , div [ class "player-name" ]
                                        [ text <| user.name ]
                                    ]
                            )
                )
            |> div [ class "player-list" ]
        , Language.getTextOrPath lang
            [ "theme", "event", "player-notification", notificationId ]
            |> text
            |> List.singleton
            |> div [ class "notification-text" ]
        ]
