module GameMain exposing (Msg(..), init, isLoading, subscriptions, update, view, viewBanner, viewBottomRightButton, viewLeftSection, viewTitle, viewTopLeftButtons, viewTopRightButtons)

import Avatar
import Browser.Dom
import Data
import Dict
import EventData exposing (EventData)
import Html exposing (Html, div, text)
import Html.Attributes as HA exposing (class)
import Json.Decode as JD
import Json.Encode as JE
import Language exposing (Language)
import Language.Config as LangConfig exposing (LangConfig)
import Language.Info as LanguageInfo
import Level
import Maybe.Extra
import Model exposing (Model)
import Network exposing (NetworkResponse)
import Network.NetworkManager
import Ports
import Set
import Storage exposing (Storage)
import Styles
import Task
import Time exposing (Posix)
import Views.Icons
import Views.ViewChat
import Views.ViewCloseReason
import Views.ViewGamePhase
import Views.ViewLayout as Layout
import Views.ViewModal
import Views.ViewNoGame
import Views.ViewPlayerNotification
import Views.ViewRoleInfo
import Views.ViewRoomEditor
import Views.ViewThemeEditor
import Views.ViewUserList
import Views.ViewWinners
import WebSocket


type Msg
    = Response NetworkResponse
    | SetTime Posix
    | Noop
    | Return
    | WrapUser Views.ViewUserList.Msg
    | WrapEditor Views.ViewRoomEditor.Msg
    | WrapPhase Views.ViewGamePhase.Msg
    | WrapError Int
    | WrapThemeEditor Views.ViewThemeEditor.Msg
    | WrapChat Views.ViewChat.Msg
    | OpenModal Model.Modal
    | CloseModal
    | ViewChat
    | Send Network.Request
    | WsMsg (Result JD.Error WebSocket.WebSocketMsg)
    | WrapNetwork Network.NetworkManager.Msg


init :
    String
    -> String
    -> LangConfig
    -> Maybe Data.LobbyJoinToken
    -> Storage
    -> ( Model, Cmd Msg )
init token api lang joinToken storage =
    let
        ( network, networkCmd ) =
            Network.NetworkManager.connect api token
    in
    ( Model.init network token lang joinToken storage
    , Cmd.batch
        [ Network.wsSend Network.FetchRoles
        , Cmd.map WrapNetwork networkCmd
        ]
    )


viewBottomRightButton : Model -> Maybe (Layout.LayoutButton Msg)
viewBottomRightButton model =
    if model.chatView == Nothing then
        Layout.LayoutButton
            ViewChat
            (Views.Icons.svgChat model
                |> Layout.LayoutImageSvg
            )
            (Layout.StaticLayoutText "Chat")
            []
            |> Just

    else
        Nothing


viewTopLeftButtons : Model -> List (Layout.LayoutButton Msg)
viewTopLeftButtons model =
    [ Layout.LayoutButton
        (model.state
            |> Maybe.map .userConfig
            |> Maybe.withDefault model.bufferedConfig
            |> Views.ViewThemeEditor.init
            |> Model.SettingsModal
            |> OpenModal
        )
        (Layout.LayoutImageSvg Views.Icons.svgGear)
        (Layout.StaticLayoutText "Settings")
        []
    ]


viewTopRightButtons : Model -> List (Layout.LayoutButton Msg)
viewTopRightButtons model =
    case model.state of
        Nothing ->
            []

        Just state ->
            if state.game.leader == state.user && state.game.phase /= Nothing then
                [ Layout.LayoutButton
                    (Network.GameNext
                        |> Network.SockReq
                        |> Send
                    )
                    (Layout.LayoutImageSvg Views.Icons.svgNext)
                    (Layout.LangLayoutText
                        [ "game", "phase", "next" ]
                    )
                    []
                , Layout.LayoutButton
                    (Network.GameStop
                        |> Network.SockReq
                        |> Send
                    )
                    (Layout.LayoutImageSvg Views.Icons.svgLeave)
                    (Layout.LangLayoutText
                        [ "game", "phase", "end" ]
                    )
                    []
                ]

            else
                []


viewBanner : Model -> List (Layout.LayoutBanner Msg)
viewBanner model =
    List.concat
        [ case model.maintenance of
            Nothing ->
                []

            Just posix ->
                let
                    diff : Int
                    diff =
                        max 0 <| Time.posixToMillis posix - Time.posixToMillis model.now

                    sec : Int
                    sec =
                        modBy 60 <| diff // 1000
                in
                List.singleton
                    { closeable = Nothing
                    , content =
                        Dict.fromList
                            [ diff
                                // 60000
                                |> String.fromInt
                                |> Tuple.pair "minute"
                            , ( "sec-prefix"
                              , if sec >= 10 then
                                    ""

                                else
                                    "0"
                              )
                            , String.fromInt sec
                                |> Tuple.pair "sec"
                            ]
                            |> Language.getTextFormatOrPath
                                (Model.getLang model)
                                [ "banner", "maintenance" ]
                            |> text
                    }
        , List.indexedMap
            (\index error ->
                { closeable =
                    WrapError index
                        |> Just
                , content = text error
                }
            )
            model.errors
        ]


viewLeftSection : Model -> Html Msg
viewLeftSection model =
    case model.state of
        Nothing ->
            text ""

        Just state ->
            Views.ViewUserList.view
                (Model.getLang model)
                model.avatar
                model.now
                model.levels
                state.game
                state.user
                model.joinToken
                model.codeCopied
                model.streamerMode
                |> Html.map WrapUser


viewTitle : Model -> Layout.LayoutText
viewTitle model =
    model.state
        |> Maybe.andThen
            (\state ->
                state.game.phase
                    |> Maybe.map
                        (\phase ->
                            Layout.LangLayoutText
                                [ "theme", "scene", phase.langId ]
                        )
            )
        |> Maybe.withDefault
            (Layout.LangLayoutText
                [ "init", "title" ]
            )


view : Model -> List (Html Msg)
view model =
    view_internal model <| Model.getLang model


isLoading : Model -> Bool
isLoading model =
    model.state
        == Nothing
        || model.roles
        == Nothing
        |> (&&) (not <| Network.NetworkManager.hasError model.network)


view_internal : Model -> Language -> List (Html Msg)
view_internal model lang =
    [ Html.node "link"
        [ HA.attribute "rel" "stylesheet"
        , HA.attribute "property" "stylesheet"
        , HA.attribute "href" "/content/vendor/flag-icon-css/css/flag-icon.min.css"
        ]
        []

    -- , Styles.view model.now model.styles
    , tryViewGamePhase model lang
        |> Maybe.Extra.orElseLazy
            (\() -> tryViewGameFrame model lang)
        |> Maybe.Extra.orElseLazy
            (\() ->
                model.state
                    == Nothing
                    || model.roles
                    == Nothing
                    |> Views.ViewNoGame.view lang
                    |> Html.map (always Return)
                    |> Just
            )
        |> Maybe.withDefault (text "")
    , case ( model.chatView, Maybe.map .game model.state ) of
        ( Just input, Just game ) ->
            Views.ViewChat.view lang game model.removedUser model.chats model.chatRoom input
                |> Html.map WrapChat

        _ ->
            text ""
    , case model.modal of
        Model.NoModal ->
            text ""

        Model.SettingsModal conf ->
            Views.ViewThemeEditor.view
                lang
                (LangConfig.unwrap model.lang).info.icons
                conf
                (LangConfig.unwrap model.lang).lang
                (model.state
                    |> Maybe.map
                        (\state ->
                            Views.ViewRoomEditor.viewOptions
                                lang
                                (LangConfig.unwrap model.lang).info
                                (Just state.game.theme)
                                state.game
                                False
                                Dict.empty
                                |> Html.map (always ())
                        )
                )
                |> List.singleton
                |> Views.ViewModal.viewExtracted CloseModal
                    WrapThemeEditor
                    (Language.getTextOrPath lang
                        [ "modals", "theme-editor", "title" ]
                    )

        Model.WinnerModal game list ->
            Views.ViewWinners.view
                lang
                model.avatar
                model.now
                model.levels
                (LanguageInfo.factionColors (LangConfig.unwrap model.lang).info game.theme)
                game
                list
                |> List.singleton
                |> Views.ViewModal.viewOnlyClose
                    (Language.getTextOrPath lang
                        [ "modals", "winner", "title" ]
                    )
                |> Html.map (always CloseModal)

        Model.PlayerNotification notification ->
            Dict.toList notification
                |> List.map
                    (\( nid, player ) ->
                        Views.ViewPlayerNotification.view
                            lang
                            model.avatar
                            (Maybe.map .game model.state)
                            model.removedUser
                            nid
                            player
                    )
                |> Views.ViewModal.viewOnlyClose
                    (Language.getTextOrPath lang
                        [ "modals", "player-notification", "title" ]
                    )
                |> Html.map (always CloseModal)

        Model.RoleInfo roleKey ->
            Views.ViewRoleInfo.view lang roleKey
                |> List.singleton
                |> Views.ViewModal.viewOnlyClose
                    (Language.getTextOrPath lang
                        [ "theme", "character", roleKey, "name" ]
                    )
                |> Html.map (always CloseModal)

        Model.Maintenance reason ->
            Views.ViewModal.viewOnlyClose
                (Language.getTextOrPath lang
                    [ "modals", "maintenance", "title" ]
                )
                [ div [ class "maintenance", class "desc" ]
                    [ Language.getTextOrPath lang
                        [ "modals", "maintenance", "desc" ]
                        |> text
                    ]
                , case reason of
                    Nothing ->
                        text ""

                    Just r ->
                        div [ class "maintenance", class "reason" ]
                            [ Html.span []
                                [ Language.getTextOrPath lang
                                    [ "modals", "maintenance", "reason" ]
                                    |> text
                                ]
                            , Html.span [] [ text r ]
                            ]
                ]
                |> Html.map (always CloseModal)
    , case model.network of
        Network.NetworkManager.DisruptedConnected _ close ->
            Views.ViewCloseReason.view lang model.now close Noop Return

        _ ->
            text ""
    ]


tryViewGameFrame : Model -> Language -> Maybe (Html Msg)
tryViewGameFrame model lang =
    Maybe.map2
        (viewGameFrame model lang)
        model.roles
        model.state


viewGameFrame :
    Model
    -> Language
    -> Data.RoleTemplates
    -> Data.GameGlobalState
    -> Html Msg
viewGameFrame model lang roles state =
    Views.ViewRoomEditor.view
        lang
        model.lang
        roles
        (Just state.game.theme)
        state.game
        (state.user == state.game.leader)
        model.editorPage
        model.missingImg
        model.settingDrafts
        |> Html.map WrapEditor


tryViewGamePhase : Model -> Language -> Maybe (Html Msg)
tryViewGamePhase model lang =
    Maybe.andThen
        (\state ->
            Maybe.map
                (\phase ->
                    Views.ViewGamePhase.view
                        lang
                        model.now
                        state.game
                        phase
                        (state.user == state.game.leader)
                        state.user
                        |> Html.map WrapPhase
                )
                state.game.phase
        )
        model.state


update : Msg -> Model -> ( Model, Cmd Msg )
update msg model =
    let
        ( newModel, cmd ) =
            update_internal msg model
    in
    newModel.state
        |> Maybe.map
            (\state ->
                Dict.values state.game.user
                    |> List.map (.user >> .img)
                    |> List.filter (String.startsWith "@")
                    |> List.map (String.dropLeft 1)
                    |> List.map (Avatar.request newModel.avatar)
                    |> Cmd.batch
            )
        |> Maybe.withDefault Cmd.none
        |> (\x -> [ cmd, x ])
        |> Cmd.batch
        |> Tuple.pair
            { newModel
                | styles =
                    Styles.pushState
                        newModel.now
                        newModel.styles
                    <|
                        Maybe.withDefault
                            model.bufferedConfig
                        <|
                            Maybe.Extra.orElse
                                (Maybe.map .userConfig model.state)
                            <|
                                Maybe.Extra.orElse
                                    (Maybe.map .game model.state
                                        |> Maybe.andThen .phase
                                        |> Maybe.map .stage
                                        |> Maybe.andThen
                                            (\stage ->
                                                if stage.backgroundId == "" then
                                                    Nothing

                                                else
                                                    Just
                                                        { theme = stage.theme
                                                        , background = stage.backgroundId
                                                        }
                                            )
                                    )
                                <|
                                    case model.modal of
                                        Model.SettingsModal conf ->
                                            Just conf.config

                                        _ ->
                                            Nothing
            }


update_internal : Msg -> Model -> ( Model, Cmd Msg )
update_internal msg model =
    case msg of
        Response resp ->
            Model.applyResponse resp model
                |> Tuple.mapSecond
                    (List.map
                        (Network.executeRequest
                            >> Cmd.map Response
                        )
                        >> Cmd.batch
                    )

        Noop ->
            ( model, Cmd.none )

        Return ->
            ( model, Cmd.none )

        SetTime now ->
            ( { model | now = now }
            , Cmd.none
            )

        WrapUser (Views.ViewUserList.Send req) ->
            Network.execute Response req
                |> Tuple.pair model

        WrapUser (Views.ViewUserList.CopyToClipboard content) ->
            JE.string content
                |> Ports.sendToClipboard
                |> Tuple.pair
                    { model
                        | codeCopied = Just model.now
                    }

        WrapUser (Views.ViewUserList.SetStreamerMode mode) ->
            Storage.set
                (\x -> { x | streamerMode = Just mode })
                model.storage
                |> (\( storage, storageCmd ) ->
                        ( { model
                            | streamerMode = mode
                            , storage = storage
                          }
                        , storageCmd
                        )
                   )

        WrapEditor (Views.ViewRoomEditor.SetBuffer buffer req) ->
            Network.SetGameConfig req
                |> Network.wsSend
                |> Tuple.pair
                    { model
                        | state =
                            Maybe.map
                                (\state ->
                                    { state | game = state.game |> (\game -> { game | config = buffer }) }
                                )
                                model.state
                    }

        WrapEditor (Views.ViewRoomEditor.SetPage page) ->
            ( { model | editorPage = page }
            , Cmd.none
            )

        WrapEditor (Views.ViewRoomEditor.SendConf req) ->
            Network.SetGameConfig req
                |> Network.wsSend
                |> Tuple.pair model

        WrapEditor (Views.ViewRoomEditor.SetModeSetting name (Ok value)) ->
            let
                config : Network.EditGameConfig
                config =
                    Network.editGameConfig
            in
            ( { model | settingDrafts = Dict.remove name model.settingDrafts }
            , Network.SetGameConfig { config | settings = Just <| Dict.singleton name value }
                |> Network.wsSend
            )

        WrapEditor (Views.ViewRoomEditor.SetModeSetting name (Err text)) ->
            ( { model | settingDrafts = Dict.insert name text model.settingDrafts }
            , Cmd.none
            )

        WrapEditor Views.ViewRoomEditor.StartGame ->
            Network.wsSend Network.GameStart
                |> Tuple.pair model

        WrapEditor (Views.ViewRoomEditor.ShowRoleInfo roleKey) ->
            ( { model | modal = Model.RoleInfo roleKey }
            , Cmd.none
            )

        WrapEditor Views.ViewRoomEditor.Noop ->
            ( model, Cmd.none )

        WrapEditor (Views.ViewRoomEditor.MissingImg path) ->
            ( { model | missingImg = Set.insert path model.missingImg }
            , Cmd.none
            )

        WrapPhase Views.ViewGamePhase.Noop ->
            ( model, Cmd.none )

        WrapPhase (Views.ViewGamePhase.Send req) ->
            Network.execute Response req
                |> Tuple.pair model

        Send req ->
            Network.execute Response req
                |> Tuple.pair model

        WrapError index ->
            ( { model
                | errors =
                    model.errors
                        |> List.indexedMap Tuple.pair
                        |> List.filterMap
                            (\( ind, entry ) ->
                                if ind /= index then
                                    Just entry

                                else
                                    Nothing
                            )
              }
            , Cmd.none
            )

        OpenModal modal ->
            ( { model | modal = modal }, Cmd.none )

        ViewChat ->
            ( { model
                | chatView = Just ""
                , chats =
                    List.map
                        (\chat -> { chat | shown = True })
                        model.chats
              }
            , Cmd.none
            )

        WrapThemeEditor sub ->
            case model.modal of
                Model.SettingsModal editor ->
                    let
                        ( newEditor, newEvent ) =
                            Views.ViewThemeEditor.update sub editor

                        sendEvents : List (Cmd Msg)
                        sendEvents =
                            List.filterMap
                                (\event ->
                                    case event of
                                        Views.ViewThemeEditor.Send req ->
                                            Network.SetUserConfig req
                                                |> Network.wsSend
                                                |> Just

                                        Views.ViewThemeEditor.Return ->
                                            Task.succeed Return
                                                |> Task.perform identity
                                                |> Just

                                        _ ->
                                            Nothing
                                )
                                newEvent

                        ( newLang, langEvents ) =
                            LangConfig.setCurrent
                                (List.filterMap
                                    (\event ->
                                        case event of
                                            Views.ViewThemeEditor.SetLang lang ->
                                                Just lang

                                            _ ->
                                                Nothing
                                    )
                                    newEvent
                                    |> List.head
                                    |> Maybe.withDefault (LangConfig.unwrap model.lang).lang
                                )
                                (Maybe.map (\x -> x.game.theme) model.state)
                                model.lang
                    in
                    List.map
                        (Network.execute Response << Network.NetReq)
                        langEvents
                        |> (++) sendEvents
                        |> Cmd.batch
                        |> Tuple.pair
                            { model
                                | modal = Model.SettingsModal newEditor
                                , lang = newLang
                            }

                _ ->
                    ( model, Cmd.none )

        WrapChat (Views.ViewChat.SetInput input) ->
            ( { model | chatView = Just input }
            , Cmd.none
            )

        WrapChat (Views.ViewChat.SetRoom room) ->
            ( { model | chatRoom = Just room }
            , Cmd.none
            )

        WrapChat (Views.ViewChat.Send target input) ->
            case ( target, String.trim input ) of
                ( _, "" ) ->
                    ( model, Cmd.none )

                ( Nothing, _ ) ->
                    ( model, Cmd.none )

                ( Just chat, _ ) ->
                    ( { model | chatView = Just "" }
                    , Network.Message
                        (model.state
                            |> Maybe.map .game
                            |> Maybe.andThen .phase
                            |> Maybe.map .langId
                        )
                        (case chat of
                            Data.ChatScene ->
                                Nothing

                            Data.ChatRoomTarget room ->
                                Just room.id
                        )
                        input
                        |> Network.wsSend
                    )

        WrapChat Views.ViewChat.Close ->
            ( { model | chatView = Nothing }
            , Cmd.none
            )

        CloseModal ->
            ( Model.closeModal model, Cmd.none )

        WsMsg (Ok (WebSocket.Data d)) ->
            let
                decodedData : Result String EventData
                decodedData =
                    d.data
                        |> JD.decodeString EventData.decodeEventData
                        |> Result.mapError JD.errorToString

                doScroll : String -> Cmd Msg
                doScroll id =
                    Browser.Dom.getViewportOf id
                        |> Task.andThen
                            (\info ->
                                Browser.Dom.setViewportOf
                                    id
                                    0
                                    info.scene.height
                            )
                        |> Task.attempt
                            (always Noop)

                doScrollIfNewChat : ( Model, Cmd Msg ) -> ( Model, Cmd Msg )
                doScrollIfNewChat ( newModel, newMsg ) =
                    if newModel.chats /= model.chats then
                        Cmd.batch
                            [ newMsg
                            , doScroll "chat-box-history"
                            ]
                            |> Tuple.pair newModel

                    else
                        ( newModel, newMsg )
            in
            case decodedData of
                Ok data ->
                    let
                        connectedModel : Model
                        connectedModel =
                            { model
                                | network = Network.NetworkManager.reconnected model.network
                            }
                    in
                    Model.applyEventData data connectedModel
                        |> Tuple.mapSecond
                            (List.map
                                (Network.execute Response)
                                >> Cmd.batch
                            )
                        |> doScrollIfNewChat

                -- { model
                -- | events = (True, formatedRaw) :: model.events
                -- }
                Err err ->
                    let
                        formatedRaw : String
                        formatedRaw =
                            d.data
                                |> JD.decodeString JD.value
                                |> Result.toMaybe
                                |> Maybe.map (JE.encode 2)
                                |> Maybe.withDefault d.data
                    in
                    ( { model
                        | events = ( False, formatedRaw ) :: model.events
                        , errors =
                            "Socket error: "
                                ++ err
                                |> List.singleton
                                |> (++) model.errors
                      }
                    , Cmd.none
                    )

        WsMsg (Ok (WebSocket.Error { error })) ->
            ( { model
                | errors = model.errors ++ [ error ]
              }
            , Cmd.none
            )

        WsMsg (Err err) ->
            ( { model
                | errors =
                    JD.errorToString err
                        |> List.singleton
                        |> (++) model.errors
              }
            , Cmd.none
            )

        WrapNetwork sub ->
            Network.NetworkManager.update sub model.network
                |> Tuple.mapBoth
                    (\new -> { model | network = new })
                    (Cmd.map WrapNetwork)


subscriptions : Model -> Sub Msg
subscriptions model =
    Sub.batch
        [ Time.every
            (if
                (Dict.values model.levels
                    |> List.any Level.isAnimating
                )
                    || Styles.isAnimating model.now model.styles
             then
                50

             else
                1000
            )
            SetTime
        , Network.NetworkManager.receive WsMsg
        , Network.NetworkManager.subscriptions model.network
            |> Sub.map WrapNetwork
        ]
