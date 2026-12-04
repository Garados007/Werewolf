module LobbyInput exposing (ConnectInfo, Error(..), Model, Msg(..), fixPath, init, singleLang, singleLangBlock, update, view, viewBanner)

import Config
import Html exposing (Html, div, text)
import Html.Attributes as HA exposing (class)
import Html.Events as HE
import Html.Tools exposing (onNotShiftEnter)
import Language exposing (Language)
import Pronto
import Triple
import Views.ViewLayout as Layout


type alias Model =
    { lobbyToken : String
    , dev : Bool
    , error : Maybe Error
    , loading : Bool
    }


type Msg
    = Input String
    | SelectJoin
    | GotJoinToken (Maybe Pronto.JoinTokenInfo)
    | SelectCreate
    | GotCreateServer (Maybe Pronto.TargetHost)
    | RemoveError


type alias ConnectInfo =
    { server : String
    , api : String
    , lobby : Maybe String
    }


type Error
    = InvalidLobbyToken
    | NoServerFound


init : Bool -> Model
init dev =
    { lobbyToken = ""
    , error = Nothing
    , dev = dev
    , loading = False
    }


singleLangBlock : Language -> List String -> List (Html msg)
singleLangBlock lang =
    List.singleton
        << singleLang lang


singleLang : Language -> List String -> Html msg
singleLang lang =
    Html.text
        << Language.getTextOrPath lang


viewBanner : Model -> List (Layout.LayoutBanner Msg)
viewBanner model =
    case model.error of
        Nothing ->
            []

        Just InvalidLobbyToken ->
            List.singleton
                { closeable = Just RemoveError
                , content = text "Invalid Lobby token"
                }

        Just NoServerFound ->
            List.singleton
                { closeable = Just RemoveError
                , content = text "No Server found"
                }


view : Model -> Bool -> Language -> Html Msg
view model canContinue lang =
    div [ class "lobby-selection-box" ]
        [ div [ class "options" ]
            [ div [ class "option" ]
                [ singleLangBlock lang
                    [ "init", "lobby-input", "create" ]
                    |> div [ class "title" ]
                , div [ class "space" ] []
                , singleLangBlock lang
                    [ "init", "lobby-input", "start" ]
                    |> Html.button
                        [ HE.onClick SelectCreate
                        , HA.disabled <| not canContinue
                        ]
                ]
            , div [ class "option" ]
                [ singleLangBlock lang
                    [ "init", "lobby-input", "join" ]
                    |> div [ class "title" ]
                , Html.input
                    [ HA.type_ "text"
                    , HA.value model.lobbyToken
                    , Language.getTextOrPath lang
                        [ "init", "lobby-input", "hint" ]
                        |> HA.placeholder
                    , onNotShiftEnter SelectJoin
                    , HE.onInput Input
                    ]
                    []
                , singleLangBlock lang
                    [ "init", "lobby-input", "start" ]
                    |> Html.button
                        [ HE.onClick SelectJoin
                        , HA.disabled <| not canContinue
                        ]
                ]
            ]
        ]


update : Msg -> Model -> ( Model, Cmd Msg, Maybe ConnectInfo )
update msg model =
    case msg of
        Input code ->
            Triple.triple
                { model
                    | lobbyToken = String.left 4 code
                    , error = Nothing
                }
                Cmd.none
                Nothing

        SelectJoin ->
            Triple.triple
                { model | loading = True }
                (Pronto.getJoinTokenInfo
                    { host = Config.prontoHost }
                    model.lobbyToken
                    |> Cmd.map GotJoinToken
                )
                Nothing

        GotJoinToken (Just token) ->
            Just
                { server = token.server
                , api =
                    token.gameUri
                        |> Maybe.withDefault token.apiUri
                        |> fixPath
                , lobby = Just token.lobby
                }
                |> Triple.triple
                    model
                    Cmd.none

        GotJoinToken Nothing ->
            Triple.triple
                { model
                    | error = Just InvalidLobbyToken
                    , loading = False
                }
                Cmd.none
                Nothing

        SelectCreate ->
            Triple.triple
                { model | loading = True }
                (Pronto.getTargetHost
                    { host = Config.prontoHost }
                    { game = "werewolf"
                    , developer = model.dev
                    , fallback = True
                    }
                    |> Cmd.map GotCreateServer
                )
                Nothing

        GotCreateServer (Just info) ->
            Just
                { server = info.id
                , api = fixPath info.gameUri
                , lobby = Nothing
                }
                |> Triple.triple
                    model
                    Cmd.none

        GotCreateServer Nothing ->
            Triple.triple
                { model
                    | error = Just NoServerFound
                    , loading = False
                }
                Cmd.none
                Nothing

        RemoveError ->
            Triple.triple
                { model | error = Nothing }
                Cmd.none
                Nothing


fixPath : String -> String
fixPath path =
    if String.endsWith "/" path then
        String.left (String.length path - 1) path
            |> fixPath

    else
        path
