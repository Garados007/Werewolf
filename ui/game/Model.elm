module Model exposing
    ( EditorPage(..)
    , Modal(..)
    , Model
    , applyEventData
    , applyResponse
    , closeModal
    , getLang
    , init
    )

import Avatar
import Data
import Dict exposing (Dict)
import EventData exposing (EventData)
import Language
import Language.Config as LangConfig exposing (LangConfig)
import Language.Info exposing (toThemeKey)
import Level exposing (Level)
import Network exposing (NetworkResponse(..))
import Network.NetworkManager exposing (NetworkManager)
import Set exposing (Set)
import Storage exposing (Storage)
import Styles exposing (Styles)
import Time exposing (Posix)
import Views.ViewThemeEditor


type alias Model =
    { state : Maybe Data.GameGlobalState
    , roles : Maybe Data.RoleTemplates
    , removedUser : Dict String Data.GameUser
    , errors : List String
    , token : String
    , now : Posix
    , modal : Modal

    -- the winner screen of a game that ended while notifications were open; shown when they are
    -- closed
    , pendingWinner : Maybe ( Data.Game, List String )

    -- local editor
    , editorPage : EditorPage

    -- the texts of setting fields the UI rejected (name -> text)
    , settingDrafts : Dict String String

    -- buffer
    , oldBufferedConfig : ( Posix, Data.UserConfig )
    , bufferedConfig : Data.UserConfig
    , levels : Dict String Level
    , lang : LangConfig
    , events : List ( Bool, String )
    , styles : Styles
    , chats : List Data.ChatLog
    , chatView : Maybe String

    -- the chat the user chose to write in: `Just Nothing` for the chat of the scene, `Just (Just id)`
    -- for a chat room, `Nothing` for the default (see `Data.selectChatTarget`)
    , chatRoom : Maybe (Maybe Int)
    , joinToken : Maybe Data.LobbyJoinToken
    , codeCopied : Maybe Posix
    , streamerMode : Bool
    , network : NetworkManager
    , maintenance : Maybe Posix
    , storage : Storage
    , missingImg : Set String
    , avatar : Avatar.AvatarStorage
    }


type EditorPage
    = PageTheme
    | PageRole
    | PageOptions


type Modal
    = NoModal
    | SettingsModal Views.ViewThemeEditor.Model
    | WinnerModal Data.Game (List String)
    | PlayerNotification (Dict String (List String))
    | RoleInfo String
    | Maintenance (Maybe String)


init :
    NetworkManager
    -> String
    -> LangConfig
    -> Maybe Data.LobbyJoinToken
    -> Storage
    -> Model
init network token lang joinToken storage =
    { state = Nothing
    , roles = Nothing
    , removedUser = Dict.empty
    , errors = []
    , token = token
    , now = Time.millisToPosix 0
    , modal = NoModal
    , pendingWinner = Nothing
    , editorPage = PageTheme
    , settingDrafts = Dict.empty
    , oldBufferedConfig =
        ( Time.millisToPosix 0
        , { theme = ""
          , background = ""
          }
        )
    , bufferedConfig =
        { theme = ""
        , background = ""
        }
    , levels = Dict.empty
    , lang = lang
    , events = []
    , styles = Styles.init
    , chats = []
    , chatView = Nothing
    , chatRoom = Nothing
    , joinToken = joinToken
    , codeCopied = Nothing
    , streamerMode =
        Storage.get .streamerMode storage
            |> Maybe.withDefault False
    , network = network
    , maintenance = Nothing
    , storage = storage
    , missingImg = Set.empty
    , avatar = Avatar.empty
    }


getLang : Model -> Language.Language
getLang model =
    Maybe.map
        (\state -> state.game.theme)
        model.state
        |> LangConfig.getLang
            model.lang


{-| Close the open modal. A winner screen that waited for the notifications is shown now.
-}
closeModal : Model -> Model
closeModal model =
    { model
        | modal =
            case model.pendingWinner of
                Just ( game, winner ) ->
                    WinnerModal game winner

                Nothing ->
                    NoModal
        , pendingWinner = Nothing
    }


{-| Show a notification. Notifications are merged into an open notification modal. They never
replace the winner screen: it is kept back and shown after the notifications are closed (the
server may send the last kills after `GameEnd`, and players that leave after the game end send
a notification as well).
-}
showNotification : (Dict String (List String) -> Dict String (List String)) -> Model -> Model
showNotification addTo model =
    case model.modal of
        PlayerNotification oldDict ->
            { model | modal = PlayerNotification (addTo oldDict) }

        WinnerModal game winner ->
            { model
                | modal = PlayerNotification (addTo Dict.empty)
                , pendingWinner = Just ( game, winner )
            }

        _ ->
            { model | modal = PlayerNotification (addTo Dict.empty) }


applyResponse : NetworkResponse -> Model -> ( Model, List Network.NetworkRequest )
applyResponse response model =
    case response of
        RespError error ->
            ( { model
                | errors =
                    if List.member error model.errors then
                        model.errors

                    else
                        error :: model.errors
              }
            , []
            )

        RespRootLang lang info ->
            ( { model
                | lang = LangConfig.setRoot lang info model.lang
              }
            , []
            )

        RespLang key info ->
            ( { model
                | lang = LangConfig.setTheme key info model.lang
              }
            , []
            )


editGame : Model -> (Data.Game -> Data.Game) -> Maybe Data.GameGlobalState
editGame model editFunc =
    Maybe.map
        (\state ->
            { state
                | game = editFunc state.game
            }
        )
        model.state


applyEventData : EventData -> Model -> ( Model, List Network.Request )
applyEventData event model =
    case event of
        EventData.SubmitRoles roles ->
            ( { model
                | roles = Just roles
              }
            , []
            )

        EventData.Success ->
            ( model, [] )

        EventData.ErrorMessage error ->
            ( { model
                | errors =
                    if List.member error model.errors then
                        model.errors

                    else
                        model.errors ++ [ error ]
              }
            , []
            )

        EventData.SendGameData state ->
            ( { model
                | state = Just state
                , levels =
                    Dict.merge
                        -- remove old level entries that are no longer used
                        (\_ _ -> identity)
                        -- update existing level entries
                        (\k old new ->
                            Level.updateData model.now new old
                                |> Dict.insert k
                        )
                        -- add new level entries
                        (\k -> Dict.insert k << Level.init model.now)
                        model.levels
                        (Dict.map
                            (\_ x -> x.user.level)
                            state.game.user
                        )
                        Dict.empty
              }
            , [ toThemeKey
                    state.game.theme
                    (LangConfig.unwrap model.lang).lang
                    |> Network.GetLang
                    |> Network.NetReq
              ]
            )

        EventData.AddParticipant id user ->
            ( { model
                | state =
                    editGame model <|
                        \game ->
                            { game
                                | user =
                                    Dict.insert id
                                        { role = Nothing
                                        , user = user
                                        , online =
                                            Time.millisToPosix 0
                                                |> Data.OnlineInfo
                                                    False
                                                    0
                                        }
                                        game.user
                            }
                , levels =
                    Dict.update id
                        (\x ->
                            Just <|
                                case x of
                                    Just level ->
                                        Level.updateData
                                            model.now
                                            user.level
                                            level

                                    Nothing ->
                                        Level.init model.now user.level
                        )
                        model.levels
              }
            , []
            )

        EventData.AddVoting voting ->
            ( { model
                | state =
                    editGame model <|
                        \game ->
                            { game
                                | phase =
                                    Maybe.withDefault
                                        (Data.GamePhase ""
                                            (Data.GameStage "" "" "")
                                            []
                                        )
                                        game.phase
                                        |> (\phase ->
                                                Just
                                                    { phase
                                                        | voting =
                                                            if
                                                                phase.voting
                                                                    |> List.any
                                                                        (\v -> v.id == voting.id)
                                                                    |> not
                                                            then
                                                                phase.voting ++ [ voting ]

                                                            else
                                                                -- sent again (e.g. after a role
                                                                -- change): the new one replaces it
                                                                phase.voting
                                                                    |> List.map
                                                                        (\v ->
                                                                            if v.id == voting.id then
                                                                                voting

                                                                            else
                                                                                v
                                                                        )
                                                    }
                                           )
                            }
              }
            , []
            )

        EventData.ChatEvent chat ->
            let
                rooms : List Data.ChatRoom
                rooms =
                    model.state
                        |> Maybe.map (.game >> .chats >> .rooms)
                        |> Maybe.withDefault []

                room : Maybe Data.ChatRoom
                room =
                    chat.room
                        |> Maybe.andThen (\id -> List.filter (\r -> r.id == id) rooms |> List.head)
            in
            ( { model
                | chats =
                    model.chats
                        |> List.take 30
                        |> List.filter
                            (\chat_ ->
                                Time.posixToMillis model.now
                                    - Time.posixToMillis chat_.time
                                    < 1000
                                    * 60
                                    * 10
                            )
                        |> (::)
                            { time = model.now
                            , shown = model.chatView /= Nothing
                            , roomName = Maybe.map .name room
                            , roomNumber = Maybe.andThen (Data.chatRoomNumber rooms) room
                            , entry = Data.ChatEntryMessage chat
                            }
              }
            , []
            )

        EventData.GameEnd result ->
            ( { model
                | state =
                    editGame model <|
                        \game ->
                            { game
                                | winner = result.winner
                                , win = result.win
                                , factions = result.factions
                                , rolePaths = result.rolePaths
                                , spares = result.spares
                                , unused = result.unused
                                , phase = Nothing
                            }

                -- the room ids start again in the next game
                , chatRoom = Nothing
              }
                |> (\newModel ->
                        -- the winner screen shows the game with its result
                        case ( result.winner, newModel.state, model.modal ) of
                            ( Just list, Just state, PlayerNotification _ ) ->
                                -- the notifications stay open, the winner screen follows
                                { newModel | pendingWinner = Just ( state.game, list ) }

                            ( Just list, Just state, _ ) ->
                                { newModel
                                    | modal = WinnerModal state.game list
                                    , pendingWinner = Nothing
                                }

                            _ ->
                                newModel
                   )
            , []
            )

        EventData.GameStart newParticipant ->
            ( { model
                | state =
                    editGame model <|
                        \game ->
                            { game
                                | phase =
                                    game.phase
                                        |> Maybe.withDefault
                                            (Data.GamePhase ""
                                                (Data.GameStage "" "" "")
                                                []
                                            )
                                        |> Just
                                , user =
                                    Dict.merge
                                        (\id a ->
                                            Dict.insert id
                                                { a | role = Nothing }
                                        )
                                        (\id a b ->
                                            Dict.insert id
                                                { a | role = b }
                                        )
                                        (\_ _ -> identity)
                                        game.user
                                        newParticipant
                                        Dict.empty
                                , winner = Nothing
                                , win = Nothing
                                , factions = Dict.empty
                                , rolePaths = Dict.empty
                                , spares = Dict.empty
                                , unused = []
                                , sequences = []
                                , autoSkip = False
                            }
                , pendingWinner = Nothing
                , chatRoom = Nothing
                , modal =
                    -- the result of the last game is gone
                    case model.modal of
                        WinnerModal _ _ ->
                            NoModal

                        modal ->
                            modal
              }
            , []
            )

        EventData.MultiPlayerNotification notifications ->
            ( showNotification
                (\oldDict ->
                    Dict.merge
                        Dict.insert
                        (\k v1 v2 d ->
                            Dict.insert
                                k
                                (v1 ++ v2)
                                d
                        )
                        Dict.insert
                        oldDict
                        notifications
                        Dict.empty
                )
                model
            , []
            )

        EventData.NextPhase nextPhase ->
            ( { model
                | state =
                    editGame model <|
                        \game ->
                            { game
                                | phase =
                                    case ( nextPhase, game.phase ) of
                                        ( Nothing, _ ) ->
                                            Nothing

                                        ( Just key, Just oldPhase ) ->
                                            Just
                                                { oldPhase
                                                    | langId = key
                                                }

                                        ( Just key, Nothing ) ->
                                            Data.GamePhase key
                                                (Data.GameStage "" "" "")
                                                []
                                                |> Just
                            }
              }
            , []
            )

        EventData.OnLeaderChanged newLeader ->
            ( { model
                | state =
                    editGame model <|
                        \game ->
                            { game
                                | leader = newLeader
                            }
              }
            , []
            )

        EventData.OnRoleInfoChanged Nothing _ ->
            ( model, [] )

        EventData.OnRoleInfoChanged (Just id) role ->
            ( { model
                | state =
                    editGame model <|
                        \game ->
                            { game
                                | user =
                                    Dict.update id
                                        (Maybe.map <|
                                            \entry -> { entry | role = Just role }
                                        )
                                        game.user
                            }
              }
            , []
            )

        EventData.PlayerNotification nid player ->
            ( showNotification
                (\oldDict ->
                    Dict.insert nid
                        ((Dict.get nid oldDict |> Maybe.withDefault [])
                            ++ player
                        )
                        oldDict
                )
                model
            , []
            )

        EventData.SeatsChanged seats ->
            ( { model
                | state =
                    editGame model <|
                        \game -> { game | seats = seats }
              }
            , []
            )

        EventData.RemoveParticipant id ->
            ( { model
                | state =
                    editGame model <|
                        \game ->
                            { game
                                | user = Dict.remove id game.user
                            }
                , removedUser =
                    case
                        model.state
                            |> Maybe.map (.game >> .user)
                            |> Maybe.andThen
                                (Dict.get id)
                    of
                        Just { user } ->
                            Dict.insert id user model.removedUser

                        Nothing ->
                            model.removedUser
                , levels = Dict.remove id model.levels
              }
            , []
            )

        EventData.RemoveVoting id ->
            ( { model
                | state =
                    editGame model <|
                        \game ->
                            { game
                                | phase =
                                    Maybe.withDefault
                                        (Data.GamePhase ""
                                            (Data.GameStage "" "" "")
                                            []
                                        )
                                        game.phase
                                        |> (\phase ->
                                                Just
                                                    { phase
                                                        | voting =
                                                            List.filter
                                                                (\v -> v.id /= id)
                                                                phase.voting
                                                    }
                                           )
                            }
              }
            , []
            )

        EventData.SendStage stage ->
            ( { model
                | state =
                    editGame model <|
                        \game ->
                            { game
                                | phase =
                                    case game.phase of
                                        Just oldPhase ->
                                            Just
                                                { oldPhase
                                                    | stage = stage
                                                }

                                        Nothing ->
                                            Data.GamePhase ""
                                                stage
                                                []
                                                |> Just
                            }
              }
            , []
            )

        EventData.SetGameConfig newConfig ->
            LangConfig.verifyHasTheme
                newConfig.theme
                model.lang
                |> List.map Network.NetReq
                |> Tuple.pair
                    { model
                        | state =
                            editGame model <|
                                \game ->
                                    { game
                                        | config = newConfig.config
                                        , user =
                                            (\users ->
                                                if newConfig.leaderIsPlayer == game.leaderIsPlayer then
                                                    users

                                                else
                                                    Dict.update game.leader
                                                        (Maybe.map <|
                                                            \user ->
                                                                { user
                                                                    | role =
                                                                        if newConfig.leaderIsPlayer then
                                                                            Nothing

                                                                        else
                                                                            user.role
                                                                }
                                                        )
                                                        users
                                            )
                                            <|
                                                if Tuple.first game.theme == Tuple.first newConfig.theme then
                                                    game.user

                                                else
                                                    Dict.map
                                                        (\_ entry -> { entry | role = Nothing })
                                                        game.user
                                        , leaderIsPlayer = newConfig.leaderIsPlayer
                                        , deadCanSeeAllRoles = newConfig.deadCanSeeAllRoles
                                        , allCanSeeRoleOfDead = newConfig.allCanSeeRoleOfDead
                                        , autostartVotings = newConfig.autostartVotings
                                        , autofinishVotings = newConfig.autofinishVotings
                                        , votingTimeout = newConfig.votingTimeout
                                        , autofinishRound = newConfig.autofinishRound
                                        , settings = newConfig.settings
                                        , theme = newConfig.theme
                                    }
                    }

        EventData.SetUserConfig newConfig ->
            ( { model
                | state =
                    Maybe.map
                        (\gameResult ->
                            { gameResult
                                | userConfig = newConfig
                            }
                        )
                        model.state
                , oldBufferedConfig =
                    ( model.now
                    , if model.bufferedConfig.theme == "" then
                        newConfig

                      else
                        model.bufferedConfig
                    )
                , bufferedConfig = newConfig
              }
            , []
            )

        EventData.SetVotingTimeout vid timeout ->
            ( { model
                | state =
                    editGame model <|
                        \game ->
                            { game
                                | phase =
                                    Maybe.withDefault
                                        (Data.GamePhase ""
                                            (Data.GameStage "" "" "")
                                            []
                                        )
                                        game.phase
                                        |> (\phase ->
                                                Just
                                                    { phase
                                                        | voting =
                                                            List.map
                                                                (\v ->
                                                                    if v.id == vid then
                                                                        { v | timeout = timeout }

                                                                    else
                                                                        v
                                                                )
                                                                phase.voting
                                                    }
                                           )
                            }
              }
            , []
            )

        EventData.SetVotingVote vid oid voter weights ->
            ( { model
                | state =
                    editGame model <|
                        \game ->
                            { game
                                | phase =
                                    Maybe.withDefault
                                        (Data.GamePhase ""
                                            (Data.GameStage "" "" "")
                                            []
                                        )
                                        game.phase
                                        |> (\phase ->
                                                Just
                                                    { phase
                                                        | voting =
                                                            List.map
                                                                (\v ->
                                                                    if v.id == vid then
                                                                        { v
                                                                            | options =
                                                                                Dict.map
                                                                                    (\key value ->
                                                                                        if key == oid then
                                                                                            { value
                                                                                                | user = value.user ++ [ voter ]
                                                                                                , weights = weights
                                                                                            }

                                                                                        else
                                                                                            value
                                                                                    )
                                                                                    v.options
                                                                        }

                                                                    else
                                                                        v
                                                                )
                                                                phase.voting
                                                    }
                                           )
                            }
              }
            , []
            )

        EventData.RemoveVotingVote vid oid voter ->
            ( { model
                | state =
                    editGame model <|
                        \game ->
                            { game
                                | phase =
                                    Maybe.withDefault
                                        (Data.GamePhase ""
                                            (Data.GameStage "" "" "")
                                            []
                                        )
                                        game.phase
                                        |> (\phase ->
                                                Just
                                                    { phase
                                                        | voting =
                                                            List.map
                                                                (\v ->
                                                                    if v.id == vid then
                                                                        { v
                                                                            | options =
                                                                                Dict.map
                                                                                    (\key value ->
                                                                                        if key == oid then
                                                                                            { value
                                                                                                | user =
                                                                                                    List.filter
                                                                                                        ((/=) voter)
                                                                                                        value.user
                                                                                                , weights = Dict.remove voter value.weights
                                                                                            }

                                                                                        else
                                                                                            value
                                                                                    )
                                                                                    v.options
                                                                        }

                                                                    else
                                                                        v
                                                                )
                                                                phase.voting
                                                    }
                                           )
                            }
              }
            , []
            )

        EventData.GetJoinToken token ->
            ( { model
                | joinToken = Just token
              }
            , []
            )

        EventData.OnlineNotification user online ->
            ( { model
                | state =
                    Maybe.map
                        (\state ->
                            { state
                                | game =
                                    state.game
                                        |> (\game ->
                                                { game
                                                    | user =
                                                        Dict.update
                                                            user
                                                            (Maybe.map <|
                                                                \entry ->
                                                                    { entry | online = online }
                                                            )
                                                            game.user
                                                }
                                           )
                            }
                        )
                        model.state
              }
            , []
            )

        EventData.Maintenance reason shutdown ->
            ( { model
                | modal = Maintenance reason
                , maintenance = Just shutdown
              }
            , []
            )

        EventData.SendStats stats ->
            ( { model
                | state =
                    Maybe.map
                        (\state ->
                            { state
                                | game =
                                    state.game
                                        |> (\game ->
                                                { game
                                                    | user =
                                                        Dict.merge
                                                            Dict.insert
                                                            (\k gameUser ( stat, level ) ->
                                                                Dict.insert k
                                                                    { gameUser
                                                                        | user =
                                                                            gameUser.user
                                                                                |> (\user ->
                                                                                        { user
                                                                                            | stats = stat
                                                                                            , level = level
                                                                                        }
                                                                                   )
                                                                    }
                                                            )
                                                            (\_ _ -> identity)
                                                            game.user
                                                            stats
                                                            Dict.empty
                                                }
                                           )
                            }
                        )
                        model.state
                , levels =
                    Dict.merge
                        Dict.insert
                        (\k old ( _, new ) ->
                            Level.updateData model.now new old
                                |> Dict.insert k
                        )
                        (\k ( _, new ) ->
                            Level.init model.now new
                                |> Dict.insert k
                        )
                        model.levels
                        stats
                        Dict.empty
              }
            , []
            )

        EventData.ChatServiceMessage msg ->
            ( { model
                | chats =
                    model.chats
                        |> List.take 30
                        |> List.filter
                            (\chat_ ->
                                Time.posixToMillis model.now
                                    - Time.posixToMillis chat_.time
                                    < 1000
                                    * 60
                                    * 10
                            )
                        |> (::)
                            { time = model.now
                            , shown = model.chatView /= Nothing
                            , roomName = Nothing
                            , roomNumber = Nothing
                            , entry = Data.ChatEntryService msg
                            }
              }
            , []
            )

        EventData.SendChatRooms chats ->
            ( { model | state = editGame model (\game -> { game | chats = chats }) }
            , []
            )

        EventData.SendSequences sequences autoSkip ->
            ( { model
                | state =
                    Maybe.map
                        (\state ->
                            { state
                                | game =
                                    state.game
                                        |> (\game ->
                                                { game
                                                    | sequences = sequences
                                                    , autoSkip = autoSkip
                                                }
                                           )
                            }
                        )
                        model.state
              }
            , []
            )
