module Views.ViewRoomEditor exposing
    ( Msg(..)
    , handleNewRoleCount
    , view
    )

import Data
import Dict exposing (Dict)
import Html exposing (Html, div, text)
import Html.Attributes as HA exposing (class)
import Html.Events as HE
import Html.Lazy
import Json.Decode as JD
import Language exposing (Language)
import Language.Config as LangConfig exposing (LangConfig)
import Language.Info as LanguageInfo exposing (LanguageInfo, ThemeRawKey)
import ModeSetting
import Model exposing (EditorPage(..))
import Network exposing (EditGameConfig, editGameConfig)
import Set exposing (Set)
import Url
import Views.Icons
import Views.ViewModeSettings


type Msg
    = SetBuffer (Dict String Int) EditGameConfig
    | SetPage EditorPage
    | SendConf EditGameConfig
      -- a new value of a mode setting, or the rejected text of its input field
    | SetModeSetting String (Result String ModeSetting.SettingValue)
    | StartGame
    | ShowRoleInfo String
    | MissingImg String
    | Noop


viewPageSelector : Language -> EditorPage -> Html Msg
viewPageSelector lang page =
    List.map
        (\( theme, key ) ->
            Html.button
                [ HA.disabled <| page == theme
                , HE.onClick <| SetPage theme
                ]
                [ Language.getTextOrPath lang
                    [ "settings", "page", key ]
                    |> text
                ]
        )
        [ ( PageTheme, "theme" )
        , ( PageRole, "roles" )
        , ( PageOptions, "options" )
        ]
        |> div [ class "editor-page-selector" ]


handleNewRoleCount : Dict String Int -> String -> Maybe Int -> Msg
handleNewRoleCount config id value =
    case value of
        Nothing ->
            Noop

        Just new ->
            (\dict ->
                SetBuffer dict { editGameConfig | newConfig = Just dict }
            )
            <|
                if new == 0 then
                    Dict.remove id config

                else
                    Dict.insert id new config


showImg : Set String -> String -> String -> List String -> Html Msg
showImg missingImg imgClass fallback paths =
    let
        path : String
        path =
            paths
                |> List.filter (\x -> not <| Set.member x missingImg)
                |> List.head
                |> Maybe.withDefault fallback
    in
    Html.node "picture"
        [ class imgClass ]
        [ Html.source
            [ HA.attribute "srcset" path
            ]
            []
        , Html.img
            [ HA.src path
            , HE.on "error" <| JD.succeed <| MissingImg path
            , class imgClass
            ]
            []
        ]


{-| A role with its image, name and count. In a mode with factions the box is tinted with the color
of the role's default faction, and the name of the faction follows the name of the role.
-}
viewSingleRoleBox : Language -> Maybe ThemeRawKey -> LanguageInfo -> Dict String Int -> Set String -> Bool -> String -> Html Msg
viewSingleRoleBox =
    Html.Lazy.lazy7 <|
        \lang theme info config missingImg editable id ->
            let
                current : Int
                current =
                    Dict.get id config
                        |> Maybe.withDefault 0

                faction : Maybe String
                faction =
                    theme
                        |> Maybe.andThen (\( impl, _ ) -> LanguageInfo.defaultFaction info impl id)

                -- the browser ignores CSS variables in the style attributes of Elm, so the
                -- color goes into the properties themselves
                color : Maybe String
                color =
                    case ( theme, faction ) of
                        ( Just key, Just name ) ->
                            LanguageInfo.factionColors info key
                                |> List.filter (Tuple.first >> (==) name)
                                |> List.head
                                |> Maybe.map Tuple.second

                        _ ->
                            Nothing

                tint : String -> String
                tint value =
                    "color-mix(in srgb, " ++ value ++ " 35%, transparent)"
            in
            div
                (class "editor-role-box"
                    :: (color
                            |> Maybe.map
                                (\value ->
                                    HA.style "background-image"
                                        ("linear-gradient(" ++ tint value ++ ", " ++ tint value ++ ")")
                                )
                            |> Maybe.map List.singleton
                            |> Maybe.withDefault []
                       )
                )
                [ div
                    [ class "editor-role-info"
                    , HE.onClick <| ShowRoleInfo id
                    ]
                    [ text "i" ]
                , "/content/img/roles/"
                    ++ (case theme of
                            Just ( k, _ ) ->
                                Url.percentEncode k ++ "/"

                            Nothing ->
                                ""
                       )
                    ++ Url.percentEncode id
                    ++ ".png"
                    |> List.singleton
                    |> showImg missingImg "editor-role-image" "/content/img/assasin.svg"
                , div [ class "editor-role-name" ]
                    [ Language.getTextOrPath lang [ "theme", "character", id, "name" ]
                        |> text
                    , case faction of
                        Just name ->
                            Language.getTextOrPath lang [ "theme", "faction", name ]
                                |> text
                                |> List.singleton
                                |> div
                                    (class "editor-role-faction"
                                        :: (color
                                                |> Maybe.map (HA.style "background-color" >> List.singleton)
                                                |> Maybe.withDefault []
                                           )
                                    )

                        Nothing ->
                            text ""
                    ]
                , div
                    [ HA.classList
                        [ ( "editor-role-number", True )
                        , ( "editable", editable )
                        ]
                    ]
                    [ Html.input
                        [ HA.type_ "number"
                        , HA.min "0"
                        , HA.step "1"
                        , HA.max "500"
                        , String.fromInt current
                            |> HA.value
                        , HA.disabled <| not editable
                        , handleNewRoleCount config id
                            << String.toInt
                            |> HE.onInput
                        ]
                        []
                    , div
                        [ class "down"
                        , current
                            - 1
                            |> max 0
                            |> Just
                            |> handleNewRoleCount config id
                            |> HE.onClick
                        ]
                        []
                    , div
                        [ class "up"
                        , current
                            + 1
                            |> min 500
                            |> Just
                            |> handleNewRoleCount config id
                            |> HE.onClick
                        ]
                        []
                    ]
                ]


view :
    Language
    -> LangConfig
    -> Data.RoleTemplates
    -> Maybe ThemeRawKey
    -> Data.Game
    -> Bool
    -> EditorPage
    -> Set String
    -> Dict String String
    -> Html Msg
view lang langConfig roles theme game editable page missingImg settingDrafts =
    let
        config : LangConfig.LangConfigRaw
        config =
            LangConfig.unwrap langConfig

        maxPlayer : Int
        maxPlayer =
            if game.leaderIsPlayer then
                Dict.size game.user

            else
                Dict.size game.user - 1

        maxRoles : Int
        maxRoles =
            List.sum <| Dict.values game.config

        viewRoleBar : Html msg
        viewRoleBar =
            div
                [ HA.classList
                    [ ( "editor-bar-box", True )
                    , ( "overflow", maxRoles > maxPlayer )
                    ]
                ]
                [ div
                    [ class "editor-bar-fill-inner"
                    , (String.fromFloat <|
                        (*) 100 <|
                            clamp 0 1 <|
                                if maxPlayer == 0 then
                                    0

                                else
                                    toFloat maxRoles / toFloat maxPlayer
                      )
                        ++ "%"
                        |> HA.style "width"
                    ]
                    []
                    |> List.singleton
                    |> div [ class "editor-bar-fill-outer" ]
                , Dict.fromList
                    [ ( "roles", String.fromInt maxRoles )
                    , ( "player", String.fromInt maxPlayer )
                    ]
                    |> Language.getTextFormatOrPath lang
                        [ "settings", "bar", "stats" ]
                    |> text
                    |> List.singleton
                    |> div [ class "editor-bar-desc" ]
                ]

        viewCheckbox : String -> Bool -> Bool -> (Bool -> Msg) -> Html Msg
        viewCheckbox title enabled checked onChange =
            Html.label
                [ HA.classList
                    [ ( "disabled", not enabled )
                    ]
                ]
                [ Html.input
                    [ HA.type_ "checkbox"
                    , HA.checked checked
                    , HE.onCheck <|
                        if editable then
                            onChange

                        else
                            always Noop
                    , HA.disabled <| not <| editable && enabled
                    ]
                    []
                , Html.span [] [ text title ]
                ]

        viewThemeSelector2 : Bool -> Html Msg
        viewThemeSelector2 enabled =
            Dict.toList config.info.modes
                |> List.map
                    (\( system, info ) ->
                        div [ class "theme-selector-system" ]
                            [ div [ class "theme-selector-system-title" ]
                                [ Dict.get config.lang info.title
                                    |> Maybe.withDefault system
                                    |> text
                                ]
                            , Dict.get system config.info.modes
                                |> Maybe.map .themes
                                |> Maybe.withDefault Dict.empty
                                |> Dict.toList
                                |> List.map (Tuple.mapSecond .title)
                                |> List.map
                                    (\( key, names ) ->
                                        div
                                            [ HA.classList
                                                [ ( "theme-selector-variant", True )
                                                , ( "enabled", enabled )
                                                ]
                                            , HE.onClick <|
                                                if enabled then
                                                    SendConf
                                                        { editGameConfig
                                                            | theme = Just ( system, key )

                                                            -- After changing the configuration we have to
                                                            -- remove all ignored characters
                                                            , newConfig =
                                                                LangConfig.unwrap langConfig
                                                                    |> .info
                                                                    |> .modes
                                                                    |> Dict.get system
                                                                    |> Maybe.map .themes
                                                                    |> Maybe.withDefault Dict.empty
                                                                    |> Dict.get key
                                                                    |> Maybe.map .ignoreCharacter
                                                                    |> Maybe.map
                                                                        (\excl ->
                                                                            Dict.filter
                                                                                (\x _ -> not <| List.member x excl)
                                                                                game.config
                                                                        )
                                                        }

                                                else
                                                    Noop
                                            ]
                                            [ if game.theme == ( system, key ) then
                                                Views.Icons.svgTick
                                                    |> Html.map (always Noop)
                                                    |> List.singleton
                                                    |> div [ class "theme-selector-variant-current" ]

                                              else
                                                text ""
                                            , showImg missingImg
                                                "theme-selector-variant-img"
                                                "/content/img/system/icon-fallback.png"
                                                [ "/content/img/system/icons/" ++ system ++ "/" ++ key ++ ".png"
                                                , "/content/img/system/icons/" ++ system ++ ".png"
                                                ]
                                            , Dict.get config.lang names
                                                |> Maybe.withDefault key
                                                |> text
                                                |> List.singleton
                                                |> div [ class "theme-selector-variant-title" ]
                                            , Dict.keys names
                                                |> List.map
                                                    (\icon ->
                                                        Dict.get icon config.info.icons
                                                            |> Maybe.withDefault icon
                                                    )
                                                |> List.map
                                                    (\icon ->
                                                        Html.span
                                                            [ class "flag-icon"
                                                            , class <| "flag-icon-" ++ icon
                                                            ]
                                                            []
                                                    )
                                                |> div [ class "theme-selector-langs" ]
                                            ]
                                    )
                                |> div [ class "theme-selector-variants" ]
                            ]
                    )
                |> div [ class "theme-selector" ]
    in
    div [ class "editor" ]
        [ viewPageSelector lang page
        , viewRoleBar
        , case page of
            PageTheme ->
                div [ class "editor-content-theme" ]
                    [ viewThemeSelector2 editable ]

            PageRole ->
                div [ class "editor-content-roles" ]
                    [ theme
                        |> Maybe.andThen
                            (\key -> Maybe.map (\x -> ( x, key )) <| Dict.get (Tuple.first key) roles)
                        -- filter the list to have only allowed characters for the current theme
                        |> Maybe.map
                            (\( list, ( impl, ui ) ) ->
                                case
                                    LangConfig.unwrap langConfig
                                        |> .info
                                        |> .modes
                                        |> Dict.get impl
                                        |> Maybe.map .themes
                                        |> Maybe.withDefault Dict.empty
                                        |> Dict.get ui
                                        |> Maybe.map .ignoreCharacter
                                of
                                    Nothing ->
                                        list

                                    Just excl ->
                                        List.filter (\x -> not <| List.member x excl) list
                            )
                        |> Maybe.withDefault []
                        |> List.map
                            (viewSingleRoleBox lang theme config.info game.config missingImg editable)
                        |> div [ class "editor-roles" ]
                    ]

            PageOptions ->
                div [ class "editor-content-options" ]
                    [ div [ class "editor-checks" ]
                        [ viewCheckbox
                            (Language.getTextOrPath lang
                                [ "settings", "game-room", "leader-is-player" ]
                            )
                            True
                            game.leaderIsPlayer
                          <|
                            \new ->
                                SendConf
                                    { editGameConfig
                                        | leaderIsPlayer = Just new
                                    }
                        , viewCheckbox
                            (Language.getTextOrPath lang
                                [ "settings", "game-room", "dead-can-see-all-roles" ]
                            )
                            True
                            game.deadCanSeeAllRoles
                          <|
                            \new ->
                                SendConf
                                    { editGameConfig
                                        | newDeadCanSeeAllRoles = Just new
                                    }
                        , viewCheckbox
                            (Language.getTextOrPath lang
                                [ "settings", "game-room", "all-can-see-role-of-dead" ]
                            )
                            True
                            game.allCanSeeRoleOfDead
                          <|
                            \new ->
                                SendConf
                                    { editGameConfig
                                        | newAllCanSeeRoleOfDead = Just new
                                    }
                        , viewCheckbox
                            (Language.getTextOrPath lang
                                [ "settings", "game-room", "auto-start-votings" ]
                            )
                            (not game.leaderIsPlayer)
                            game.autostartVotings
                          <|
                            \new ->
                                SendConf
                                    { editGameConfig
                                        | autostartVotings = Just new
                                    }
                        , viewCheckbox
                            (Language.getTextOrPath lang
                                [ "settings", "game-room", "auto-finish-votings" ]
                            )
                            (not game.votingTimeout && not game.leaderIsPlayer)
                            game.autofinishVotings
                          <|
                            \new ->
                                SendConf
                                    { editGameConfig
                                        | autofinishVotings = Just new
                                    }
                        , viewCheckbox
                            (Language.getTextOrPath lang
                                [ "settings", "game-room", "votings-timeout" ]
                            )
                            (not game.autofinishVotings && not game.leaderIsPlayer)
                            game.votingTimeout
                          <|
                            \new ->
                                SendConf
                                    { editGameConfig
                                        | votingTimeout = Just new
                                    }
                        , viewCheckbox
                            (Language.getTextOrPath lang
                                [ "settings", "game-room", "auto-finish-rounds" ]
                            )
                            (not game.leaderIsPlayer)
                            game.autofinishRound
                          <|
                            \new ->
                                SendConf
                                    { editGameConfig
                                        | autofinishRound = Just new
                                    }
                        ]
                    , Views.ViewModeSettings.viewEditor lang
                        (theme
                            |> Maybe.map (Views.ViewModeSettings.settingsOf config.info)
                            |> Maybe.withDefault []
                        )
                        game
                        settingDrafts
                        editable
                        SetModeSetting
                        Noop
                    ]
        , if editable then
            div
                [ HA.classList
                    [ ( "start-button", True )
                    , maxRoles
                        /= maxPlayer
                        |> Tuple.pair "disabled"
                    ]
                , HE.onClick <|
                    if maxRoles /= maxPlayer then
                        Noop

                    else
                        StartGame
                ]
                [ Language.getTextOrPath lang
                    [ "settings", "game-room", "start" ]
                    |> text
                ]

          else
            text ""
        ]
