module Views.ViewWinners exposing (view)

import Avatar
import Data
import Dict exposing (Dict)
import Html exposing (Html, div, text)
import Html.Attributes as HA exposing (class)
import Language exposing (Language)
import Level exposing (Level, LevelData)
import Time exposing (Posix)


{-| The winners of a game with the text of the win that ended it. Each winner shows the role
(the roles one after the other for a player who changed their role) and the faction at the end
of the game, in the color of the faction (`colors`: faction -> CSS color of the current theme).
Below them the spare cards of the players and the cards nobody got.
-}
view :
    Language
    -> Avatar.AvatarStorage
    -> Posix
    -> Dict String Level
    -> List ( String, String )
    -> Data.Game
    -> List String
    -> Html Never
view lang avatar now levels colors game winners =
    let
        viewWin : Html Never
        viewWin =
            -- a win without a text (the engine's own win of a mode without factions) shows nothing
            case game.win |> Maybe.andThen (\win -> Language.getText lang [ "theme", "win", win ]) of
                Just winText ->
                    div [ class "winner-win" ] [ text winText ]

                Nothing ->
                    text ""

        roleNames : List String -> String
        roleNames =
            List.map (\key -> Language.getTextOrPath lang [ "theme", "character", key, "name" ])
                >> String.join ", "

        viewCards : Html Never
        viewCards =
            (game.spares
                |> Dict.toList
                |> List.map
                    (\( id, roles ) ->
                        Dict.fromList
                            [ ( "name"
                              , Dict.get id game.user
                                    |> Maybe.map (.user >> .name)
                                    |> Maybe.withDefault id
                              )
                            , ( "roles", roleNames roles )
                            ]
                            |> Language.getTextFormatOrPath lang [ "modals", "winner", "spares" ]
                    )
            )
                ++ (if List.isEmpty game.unused then
                        []

                    else
                        [ Dict.singleton "roles" (roleNames game.unused)
                            |> Language.getTextFormatOrPath lang [ "modals", "winner", "unused" ]
                        ]
                   )
                |> List.map (text >> List.singleton >> div [])
                |> div [ class "winner-cards" ]
    in
    winners
        |> List.map
            (\winner ->
                let
                    img : String
                    img =
                        Dict.get winner game.user
                            |> Maybe.map (.user >> .img)
                            |> Maybe.withDefault ""

                    name : String
                    name =
                        Dict.get winner game.user
                            |> Maybe.map (.user >> .name)
                            |> Maybe.withDefault winner

                    isGuest : Bool
                    isGuest =
                        Dict.get winner game.user
                            |> Maybe.map (.user >> .isGuest)
                            |> Maybe.withDefault False

                    roleName : String -> String
                    roleName key =
                        Language.getTextOrPath lang [ "theme", "character", key, "name" ]

                    role : String
                    role =
                        case Dict.get winner game.rolePaths of
                            Just path ->
                                path
                                    |> List.map roleName
                                    |> String.join " → "

                            Nothing ->
                                Dict.get winner game.user
                                    |> Maybe.andThen .role
                                    |> Maybe.andThen .role
                                    |> Maybe.withDefault "unknown"
                                    |> roleName

                    faction : Maybe String
                    faction =
                        Dict.get winner game.factions

                    color : Maybe String
                    color =
                        faction
                            |> Maybe.andThen
                                (\f ->
                                    colors
                                        |> List.filter (Tuple.first >> (==) f)
                                        |> List.head
                                        |> Maybe.map Tuple.second
                                )

                    level : LevelData
                    level =
                        Dict.get winner levels
                            |> Maybe.map (Level.getData now)
                            |> Maybe.withDefault
                                { level = 0
                                , xp = 0
                                , maxXp = 0
                                }

                    colored : String -> List (Html.Attribute Never)
                    colored property =
                        color
                            |> Maybe.map (HA.style property >> List.singleton)
                            |> Maybe.withDefault []
                in
                div [ class "winner" ]
                    [ div
                        (HA.classList [ ( "image", True ), ( "faction-colored", color /= Nothing ) ]
                            :: colored "outline-color"
                        )
                        [ Avatar.viewOrImg avatar img
                        , if isGuest then
                            Language.getTextOrPath lang
                                [ "user-stats", "guest" ]
                                |> text
                                |> List.singleton
                                |> div [ class "guest" ]

                          else
                            text ""
                        ]
                    , div [ class "name" ]
                        [ text name ]
                    , div [ class "role" ]
                        [ text role ]
                    , case faction of
                        Just f ->
                            Language.getTextOrPath lang [ "theme", "faction", f ]
                                |> text
                                |> List.singleton
                                |> div (class "faction" :: colored "color")

                        Nothing ->
                            text ""
                    , div
                        [ class "user-info-level" ]
                        [ div [ class "text" ]
                            [ div [] [ text "Level" ]
                            , div [] [ text <| String.fromInt level.level ]
                            ]
                        , div [ class "outer" ]
                            [ div
                                [ HA.style "width" <|
                                    (\x -> String.fromFloat x ++ "%") <|
                                        if level.xp == level.maxXp then
                                            100

                                        else
                                            100 * toFloat level.xp / toFloat level.maxXp
                                ]
                                []
                            ]
                        ]
                    ]
            )
        |> div [ class "winner-box" ]
        |> (\box -> [ viewWin, box, viewCards ])
        |> div []
