module DataTest exposing (suite)

import Data exposing (TextVariable(..))
import Dict
import Expect
import Fixtures
import Json.Decode as JD
import Test exposing (Test, describe, test)
import Time


suite : Test
suite =
    describe "Data"
        [ describe "optionRole"
            [ test "a role choice names its role" <|
                \() ->
                    Data.optionRole { langId = "#role", vars = Dict.singleton "role" "Werewolf", user = [], weights = Dict.empty }
                        |> Expect.equal (Just "Werewolf")
            , test "an option of the logic named role has no role" <|
                \() ->
                    Data.optionRole { langId = "role", vars = Dict.singleton "role" "Werewolf", user = [], weights = Dict.empty }
                        |> Expect.equal Nothing
            , test "another option has no role" <|
                \() ->
                    Data.optionRole { langId = "character", vars = Dict.singleton "role" "Werewolf", user = [], weights = Dict.empty }
                        |> Expect.equal Nothing
            ]
        , describe "decodeGameGlobalState"
            [ test "game data without a result (also from an older server without win and factions)" <|
                \() ->
                    JD.decodeString Data.decodeGameGlobalState Fixtures.sendGameDataLobby
                        |> Result.map (\s -> ( s.game.winner, s.game.win, s.game.factions ))
                        |> Expect.equal (Ok ( Nothing, Nothing, Dict.empty ))
            , test "game data after the end carries the result (a reconnect)" <|
                \() ->
                    Fixtures.sendGameDataLobby
                        |> String.replace "\"winner\": null,"
                            "\"winner\": [ \"6b11f72dba3ba947edfb2271\" ], \"win\": \"OnlyWolves\", \"factions\": { \"6b11f72dba3ba947edfb2271\": \"Wolves\", \"6b11f72dba3ba947edfb2272\": \"Village\" },"
                        |> JD.decodeString Data.decodeGameGlobalState
                        |> Result.map (\s -> ( s.game.winner, s.game.win, Dict.toList s.game.factions ))
                        |> Expect.equal
                            (Ok
                                ( Just [ "6b11f72dba3ba947edfb2271" ]
                                , Just "OnlyWolves"
                                , [ ( "6b11f72dba3ba947edfb2271", "Wolves" ), ( "6b11f72dba3ba947edfb2272", "Village" ) ]
                                )
                            )
            , test "game data after the end carries the role paths, spare and unused cards" <|
                \() ->
                    Fixtures.sendGameDataLobby
                        |> String.replace "\"winner\": null,"
                            "\"winner\": [ \"a\" ], \"role-paths\": { \"a\": [ \"Thief\", \"Werewolf\" ] }, \"spares\": { \"a\": [ \"Villager\", \"Werewolf\" ] }, \"unused\": [ \"Seer\" ],"
                        |> JD.decodeString Data.decodeGameGlobalState
                        |> Result.map (\s -> ( s.game.rolePaths, s.game.spares, s.game.unused ))
                        |> Expect.equal
                            (Ok
                                ( Dict.singleton "a" [ "Thief", "Werewolf" ]
                                , Dict.singleton "a" [ "Villager", "Werewolf" ]
                                , [ "Seer" ]
                                )
                            )
            , test "user, user config and online state of the lobby fixture" <|
                \() ->
                    -- the frame is the event; the state decoder reads the same object
                    case JD.decodeString Data.decodeGameGlobalState Fixtures.sendGameDataLobby of
                        Ok state ->
                            Expect.all
                                [ \s -> Expect.equal { theme = "#333333", background = "" } s.userConfig
                                , \s ->
                                    Dict.get "6b11f72dba3ba947edfb2272" s.game.user
                                        |> Maybe.map (\e -> ( e.user.name, e.user.isGuest, e.role ))
                                        |> Expect.equal (Just ( "Alice", True, Nothing ))
                                , \s ->
                                    Dict.get "6b11f72dba3ba947edfb2272" s.game.user
                                        |> Maybe.map (.user >> .level)
                                        |> Expect.equal (Just { level = 0, xp = 0, maxXp = 40 })
                                , \s ->
                                    -- Alice joined but has not connected yet
                                    Dict.get "6b11f72dba3ba947edfb2272" s.game.user
                                        |> Maybe.map (.online >> (\o -> ( o.isOnline, o.counter )))
                                        |> Expect.equal (Just ( False, 0 ))
                                , \s ->
                                    Dict.get "6b11f72dba3ba947edfb2271" s.game.user
                                        |> Maybe.map (.online >> (\o -> ( o.isOnline, o.counter, Time.posixToMillis o.lastChanged )))
                                        |> Expect.equal (Just ( True, 1, 1796339502203 ))
                                , \s -> Expect.equal True s.game.autoSkip
                                ]
                                state

                        Err e ->
                            Expect.fail <| JD.errorToString e
            , test "fails without the game" <|
                \() ->
                    JD.decodeString Data.decodeGameGlobalState """{"user":"1"}"""
                        |> Result.toMaybe
                        |> Expect.equal Nothing
            ]
        , describe "voting weights"
            [ test "an option without weights: every vote weighs 1" <|
                \() ->
                    JD.decodeString Data.decodeGameGlobalState Fixtures.sendGameDataRunning
                        |> Result.map (optionWeights "1")
                        |> Expect.equal (Ok (Just ( Dict.empty, 1 )))
            , test "an option with weights" <|
                \() ->
                    Fixtures.sendGameDataRunning
                        |> String.replace
                            "\"user\": [\n                                    \"6b11f889db3fbf6d47961e8f\"\n                                ]"
                            "\"user\": [ \"6b11f889db3fbf6d47961e8f\" ], \"weights\": { \"6b11f889db3fbf6d47961e8f\": 3 }"
                        |> JD.decodeString Data.decodeGameGlobalState
                        |> Result.map (optionWeights "1")
                        |> Expect.equal (Ok (Just ( Dict.singleton "6b11f889db3fbf6d47961e8f" 3, 3 )))
            ]
        , describe "decodeTextVariable"
            [ test "Plain" <|
                \() ->
                    JD.decodeString Data.decodeTextVariable """["Plain","text"]"""
                        |> Expect.equal (Ok <| TextVarPlain "text")
            , test "User" <|
                \() ->
                    JD.decodeString Data.decodeTextVariable """["User","42"]"""
                        |> Expect.equal (Ok <| TextVarUser "42")
            , test "Voting" <|
                \() ->
                    JD.decodeString Data.decodeTextVariable """["Voting","DailyVoting"]"""
                        |> Expect.equal (Ok <| TextVarVoting "DailyVoting")
            , test "Phase" <|
                \() ->
                    JD.decodeString Data.decodeTextVariable """["Phase","OracleView"]"""
                        |> Expect.equal (Ok <| TextVarPhase "OracleView")
            , test "VotingOption: voting from index 2, option from index 1" <|
                \() ->
                    JD.decodeString Data.decodeTextVariable
                        """["VotingOption","character",["MajorSelection"],{"name":"Heidi"}]"""
                        |> Expect.equal
                            (Ok <| TextVarVotingOption "MajorSelection" "character" (Dict.singleton "name" "Heidi"))
            , test "unknown type" <|
                \() ->
                    JD.decodeString Data.decodeTextVariable """["Color","red"]"""
                        |> Result.mapError (JD.errorToString >> String.contains "Unknown variable type Color")
                        |> Expect.equal (Err True)
            ]
        , describe "decodeSequenceInfo"
            [ test "with target" <|
                \() ->
                    JD.decodeString Data.decodeSequenceInfo
                        """{"name":"HunterKill","step-name":"vote","step-index":1,"step-max":2,"target":"Frank"}"""
                        |> Expect.equal
                            (Ok { name = "HunterKill", stepName = Just "vote", stepIndex = 1, stepMax = 2, target = Just "Frank" })
            , test "target and step name are optional" <|
                \() ->
                    JD.decodeString Data.decodeSequenceInfo
                        """{"name":"HunterKill","step-name":null,"step-index":0,"step-max":1}"""
                        |> Expect.equal
                            (Ok { name = "HunterKill", stepName = Nothing, stepIndex = 0, stepMax = 1, target = Nothing })
            ]
        , describe "decodeChatMessage"
            [ test "message in a phase" <|
                \() ->
                    JD.decodeString Data.decodeChatMessage
                        """{"sender":"1","phase":"Werewolf","message":"hi","can-send":false}"""
                        |> Expect.equal
                            (Ok { sender = "1", phase = Just "Werewolf", room = Nothing, message = "hi", canSend = False })
            , test "message in a chat room" <|
                \() ->
                    JD.decodeString Data.decodeChatMessage
                        """{"sender":"1","phase":"Werewolf","room":7,"message":"hi","can-send":true}"""
                        |> Expect.equal
                            (Ok { sender = "1", phase = Just "Werewolf", room = Just 7, message = "hi", canSend = True })
            ]
        , describe "selectChatTarget" <|
            let
                scene : Bool -> Data.ChatRooms
                scene canWrite =
                    { scene = { canRead = True, canWrite = canWrite }
                    , rooms =
                        [ { id = 1, name = "dead", canWrite = False, members = [] }
                        , { id = 2, name = "night", canWrite = True, members = [] }
                        , { id = 3, name = "lovers", canWrite = True, members = [] }
                        ]
                    }

                night : Data.ChatTarget
                night =
                    Data.ChatRoomTarget { id = 2, name = "night", canWrite = True, members = [] }
            in
            [ test "the scene chat is the default" <|
                \() -> Data.selectChatTarget (scene True) Nothing |> Expect.equal (Just Data.ChatScene)
            , test "without the scene chat the first room the user can write in" <|
                \() -> Data.selectChatTarget (scene False) Nothing |> Expect.equal (Just night)
            , test "the chosen room" <|
                \() -> Data.selectChatTarget (scene True) (Just (Just 2)) |> Expect.equal (Just night)
            , test "the chosen scene chat" <|
                \() -> Data.selectChatTarget (scene True) (Just Nothing) |> Expect.equal (Just Data.ChatScene)
            , test "a chosen room the user can't write in falls back to the default" <|
                \() -> Data.selectChatTarget (scene True) (Just (Just 1)) |> Expect.equal (Just Data.ChatScene)
            , test "a removed room falls back to the default" <|
                \() -> Data.selectChatTarget (scene False) (Just (Just 9)) |> Expect.equal (Just night)
            , test "nothing when the user can write nowhere" <|
                \() ->
                    Data.selectChatTarget
                        { scene = { canRead = True, canWrite = False }
                        , rooms = [ { id = 1, name = "dead", canWrite = False, members = [] } ]
                        }
                        Nothing
                        |> Expect.equal Nothing
            , test "the chats the user reads and writes" <|
                \() ->
                    ( List.length (Data.readableChats (scene False)), List.length (Data.writableChats (scene False)) )
                        |> Expect.equal ( 4, 2 )
            ]
        , describe "chatRoomNumber" <|
            let
                room : Int -> String -> Data.ChatRoom
                room id name =
                    { id = id, name = name, canWrite = True, members = [] }

                rooms : List Data.ChatRoom
                rooms =
                    [ room 4 "witch", room 1 "dead", room 2 "witch" ]
            in
            [ test "rooms with the same name are numbered by their id" <|
                \() ->
                    [ room 2 "witch", room 4 "witch" ]
                        |> List.map (Data.chatRoomNumber rooms)
                        |> Expect.equal [ Just 1, Just 2 ]
            , test "a room with its own name has no number" <|
                \() -> Data.chatRoomNumber rooms (room 1 "dead") |> Expect.equal Nothing
            ]
        , describe "decodeChatServiceMessage"
            [ test "fails on an unknown variable type" <|
                \() ->
                    JD.decodeString Data.decodeChatServiceMessage
                        """{"key":"k","epic":false,"args":{"a":["Nope","x"]}}"""
                        |> Result.toMaybe
                        |> Expect.equal Nothing
            ]
        , describe "decodeRoleTemplates"
            [ test "roles per game mode" <|
                \() ->
                    JD.decodeString Data.decodeRoleTemplates """{"Mode":["Villager","Werewolf"]}"""
                        |> Expect.equal (Ok <| Dict.singleton "Mode" [ "Villager", "Werewolf" ])
            ]
        , describe "decodeError"
            [ test "error text" <|
                \() ->
                    JD.decodeString Data.decodeError """{"error":"not found"}"""
                        |> Expect.equal (Ok <| Just "not found")
            , test "no error" <|
                \() ->
                    JD.decodeString Data.decodeError """{"error":null}"""
                        |> Expect.equal (Ok Nothing)
            ]
        , describe "OnlineInfo timestamps"
            [ test "never online: the server sends DateTime.MinValue without time zone" <|
                \() ->
                    JD.decodeString Data.decodeGameGlobalState Fixtures.sendGameDataLobby
                        |> Result.map
                            (.game
                                >> .user
                                >> Dict.get "6b11f72dba3ba947edfb2272"
                                >> Maybe.map (.online >> .lastChanged >> Time.posixToMillis)
                            )
                        |> Expect.equal (Ok <| Just -62135596800000)
            ]
        ]


optionWeights : String -> Data.GameGlobalState -> Maybe ( Dict.Dict String Int, Int )
optionWeights key state =
    state.game.phase
        |> Maybe.andThen (.voting >> List.head)
        |> Maybe.andThen (.options >> Dict.get key)
        |> Maybe.map (\option -> ( option.weights, Data.optionWeight option ))
