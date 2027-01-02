module ModelTest exposing (suite)

{-| How the game state follows the server events (`Model.applyEventData`) and the
language responses (`Model.applyResponse`). Most tests start from the recorded state of
a running game (`Fixtures.sendGameDataRunning`): Alice is leader and Hunter, voting "73"
of the daily vote is open.
-}

import Data
import Dict
import EventData exposing (EventData(..))
import Expect
import Fixtures
import Json.Decode as JD
import Language exposing (Language(..))
import Language.Config as Config
import ModeSetting exposing (SettingValue(..))
import Model exposing (Model)
import Network exposing (NetworkRequest(..), NetworkResponse(..))
import Network.NetworkManager exposing (NetworkManager(..))
import Storage
import Test exposing (Test, describe, test)
import Time


alice : String
alice =
    "6b11f889db3fbf6d47961e8e"


bob : String
bob =
    "6b11f889db3fbf6d47961e90"


frank : String
frank =
    "6b11f889db3fbf6d47961e91"


theme : ( String, String )
theme =
    ( "Theme.werewolf.Mode_BasicWerewolf", "default" )


empty : Model
empty =
    Model.init Unconnected "token" (Config.init "en") Nothing (Tuple.first Storage.init)


{-| Decode a fixture; an invalid fixture becomes `Success`, which changes nothing (the
decoders are tested in EventDataTest).
-}
event : String -> EventData
event =
    JD.decodeString EventData.decodeEventData >> Result.withDefault Success


apply : EventData -> Model -> Model
apply ev =
    Model.applyEventData ev >> Tuple.first


running : Model
running =
    apply (event Fixtures.sendGameDataRunning) empty


{-| The end of a game with these winners and no win name or factions.
-}
gameEnd : Maybe (List String) -> EventData
gameEnd winner =
    GameEnd { winner = winner, win = Nothing, factions = Dict.empty, rolePaths = Dict.empty, spares = Dict.empty, unused = [] }


game : Model -> Maybe Data.Game
game =
    .state >> Maybe.map .game


users : Model -> Dict.Dict String Data.GameUserEntry
users =
    game >> Maybe.map .user >> Maybe.withDefault Dict.empty


votings : Model -> List Data.GameVoting
votings =
    game >> Maybe.andThen .phase >> Maybe.map .voting >> Maybe.withDefault []


voters : String -> String -> Model -> List String
voters vid oid =
    votings
        >> List.filter (\v -> v.id == vid)
        >> List.concatMap (.options >> Dict.get oid >> Maybe.map .user >> Maybe.withDefault [])


weights : String -> String -> Model -> List ( String, Int )
weights vid oid =
    votings
        >> List.filter (\v -> v.id == vid)
        >> List.concatMap (.options >> Dict.get oid >> Maybe.map (.weights >> Dict.toList) >> Maybe.withDefault [])


role : String -> Model -> Maybe Data.GameParticipant
role id =
    users >> Dict.get id >> Maybe.andThen .role


at : Int -> Model -> Model
at millis model =
    { model | now = Time.millisToPosix millis }


voting : String -> Data.GameVoting
voting id =
    { id = id, langId = "Test", started = False, canVote = True, maxVoter = 1, timeout = Nothing, options = Dict.empty }


suite : Test
suite =
    describe "Model"
        [ gameDataTests
        , votingTests
        , participantTests
        , notificationTests
        , winnerTests
        , chatTests
        , configTests
        , otherTests
        , responseTests
        ]


gameDataTests : Test
gameDataTests =
    describe "SendGameData, GameStart, GameEnd, NextPhase, SendStage"
        [ test "SendGameData stores the state and requests the theme texts" <|
            \() ->
                Model.applyEventData (event Fixtures.sendGameDataRunning) empty
                    |> Tuple.mapFirst (\m -> ( Dict.size (users m), Dict.size m.levels ))
                    |> Expect.equal
                        ( ( 8, 8 )
                        , [ Network.NetReq <| GetLang ( "Theme.werewolf.Mode_BasicWerewolf", "default", "en" ) ]
                        )
        , test "SendGameData drops the levels of users that left" <|
            \() ->
                running
                    |> apply (event Fixtures.sendGameDataLobby)
                    |> .levels
                    |> Dict.keys
                    |> Expect.equal [ "6b11f72dba3ba947edfb2271", "6b11f72dba3ba947edfb2272" ]
        , test "GameStart sets the known roles and resets the rest" <|
            \() ->
                running
                    |> apply (GameStart <| Dict.singleton bob (Just { tags = [], role = Just "Witch", enabled = True }))
                    |> Expect.all
                        [ role bob >> Maybe.andThen .role >> Expect.equal (Just "Witch")
                        , role alice >> Expect.equal Nothing
                        , game >> Maybe.map (\g -> ( g.winner, g.sequences, g.autoSkip )) >> Expect.equal (Just ( Nothing, [], False ))
                        ]
        , test "GameStart without phase creates an empty phase" <|
            \() ->
                apply (event Fixtures.sendGameDataLobby) empty
                    |> apply (GameStart Dict.empty)
                    |> game
                    |> Maybe.andThen .phase
                    |> Maybe.map .langId
                    |> Expect.equal (Just "")
        , test "GameEnd stores the result, ends the phase and shows the winners" <|
            \() ->
                running
                    |> apply (GameEnd { winner = Just [ alice ], win = Just "OnlyWolves", factions = Dict.singleton alice "Wolves", rolePaths = Dict.empty, spares = Dict.empty, unused = [] })
                    |> Expect.all
                        [ game
                            >> Maybe.map (\g -> ( g.winner, g.win, g.phase ))
                            >> Expect.equal (Just ( Just [ alice ], Just "OnlyWolves", Nothing ))
                        , game >> Maybe.map .factions >> Expect.equal (Just <| Dict.singleton alice "Wolves")
                        , \m ->
                            case m.modal of
                                Model.WinnerModal shown winner ->
                                    -- the winner screen shows the game with its result
                                    Expect.equal ( [ alice ], Just "OnlyWolves" ) ( winner, shown.win )

                                _ ->
                                    Expect.fail "no winner modal"
                        ]
        , test "GameStart clears the result of the last game" <|
            \() ->
                running
                    |> apply (GameEnd { winner = Just [ alice ], win = Just "OnlyWolves", factions = Dict.singleton alice "Wolves", rolePaths = Dict.singleton alice [ "Thief", "Werewolf" ], spares = Dict.singleton alice [ "Villager" ], unused = [ "Seer" ] })
                    |> apply (GameStart Dict.empty)
                    |> game
                    |> Maybe.map (\g -> ( ( g.winner, g.win ), ( g.factions, g.rolePaths ), ( g.spares, g.unused ) ))
                    |> Expect.equal (Just ( ( Nothing, Nothing ), ( Dict.empty, Dict.empty ), ( Dict.empty, [] ) ))
        , test "GameEnd keeps the spare and unused cards" <|
            \() ->
                running
                    |> apply (GameEnd { winner = Just [ alice ], win = Nothing, factions = Dict.empty, rolePaths = Dict.empty, spares = Dict.singleton alice [ "Villager", "Werewolf" ], unused = [ "Seer" ] })
                    |> game
                    |> Maybe.map (\g -> ( g.spares, g.unused ))
                    |> Expect.equal (Just ( Dict.singleton alice [ "Villager", "Werewolf" ], [ "Seer" ] ))
        , test "GameEnd without winners keeps the modal" <|
            \() ->
                running
                    |> apply (GameEnd { winner = Nothing, win = Nothing, factions = Dict.empty, rolePaths = Dict.empty, spares = Dict.empty, unused = [] })
                    |> .modal
                    |> Expect.equal Model.NoModal
        , test "NextPhase renames the phase and keeps the votings" <|
            \() ->
                running
                    |> apply (NextPhase <| Just "Werewolf")
                    |> Expect.all
                        [ game >> Maybe.andThen .phase >> Maybe.map .langId >> Expect.equal (Just "Werewolf")
                        , votings >> List.map .id >> Expect.equal [ "73" ]
                        ]
        , test "NextPhase without phase ends it" <|
            \() ->
                running
                    |> apply (NextPhase Nothing)
                    |> game
                    |> Maybe.andThen .phase
                    |> Expect.equal Nothing
        , test "NextPhase creates a phase in the lobby" <|
            \() ->
                apply (event Fixtures.sendGameDataLobby) empty
                    |> apply (NextPhase <| Just "Night")
                    |> game
                    |> Maybe.andThen .phase
                    |> Maybe.map .langId
                    |> Expect.equal (Just "Night")
        , test "SendStage replaces the stage" <|
            \() ->
                running
                    |> apply (event Fixtures.sendStage)
                    |> game
                    |> Maybe.andThen .phase
                    |> Maybe.map (.stage >> .theme)
                    |> Expect.equal (Just "#34a3fe")
        , test "SendStage in the lobby creates a phase" <|
            \() ->
                apply (event Fixtures.sendGameDataLobby) empty
                    |> apply (event Fixtures.sendStage)
                    |> game
                    |> Maybe.andThen .phase
                    |> Maybe.map (\p -> ( p.langId, p.stage.langId ))
                    |> Expect.equal (Just ( "", "DailyVote" ))
        , test "events without game state change nothing" <|
            \() ->
                empty
                    |> apply (NextPhase <| Just "Night")
                    |> apply (RemoveVoting "1")
                    |> .state
                    |> Expect.equal Nothing
        ]


votingTests : Test
votingTests =
    describe "votings"
        [ test "AddVoting appends a voting" <|
            \() ->
                running
                    |> apply (AddVoting <| voting "74")
                    |> votings
                    |> List.map .id
                    |> Expect.equal [ "73", "74" ]
        , test "AddVoting of a known voting replaces it in its place" <|
            \() ->
                running
                    |> apply (AddVoting <| voting "73")
                    |> votings
                    |> List.map (\v -> ( v.id, v.langId ))
                    |> Expect.equal [ ( "73", "Test" ) ]
        , test "RemoveVoting" <|
            \() ->
                running
                    |> apply (RemoveVoting "73")
                    |> votings
                    |> Expect.equal []
        , test "SetVotingTimeout" <|
            \() ->
                running
                    |> apply (SetVotingTimeout "73" Nothing)
                    |> votings
                    |> List.map .timeout
                    |> Expect.equal [ Nothing ]
        , test "SetVotingVote adds the voter to the option" <|
            \() ->
                running
                    |> apply (SetVotingVote "73" "0" alice Dict.empty)
                    |> voters "73" "0"
                    |> Expect.equal [ alice ]
        , test "SetVotingVote keeps the weight of the vote and RemoveVotingVote drops it" <|
            \() ->
                running
                    |> apply (SetVotingVote "73" "0" alice (Dict.singleton alice 2))
                    |> (\m -> ( weights "73" "0" m, m |> apply (RemoveVotingVote "73" "0" alice) |> weights "73" "0" ))
                    |> Expect.equal ( [ ( alice, 2 ) ], [] )
        , test "SetVotingVote replaces the weights of the option" <|
            \() ->
                running
                    |> apply (SetVotingVote "73" "0" alice (Dict.singleton alice 2))
                    |> apply (SetVotingVote "73" "0" bob (Dict.singleton bob 3))
                    |> weights "73" "0"
                    |> Expect.equal [ ( bob, 3 ) ]
        , test "RemoveVotingVote removes the voter" <|
            \() ->
                running
                    |> apply (RemoveVotingVote "73" "4" bob)
                    |> voters "73" "4"
                    |> Expect.equal [ frank ]
        , test "votes for other votings change nothing" <|
            \() ->
                running
                    |> apply (SetVotingVote "99" "0" alice Dict.empty)
                    |> apply (RemoveVotingVote "99" "4" bob)
                    |> voters "73" "4"
                    |> Expect.equal [ bob, frank ]
        ]


participantTests : Test
participantTests =
    describe "participants"
        [ test "AddParticipant adds an offline user with level" <|
            \() ->
                running
                    |> apply (event Fixtures.addParticipant)
                    |> Expect.all
                        [ users >> Dict.get "6b11f72eba3ba947edfb2273" >> Maybe.map (\e -> ( e.user.name, e.online.isOnline, e.role )) >> Expect.equal (Just ( "Bob", False, Nothing ))
                        , .levels >> Dict.member "6b11f72eba3ba947edfb2273" >> Expect.equal True
                        ]
        , test "AddParticipant of a known user updates the level" <|
            \() ->
                running
                    |> apply (AddParticipant bob { name = "Bob", img = "", isGuest = True, stats = { winGames = 0, killed = 0, looseGames = 0, leader = 0 }, level = { level = 3, xp = 0, maxXp = 40 } })
                    |> .levels
                    |> Dict.size
                    |> Expect.equal 8
        , test "RemoveParticipant keeps the user for the chat log" <|
            \() ->
                running
                    |> apply (RemoveParticipant bob)
                    |> Expect.all
                        [ users >> Dict.member bob >> Expect.equal False
                        , .removedUser >> Dict.get bob >> Maybe.map .name >> Expect.equal (Just "Bob")
                        , .levels >> Dict.member bob >> Expect.equal False
                        ]
        , test "RemoveParticipant of an unknown user" <|
            \() ->
                running
                    |> apply (RemoveParticipant "nobody")
                    |> .removedUser
                    |> Expect.equal Dict.empty
        , test "OnRoleInfoChanged sets the role" <|
            \() ->
                running
                    |> apply (OnRoleInfoChanged (Just bob) { tags = [ "Killed" ], role = Just "Witch", enabled = False })
                    |> role bob
                    |> Expect.equal (Just { tags = [ "Killed" ], role = Just "Witch", enabled = False })
        , test "OnRoleInfoChanged without user is ignored" <|
            \() ->
                running
                    |> apply (OnRoleInfoChanged Nothing { tags = [], role = Just "Witch", enabled = True })
                    |> users
                    |> Expect.equal (users running)
        , test "OnLeaderChanged" <|
            \() ->
                running
                    |> apply (OnLeaderChanged bob)
                    |> game
                    |> Maybe.map .leader
                    |> Expect.equal (Just bob)
        , test "OnlineNotification" <|
            \() ->
                running
                    |> apply (OnlineNotification bob { isOnline = False, counter = 2, lastChanged = Time.millisToPosix 5 })
                    |> users
                    |> Dict.get bob
                    |> Maybe.map .online
                    |> Expect.equal (Just { isOnline = False, counter = 2, lastChanged = Time.millisToPosix 5 })
        , test "SendStats updates stats and levels" <|
            \() ->
                running
                    |> apply (SendStats <| Dict.singleton bob ( { winGames = 1, killed = 2, looseGames = 3, leader = 4 }, { level = 1, xp = 5, maxXp = 60 } ))
                    |> Expect.all
                        [ users >> Dict.get bob >> Maybe.map (.user >> .stats) >> Expect.equal (Just { winGames = 1, killed = 2, looseGames = 3, leader = 4 })
                        , users >> Dict.get bob >> Maybe.map (.user >> .level) >> Expect.equal (Just { level = 1, xp = 5, maxXp = 60 })
                        , users >> Dict.get alice >> Maybe.map (.user >> .level) >> Expect.equal (Just { level = 0, xp = 0, maxXp = 40 })
                        ]
        , test "SendStats adds levels of unknown users" <|
            \() ->
                running
                    |> apply (SendStats <| Dict.singleton "new" ( { winGames = 0, killed = 0, looseGames = 0, leader = 0 }, { level = 0, xp = 0, maxXp = 40 } ))
                    |> Expect.all
                        [ .levels >> Dict.member "new" >> Expect.equal True
                        , users >> Dict.member "new" >> Expect.equal False
                        ]
        ]


notificationTests : Test
notificationTests =
    describe "notifications"
        [ test "PlayerNotification opens the modal" <|
            \() ->
                running
                    |> apply (PlayerNotification "KilledAtNight" [ bob ])
                    |> .modal
                    |> Expect.equal (Model.PlayerNotification <| Dict.singleton "KilledAtNight" [ bob ])
        , test "PlayerNotification adds to an open modal" <|
            \() ->
                running
                    |> apply (PlayerNotification "KilledAtNight" [ bob ])
                    |> apply (PlayerNotification "KilledAtNight" [ alice ])
                    |> apply (PlayerNotification "HunterKill" [ frank ])
                    |> .modal
                    |> Expect.equal
                        (Model.PlayerNotification <| Dict.fromList [ ( "HunterKill", [ frank ] ), ( "KilledAtNight", [ bob, alice ] ) ])
        , test "MultiPlayerNotification opens the modal" <|
            \() ->
                running
                    |> apply (MultiPlayerNotification <| Dict.singleton "KilledAtNight" [ bob ])
                    |> .modal
                    |> Expect.equal (Model.PlayerNotification <| Dict.singleton "KilledAtNight" [ bob ])
        , test "MultiPlayerNotification merges with an open modal" <|
            \() ->
                running
                    |> apply (PlayerNotification "KilledAtNight" [ bob ])
                    |> apply (MultiPlayerNotification <| Dict.fromList [ ( "KilledAtNight", [ alice ] ), ( "HunterKill", [ frank ] ) ])
                    |> .modal
                    |> Expect.equal
                        (Model.PlayerNotification <| Dict.fromList [ ( "HunterKill", [ frank ] ), ( "KilledAtNight", [ bob, alice ] ) ])
        , test "Maintenance" <|
            \() ->
                running
                    |> apply (event Fixtures.enterMaintenance)
                    |> (\m -> ( m.modal, m.maintenance ))
                    |> Expect.equal ( Model.Maintenance (Just "update"), Just <| Time.millisToPosix 1796341500000 )
        ]


{-| The winners of the open winner modal.
-}
winnerShown : Model -> Maybe (List String)
winnerShown model =
    case model.modal of
        Model.WinnerModal _ winner ->
            Just winner

        _ ->
            Nothing


killedAtNight : EventData
killedAtNight =
    MultiPlayerNotification <| Dict.singleton "KilledAtNight" [ bob ]


winnerTests : Test
winnerTests =
    describe "winner screen and notifications"
        [ test "GameEnd, then MultiPlayerNotification: the notification first, then the winners" <|
            \() ->
                running
                    |> apply (gameEnd <| Just [ alice ])
                    |> apply killedAtNight
                    |> Expect.all
                        [ .modal >> Expect.equal (Model.PlayerNotification <| Dict.singleton "KilledAtNight" [ bob ])
                        , Model.closeModal >> winnerShown >> Expect.equal (Just [ alice ])
                        ]
        , test "MultiPlayerNotification, then GameEnd: the notification stays open, then the winners" <|
            \() ->
                running
                    |> apply killedAtNight
                    |> apply (gameEnd <| Just [ alice ])
                    |> Expect.all
                        [ .modal >> Expect.equal (Model.PlayerNotification <| Dict.singleton "KilledAtNight" [ bob ])
                        , Model.closeModal >> winnerShown >> Expect.equal (Just [ alice ])
                        ]
        , test "GameEnd, then PlayerNotification: the notification first, then the winners" <|
            \() ->
                running
                    |> apply (gameEnd <| Just [ alice ])
                    |> apply (PlayerNotification "offline-player-left" [ frank ])
                    |> Expect.all
                        [ .modal >> Expect.equal (Model.PlayerNotification <| Dict.singleton "offline-player-left" [ frank ])
                        , Model.closeModal >> winnerShown >> Expect.equal (Just [ alice ])
                        ]
        , test "notifications after GameEnd are merged and closed at once" <|
            \() ->
                running
                    |> apply (gameEnd <| Just [ alice ])
                    |> apply killedAtNight
                    |> apply (PlayerNotification "HunterKill" [ frank ])
                    |> Expect.all
                        [ .modal
                            >> Expect.equal
                                (Model.PlayerNotification <| Dict.fromList [ ( "HunterKill", [ frank ] ), ( "KilledAtNight", [ bob ] ) ])
                        , Model.closeModal >> winnerShown >> Expect.equal (Just [ alice ])
                        ]
        , test "closing the winner screen closes the modal" <|
            \() ->
                running
                    |> apply killedAtNight
                    |> apply (gameEnd <| Just [ alice ])
                    |> Model.closeModal
                    |> Model.closeModal
                    |> (\m -> ( m.modal, m.pendingWinner ))
                    |> Expect.equal ( Model.NoModal, Nothing )
        , test "closing a notification without a game end closes the modal" <|
            \() ->
                running
                    |> apply killedAtNight
                    |> Model.closeModal
                    |> .modal
                    |> Expect.equal Model.NoModal
        , test "GameStart drops a winner screen that is still waiting" <|
            \() ->
                running
                    |> apply killedAtNight
                    |> apply (gameEnd <| Just [ alice ])
                    |> apply (GameStart Dict.empty)
                    |> Model.closeModal
                    |> .modal
                    |> Expect.equal Model.NoModal
        , test "GameStart closes an open winner screen" <|
            \() ->
                running
                    |> apply (gameEnd <| Just [ alice ])
                    |> apply (GameStart Dict.empty)
                    |> .modal
                    |> Expect.equal Model.NoModal
        , test "GameStart keeps a modal that is no winner screen" <|
            \() ->
                running
                    |> apply killedAtNight
                    |> apply (GameStart Dict.empty)
                    |> .modal
                    |> Expect.notEqual Model.NoModal
        , test "SendGameData after GameEnd keeps the winner screen" <|
            \() ->
                running
                    |> apply (gameEnd <| Just [ alice ])
                    |> apply (event Fixtures.sendGameDataLobby)
                    |> winnerShown
                    |> Expect.equal (Just [ alice ])
        ]


chatTests : Test
chatTests =
    describe "chat"
        [ test "ChatEvent is added in front" <|
            \() ->
                running
                    |> at 1000
                    |> apply (event Fixtures.chatEvent)
                    |> apply (event Fixtures.chatServiceMessagePhase)
                    |> .chats
                    |> List.map (\c -> ( Time.posixToMillis c.time, c.shown, isService c.entry ))
                    |> Expect.equal [ ( 1000, False, True ), ( 1000, False, False ) ]
        , test "messages are shown when the chat is open" <|
            \() ->
                { running | chatView = Just "all" }
                    |> apply (event Fixtures.chatEvent)
                    |> .chats
                    |> List.map .shown
                    |> Expect.equal [ True ]
        , test "messages older than 10 minutes are dropped" <|
            \() ->
                running
                    |> at 0
                    |> apply (event Fixtures.chatEvent)
                    |> at (10 * 60 * 1000)
                    |> apply (event Fixtures.chatEvent)
                    |> .chats
                    |> List.length
                    |> Expect.equal 1
        , test "SendChatRooms replaces the chats" <|
            \() ->
                running
                    |> apply (event Fixtures.sendChatRooms)
                    |> game
                    |> Maybe.map (.chats >> .rooms >> List.map .name)
                    |> Expect.equal (Just [ "dead", "night" ])
        , test "SendChatRooms tells who writes in a room" <|
            \() ->
                running
                    |> apply (event Fixtures.sendChatRooms)
                    |> game
                    |> Maybe.map (.chats >> .rooms >> List.map .members)
                    |> Expect.equal (Just [ [], [ "6b11f889db3fbf6d47961e8e" ] ])
        , test "a message keeps the name of its room" <|
            \() ->
                running
                    |> apply (event Fixtures.sendChatRooms)
                    |> apply (event Fixtures.chatEventRoom)
                    -- the room ends with the night; the message keeps its name
                    |> apply (event Fixtures.sendGameDataRunning)
                    |> .chats
                    |> List.map .roomName
                    |> Expect.equal [ Just "night" ]
        , test "a message of an unknown room has no room name" <|
            \() ->
                running
                    |> apply (event Fixtures.chatEventRoom)
                    |> .chats
                    |> List.map .roomName
                    |> Expect.equal [ Nothing ]
        , test "the chosen room is forgotten at the game end and start" <|
            \() ->
                ( { running | chatRoom = Just (Just 3) } |> apply (gameEnd Nothing) |> .chatRoom
                , { running | chatRoom = Just (Just 3) } |> apply (event Fixtures.gameStart) |> .chatRoom
                )
                    |> Expect.equal ( Nothing, Nothing )
        , test "at most 31 messages are kept" <|
            \() ->
                List.foldl (\_ m -> apply (event Fixtures.chatEvent) m) running (List.range 1 40)
                    |> .chats
                    |> List.length
                    |> Expect.equal 31
        ]


isService : Data.ChatEntry -> Bool
isService entry =
    case entry of
        Data.ChatEntryService _ ->
            True

        Data.ChatEntryMessage _ ->
            False


configTests : Test
configTests =
    let
        config : EventData.EventGameConfig
        config =
            { config = Dict.singleton "Villager" 8
            , leaderIsPlayer = True
            , deadCanSeeAllRoles = False
            , allCanSeeRoleOfDead = True
            , autostartVotings = False
            , autofinishVotings = True
            , votingTimeout = False
            , autofinishRound = False
            , theme = theme
            , settings = Dict.singleton "count" (SettingInt 2)
            }
    in
    describe "configuration"
        [ test "SetGameConfig copies the settings and checks the theme texts" <|
            \() ->
                Model.applyEventData (SetGameConfig config) running
                    |> Tuple.mapFirst
                        (game
                            >> Maybe.map
                                (\g ->
                                    ( g.config
                                    , ( g.deadCanSeeAllRoles, g.allCanSeeRoleOfDead )
                                    , ( g.autostartVotings, g.autofinishVotings, ( g.votingTimeout, g.autofinishRound ) )
                                    )
                                )
                        )
                    |> Expect.equal
                        ( Just ( Dict.singleton "Villager" 8, ( False, True ), ( False, True, ( False, False ) ) )
                        , [ Network.NetReq <| GetLang ( "Theme.werewolf.Mode_BasicWerewolf", "default", "en" ) ]
                        )
        , test "SetGameConfig copies the mode settings" <|
            \() ->
                running
                    |> apply (SetGameConfig config)
                    |> game
                    |> Maybe.map .settings
                    |> Expect.equal (Just <| Dict.singleton "count" (SettingInt 2))
        , test "SetGameConfig with the same theme keeps the roles" <|
            \() ->
                running
                    |> apply (SetGameConfig config)
                    |> role alice
                    |> Maybe.andThen .role
                    |> Expect.equal (Just "Hunter")
        , test "SetGameConfig with another game mode resets all roles" <|
            \() ->
                running
                    |> apply (SetGameConfig { config | theme = ( "Other", "default" ) })
                    |> users
                    |> Dict.values
                    |> List.filterMap .role
                    |> Expect.equal []
        , test "SetGameConfig: the leader stops playing and keeps the role" <|
            \() ->
                running
                    |> apply (SetGameConfig { config | leaderIsPlayer = False })
                    |> Expect.all
                        [ role alice >> Maybe.andThen .role >> Expect.equal (Just "Hunter")
                        , game >> Maybe.map .leaderIsPlayer >> Expect.equal (Just False)
                        ]
        , test "SetGameConfig: the leader becomes a player and loses the role" <|
            \() ->
                running
                    |> apply (SetGameConfig { config | leaderIsPlayer = False })
                    |> apply (SetGameConfig config)
                    |> role alice
                    |> Expect.equal Nothing
        , test "SetUserConfig stores the config and buffers the old one" <|
            \() ->
                running
                    |> at 50
                    |> apply (event Fixtures.setUserConfig)
                    |> Expect.all
                        [ .state >> Maybe.map .userConfig >> Expect.equal (Just { theme = "#336699", background = "/content/img/bg.png" })
                        , .bufferedConfig >> Expect.equal { theme = "#336699", background = "/content/img/bg.png" }
                        , .oldBufferedConfig >> Expect.equal ( Time.millisToPosix 50, { theme = "#336699", background = "/content/img/bg.png" } )
                        ]
        , test "a second SetUserConfig buffers the previous config" <|
            \() ->
                running
                    |> apply (event Fixtures.setUserConfig)
                    |> apply (SetUserConfig { theme = "#000000", background = "" })
                    |> .oldBufferedConfig
                    |> Tuple.second
                    |> Expect.equal { theme = "#336699", background = "/content/img/bg.png" }
        , test "SendSequences" <|
            \() ->
                running
                    |> apply (event Fixtures.sendSequences)
                    |> game
                    |> Maybe.map (\g -> ( List.map .name g.sequences, g.autoSkip ))
                    |> Expect.equal (Just ( [ "HunterKill", "MajorInheritance" ], True ))
        ]


otherTests : Test
otherTests =
    describe "other events"
        [ test "SubmitRoles" <|
            \() ->
                running
                    |> apply (SubmitRoles <| Dict.singleton "Mode" [ "Villager" ])
                    |> .roles
                    |> Expect.equal (Just <| Dict.singleton "Mode" [ "Villager" ])
        , test "Success changes nothing" <|
            \() -> Model.applyEventData Success running |> Tuple.mapFirst .errors |> Expect.equal ( [], [] )
        , test "ErrorMessage collects each error once, in order" <|
            \() ->
                running
                    |> apply (ErrorMessage "a")
                    |> apply (ErrorMessage "b")
                    |> apply (ErrorMessage "a")
                    |> .errors
                    |> Expect.equal [ "a", "b" ]
        , test "GetJoinToken" <|
            \() ->
                running
                    |> apply (event Fixtures.getJoinToken)
                    |> .joinToken
                    |> Expect.equal (Just { token = "P8A9", aliveUntil = Time.millisToPosix 1796340403757 })
        ]


responseTests : Test
responseTests =
    let
        texts : Language
        texts =
            LanguageNode <| Dict.singleton "title" (LanguageText "Werewolf")
    in
    describe "applyResponse and getLang"
        [ test "RespError collects each error once, newest first" <|
            \() ->
                empty
                    |> Model.applyResponse (RespError "a")
                    |> Tuple.first
                    |> Model.applyResponse (RespError "b")
                    |> Tuple.first
                    |> Model.applyResponse (RespError "a")
                    |> Tuple.mapFirst .errors
                    |> Expect.equal ( [ "b", "a" ], [] )
        , test "RespRootLang stores the root texts" <|
            \() ->
                empty
                    |> Model.applyResponse (RespRootLang "en" texts)
                    |> Tuple.first
                    |> Model.getLang
                    |> (\lang -> Language.getText lang [ "title" ])
                    |> Expect.equal (Just "Werewolf")
        , test "RespLang stores the theme texts used by the game" <|
            \() ->
                running
                    |> Model.applyResponse (RespLang ( "Theme.werewolf.Mode_BasicWerewolf", "default", "en" ) texts)
                    |> Tuple.first
                    |> Model.getLang
                    |> (\lang -> Language.getText lang [ "title" ])
                    |> Expect.equal (Just "Werewolf")
        , test "theme texts of another game mode are not used" <|
            \() ->
                running
                    |> Model.applyResponse (RespLang ( "Other", "default", "en" ) texts)
                    |> Tuple.first
                    |> Model.getLang
                    |> (\lang -> Language.getText lang [ "title" ])
                    |> Expect.equal Nothing
        ]
