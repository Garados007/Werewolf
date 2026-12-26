module Views.ViewModeSettings exposing
    ( settingsOf
    , viewEditor
    )

{-| The settings of the game mode in the room editor: controls for the leader, read-only for the
other players. Titles, descriptions and option names come from the texts
`theme.setting.<name>.*`; a description may use the markup of `Markup`.
-}

import Data
import Dict exposing (Dict)
import Html exposing (Html, div, text)
import Html.Attributes as HA exposing (class)
import Html.Events as HE
import Json.Decode as JD
import Language exposing (Language)
import Language.Info exposing (LanguageInfo, ThemeRawKey)
import Markup
import ModeSetting exposing (SettingInfo, SettingType(..), SettingValue(..))


{-| The setting descriptors of the mode of a theme.
-}
settingsOf : LanguageInfo -> ThemeRawKey -> List SettingInfo
settingsOf info ( mode, _ ) =
    Dict.get mode info.modes
        |> Maybe.map .settings
        |> Maybe.withDefault []


{-| The value of a setting in the game, or its default.
-}
valueOf : Dict String SettingValue -> SettingInfo -> Maybe SettingValue
valueOf values info =
    (case Dict.get info.name values of
        Just value ->
            Just value

        Nothing ->
            info.default
    )
        |> Maybe.map (ModeSetting.normalize info)


title : Language -> SettingInfo -> String
title lang info =
    Language.getText lang [ "theme", "setting", info.name, "title" ]
        |> Maybe.withDefault info.name


description : Language -> SettingInfo -> Html msg
description lang info =
    case Language.getText lang [ "theme", "setting", info.name, "description" ] of
        Just desc ->
            div [ class "mode-setting-description" ] (Markup.view desc)

        Nothing ->
            text ""


optionTitle : Language -> SettingInfo -> String -> String
optionTitle lang info option =
    Language.getText lang [ "theme", "setting", info.name, "options", option ]
        |> Maybe.withDefault option


playerName : Data.Game -> Maybe String -> Language -> String
playerName game id lang =
    id
        |> Maybe.andThen (\x -> Dict.get x game.user)
        |> Maybe.map (.user >> .name)
        |> Maybe.withDefault
            (Language.getTextOrPath lang [ "settings", "mode-settings", "no-player" ])


{-| The players a character setting can choose: everyone in the room, the leader only if they
play.
-}
players : Data.Game -> List ( String, String )
players game =
    Dict.toList game.user
        |> List.filter (\( id, _ ) -> game.leaderIsPlayer || id /= game.leader)
        |> List.map (\( id, entry ) -> ( id, entry.user.name ))
        |> List.sortBy Tuple.second


{-| The controls for all settings. `onChange` gets the new value of a setting, or the text of an
input field that failed the checks of the UI (it stays in `drafts` until a valid value replaces
it); the server checks every value again.
-}
viewEditor :
    Language
    -> List SettingInfo
    -> Data.Game
    -> Dict String String
    -> Bool
    -> (String -> Result String SettingValue -> msg)
    -> msg
    -> Html msg
viewEditor lang settings game drafts editable onChange noop =
    if List.isEmpty settings then
        text ""

    else
        div [ class "mode-settings" ]
            [ Html.h3 []
                [ Language.getTextOrPath lang [ "settings", "mode-settings", "title" ]
                    |> text
                ]
            , settings
                |> List.map (viewControl lang game drafts editable onChange noop)
                |> div [ class "mode-settings-list" ]
            ]


viewControl :
    Language
    -> Data.Game
    -> Dict String String
    -> Bool
    -> (String -> Result String SettingValue -> msg)
    -> msg
    -> SettingInfo
    -> Html msg
viewControl lang game drafts editable onChange noop info =
    let
        value : Maybe SettingValue
        value =
            valueOf game.settings info

        draft : Maybe String
        draft =
            Dict.get info.name drafts

        send : SettingValue -> msg
        send new =
            if editable then
                onChange info.name (Ok new)

            else
                noop

        sendText : String -> msg
        sendText new =
            if editable then
                ModeSetting.parse info new
                    |> Result.mapError (always new)
                    |> onChange info.name

            else
                noop

        fieldText : (SettingValue -> Maybe String) -> String
        fieldText toText =
            case draft of
                Just x ->
                    x

                Nothing ->
                    value
                        |> Maybe.andThen toText
                        |> Maybe.withDefault ""

        onInputChange : (String -> msg) -> Html.Attribute msg
        onInputChange handler =
            HE.on "change" (JD.map handler HE.targetValue)

        control : Html msg
        control =
            case info.type_ of
                TypeBool ->
                    Html.input
                        [ HA.type_ "checkbox"
                        , HA.checked (value == Just (SettingBool True))
                        , HA.disabled (not editable)
                        , HE.onCheck (SettingBool >> send)
                        ]
                        []

                TypeInt ->
                    Html.input
                        ([ HA.type_ "number"
                         , HA.value
                            (fieldText
                                (\x ->
                                    case x of
                                        SettingInt number ->
                                            Just (String.fromInt number)

                                        _ ->
                                            Nothing
                                )
                            )
                         , HA.disabled (not editable)
                         , onInputChange sendText
                         ]
                            ++ (info.min |> Maybe.map (String.fromInt >> HA.min) |> Maybe.map List.singleton |> Maybe.withDefault [])
                            ++ (info.max |> Maybe.map (String.fromInt >> HA.max) |> Maybe.map List.singleton |> Maybe.withDefault [])
                        )
                        []

                TypeString ->
                    Html.input
                        [ HA.type_ "text"
                        , HA.value
                            (fieldText
                                (\x ->
                                    case x of
                                        SettingString text ->
                                            Just text

                                        _ ->
                                            Nothing
                                )
                            )
                        , HA.disabled (not editable)
                        , onInputChange sendText
                        ]
                        []

                TypeOption ->
                    Html.select
                        [ HA.disabled (not editable)
                        , onInputChange (SettingString >> send)
                        ]
                        (List.map
                            (\option ->
                                Html.option
                                    [ HA.value option
                                    , HA.selected (value == Just (SettingString option))
                                    ]
                                    [ text <| optionTitle lang info option ]
                            )
                            info.options
                        )

                TypeCharacter ->
                    Html.select
                        [ HA.disabled (not editable)
                        , onInputChange
                            (\new ->
                                if new == "" then
                                    send (SettingCharacter Nothing)

                                else
                                    send (SettingCharacter (Just new))
                            )
                        ]
                        (( "", playerName game Nothing lang )
                            :: players game
                            |> List.map
                                (\( id, name ) ->
                                    Html.option
                                        [ HA.value id
                                        , HA.selected
                                            (case value of
                                                Just (SettingCharacter (Just x)) ->
                                                    x == id

                                                _ ->
                                                    id == ""
                                            )
                                        ]
                                        [ text name ]
                                )
                        )

        problem : Maybe String
        problem =
            case draft of
                Just x ->
                    case ModeSetting.parse info x of
                        Err error ->
                            Just error

                        Ok _ ->
                            Nothing

                Nothing ->
                    Nothing
    in
    Html.label
        [ HA.classList
            [ ( "mode-setting", True )
            , ( "disabled", not editable )
            , ( "invalid", problem /= Nothing )
            ]
        ]
        [ div [ class "mode-setting-head" ]
            [ Html.span [ class "mode-setting-title" ] [ text <| title lang info ]
            , case problem of
                Just error ->
                    Html.span [ class "mode-setting-problem" ] [ text error ]

                Nothing ->
                    text ""
            , control
            ]
        , description lang info
        ]
