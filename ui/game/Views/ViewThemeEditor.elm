module Views.ViewThemeEditor exposing (Event(..), Model, Msg(..), Page, getChanges, init, update, view)

import Color
import Color.Convert as CC
import ColorPicker
import Data
import Dict exposing (Dict)
import Html exposing (Html, div)
import Html.Attributes as HA exposing (class)
import Html.Events as HE
import Language exposing (Language)
import Network exposing (EditUserConfig, editUserConfig)


type alias Model =
    { config : Data.UserConfig
    , picker : ColorPicker.State
    , page : Page
    }


{-| The tabs of the settings window: the own appearance, or the options of the current room.
-}
type Page
    = PageLook
    | PageRoom


type Msg
    = UpdateBgUrl String
    | SetPicker ColorPicker.Msg
    | SetPage Page
      -- a message of the read-only room options
    | Ignore
    | DoEvent Event


type Event
    = Send EditUserConfig
    | SetLang String
    | Return


init : Data.UserConfig -> Model
init config =
    { config = config
    , picker = ColorPicker.empty
    , page = PageLook
    }


{-| The settings window. With a room the window has a second tab that shows the room options
(`room`, read-only).
-}
view : Language -> Dict String String -> Model -> String -> Maybe (Html ()) -> Html Msg
view lang flags model selLang room =
    case room of
        Nothing ->
            viewLook lang flags model selLang

        Just roomView ->
            div [ class "settings-window" ]
                [ [ ( PageLook, "look" ), ( PageRoom, "room" ) ]
                    |> List.map
                        (\( page, key ) ->
                            Html.button
                                [ HA.disabled <| model.page == page
                                , HE.onClick <| SetPage page
                                ]
                                [ Language.getTextOrPath lang
                                    [ "modals", "theme-editor", "page", key ]
                                    |> Html.text
                                ]
                        )
                    |> div [ class "editor-page-selector" ]
                , case model.page of
                    PageLook ->
                        viewLook lang flags model selLang

                    PageRoom ->
                        Html.map (always Ignore) roomView
                ]


viewLook : Language -> Dict String String -> Model -> String -> Html Msg
viewLook lang flags model selLang =
    div [ class "theme-editor" ]
        [ div [ class "pane", class "return" ]
            [ Html.button
                [ HE.onClick <| DoEvent Return ]
                [ Language.getTextOrPath lang
                    [ "modals", "theme-editor", "go-back" ]
                    |> Html.text
                ]
            ]
        , div [ class "pane" ]
            [ ColorPicker.view
                (CC.hexToColor model.config.theme
                    |> Result.toMaybe
                    |> Maybe.withDefault Color.white
                )
                model.picker
                |> Html.map SetPicker
                |> List.singleton
                |> div [ class "group" ]
            , div [ class "group" ]
                [ Html.input
                    [ HA.type_ "url"
                    , HA.value model.config.background

                    -- server limit: url-max-length in config.ini
                    , HA.maxlength 512
                    , Language.getTextOrPath lang
                        [ "modals", "theme-editor", "background-url" ]
                        |> HA.placeholder
                    , HE.onInput UpdateBgUrl
                    ]
                    []
                , Html.img
                    [ HA.src model.config.background ]
                    []
                ]
            ]
        , Dict.toList flags
            |> List.map
                (\( id, css ) ->
                    Html.span
                        [ class "flag-icon"
                        , class <| "flag-icon-" ++ css
                        , HE.onClick <| DoEvent <| SetLang id
                        ]
                        []
                        |> List.singleton
                        |> div
                            [ id
                                == selLang
                                |> Tuple.pair "selected"
                                |> List.singleton
                                |> HA.classList
                            ]
                )
            |> div [ class "pane", class "countries" ]
        ]


update : Msg -> Model -> ( Model, List Event )
update msg model =
    case msg of
        UpdateBgUrl newUrl ->
            { model
                | config =
                    model.config
                        |> (\config ->
                                { config
                                    | background = newUrl
                                }
                           )
            }
                |> (\new -> ( new, getChanges model new ))

        SetPicker sub ->
            let
                ( newState, newColor ) =
                    ColorPicker.update sub
                        (CC.hexToColor model.config.theme
                            |> Result.toMaybe
                            |> Maybe.withDefault Color.white
                        )
                        model.picker

                newModel : Model
                newModel =
                    { model
                        | config =
                            model.config
                                |> (\config ->
                                        { config
                                            | theme =
                                                newColor
                                                    |> Maybe.map CC.colorToHex
                                                    |> Maybe.withDefault config.theme
                                        }
                                   )
                        , picker = newState
                    }
            in
            ( newModel, getChanges model newModel )

        SetPage page ->
            ( { model | page = page }, [] )

        Ignore ->
            ( model, [] )

        DoEvent event ->
            ( model, [ event ] )


getChanges : Model -> Model -> List Event
getChanges old new =
    { editUserConfig
        | newTheme =
            if new.config.theme == old.config.theme then
                Nothing

            else
                Just new.config.theme
        , newBackground =
            if new.config.background == old.config.background then
                Nothing

            else
                Just new.config.background
    }
        |> (\conf ->
                if conf == editUserConfig then
                    []

                else
                    [ Send conf ]
           )
