module NetworkTest exposing (suite)

import Dict
import Expect
import Json.Decode as JD
import Json.Encode as JE
import ModeSetting exposing (SettingValue(..))
import Network exposing (SocketRequest(..))
import Network.NetworkManager as Manager exposing (NetworkManager(..))
import Test exposing (Test, describe, test)
import Time


encode : SocketRequest -> String
encode =
    Network.encodeSocketRequest >> JE.encode 0


target : Manager.ConnectionTarget
target =
    { api = "http://localhost:8015", token = "tok" }


closeEvent : Bool -> Maybe Int -> Manager.CloseEvent
closeEvent final retryIn =
    { close = { code = 1006, reason = "" }, final = final, retryIn = retryIn }


{-| Run messages through `NetworkManager.update` and drop the commands.
-}
run : List Manager.Msg -> NetworkManager -> NetworkManager
run msgs manager =
    List.foldl (\msg m -> Tuple.first <| Manager.update msg m) manager msgs


suite : Test
suite =
    describe "Network"
        [ encodeTests
        , test "versionUrl leaves the url as it is in debug builds" <|
            \() -> Network.versionUrl "/content/lang/index.json" |> Expect.equal "/content/lang/index.json"
        , managerTests
        ]


encodeTests : Test
encodeTests =
    describe "encodeSocketRequest"
        [ test "requests without arguments" <|
            \() ->
                List.map encode [ FetchRoles, GameStart, GameNext, GameStop, RefetchJoinToken ]
                    |> Expect.equal
                        [ """{"$type":"fetch-roles"}"""
                        , """{"$type":"GameStart"}"""
                        , """{"$type":"GameNext"}"""
                        , """{"$type":"GameStop"}"""
                        , """{"$type":"RefetchJoinToken"}"""
                        ]
        , test "voting requests" <|
            \() ->
                List.map encode [ VotingStart "1", Vote "1" "2", VotingWait "1", VotingFinish "1" ]
                    |> Expect.equal
                        [ """{"$type":"VotingStart","vid":"1"}"""
                        , """{"$type":"Vote","vid":"1","id":"2"}"""
                        , """{"$type":"VotingWait","vid":"1"}"""
                        , """{"$type":"VotingFinish","vid":"1"}"""
                        ]
        , test "KickUser" <|
            \() -> encode (KickUser "u1") |> Expect.equal """{"$type":"KickUser","user":"u1"}"""
        , test "MoveSeat before another user and at the end" <|
            \() ->
                ( encode (MoveSeat "u1" (Just "u2")), encode (MoveSeat "u1" Nothing) )
                    |> Expect.equal
                        ( """{"$type":"MoveSeat","user":"u1","before":"u2"}"""
                        , """{"$type":"MoveSeat","user":"u1","before":null}"""
                        )
        , test "Message with and without phase" <|
            \() ->
                ( encode (Message (Just "Werewolf") Nothing "hi"), encode (Message Nothing Nothing "hi") )
                    |> Expect.equal
                        ( """{"$type":"Message","phase":"Werewolf","message":"hi"}"""
                        , """{"$type":"Message","message":"hi"}"""
                        )
        , test "Message in a chat room" <|
            \() ->
                encode (Message (Just "Witch") (Just 2) "hi")
                    |> Expect.equal """{"$type":"Message","phase":"Witch","room":2,"message":"hi"}"""
        , test "SetGameConfig sends only the changed fields" <|
            \() ->
                encode (SetGameConfig { editGameConfig | newLeader = Just "u2" })
                    |> Expect.equal """{"$type":"SetGameConfig","leader":"u2"}"""
        , test "SetGameConfig with every field" <|
            \() ->
                encode
                    (SetGameConfig
                        { newLeader = Just "u2"
                        , newConfig = Just <| Dict.fromList [ ( "Villager", 3 ), ( "Werewolf", 1 ) ]
                        , leaderIsPlayer = Just True
                        , newDeadCanSeeAllRoles = Just False
                        , newAllCanSeeRoleOfDead = Just True
                        , autostartVotings = Just False
                        , autofinishVotings = Just True
                        , votingTimeout = Just False
                        , autofinishRound = Just True
                        , theme = Just ( "Mode", "default" )
                        , settings = Just <| Dict.fromList [ ( "count", SettingInt 2 ), ( "player", SettingCharacter Nothing ) ]
                        }
                    )
                    |> Expect.equal
                        ("""{"$type":"SetGameConfig","leader":"u2","config":{"Villager":3,"Werewolf":1},"leader-is-player":true,"""
                            ++ """"dead-can-see-all-roles":false,"all-can-see-role-of-dead":true,"autostart-votings":false,"""
                            ++ """"autofinish-votings":true,"voting-timeout":false,"autofinish-rounds":true,"theme-impl":"Mode","theme-lang":"default","""
                            ++ """"settings":{"count":2,"player":null}}"""
                        )
        , test "SetUserConfig" <|
            \() ->
                ( encode (SetUserConfig { editUserConfig | newTheme = Just "#123456" })
                , encode (SetUserConfig { newTheme = Nothing, newBackground = Just "" })
                )
                    |> Expect.equal
                        ( """{"$type":"SetUserConfig","theme":"#123456"}"""
                        , """{"$type":"SetUserConfig","background":""}"""
                        )
        ]


editGameConfig : Network.EditGameConfig
editGameConfig =
    Network.editGameConfig


editUserConfig : Network.EditUserConfig
editUserConfig =
    Network.editUserConfig


managerTests : Test
managerTests =
    describe "NetworkManager"
        [ describe "socketAddress"
            [ test "http becomes ws" <|
                \() -> Manager.socketAddress "http://localhost:8015" "t" |> Expect.equal "ws://localhost:8015/ws/t"
            , test "https becomes wss" <|
                \() -> Manager.socketAddress "https://w.example" "t" |> Expect.equal "wss://w.example/ws/t"
            , test "a bare host gets wss" <|
                \() -> Manager.socketAddress "w.example" "t" |> Expect.equal "wss://w.example/ws/t"
            ]
        , test "connect stores the target" <|
            \() -> Manager.connect "a" "b" |> Tuple.first |> Expect.equal (Connected { api = "a", token = "b" })
        , test "exit disconnects" <|
            \() -> Tuple.first Manager.exit |> Expect.equal Unconnected
        , test "new is unconnected" <|
            \() -> Manager.new |> Expect.equal Unconnected
        , test "a close disrupts the connection" <|
            \() ->
                run [ Manager.WsClosed <| Ok <| closeEvent False (Just 2000) ] (Connected target)
                    |> Expect.equal
                        (DisruptedConnected target
                            { close = { code = 1006, reason = "" }, final = False, retryIn = Just 2000, time = Nothing, latest = Nothing }
                        )
        , test "the time of the first close is kept, the latest is updated" <|
            \() ->
                run
                    [ Manager.WsClosed <| Ok <| closeEvent False (Just 1000)
                    , Manager.GotTime <| Time.millisToPosix 10
                    , Manager.WsClosed <| Ok <| closeEvent True Nothing
                    , Manager.GotTime <| Time.millisToPosix 20
                    ]
                    (Connected target)
                    |> Expect.equal
                        (DisruptedConnected target
                            { close = { code = 1006, reason = "" }
                            , final = True
                            , retryIn = Nothing
                            , time = Just <| Time.millisToPosix 10
                            , latest = Just <| Time.millisToPosix 20
                            }
                        )
        , test "messages are ignored while unconnected" <|
            \() ->
                run [ Manager.WsClosed <| Ok <| closeEvent False Nothing, Manager.GotTime <| Time.millisToPosix 1 ] Unconnected
                    |> Expect.equal Unconnected
        , test "a close that can't be decoded is ignored" <|
            \() ->
                run [ Manager.WsClosed <| Err <| JD.Failure "bad" JE.null ] (Connected target)
                    |> Expect.equal (Connected target)
        , test "a time without close is ignored" <|
            \() ->
                run [ Manager.GotTime <| Time.millisToPosix 1 ] (Connected target)
                    |> Expect.equal (Connected target)
        , test "hasError" <|
            \() ->
                [ Unconnected, Connected target, run [ Manager.WsClosed <| Ok <| closeEvent False Nothing ] (Connected target) ]
                    |> List.map Manager.hasError
                    |> Expect.equal [ False, False, True ]
        , test "reconnected ends the disruption" <|
            \() ->
                run [ Manager.WsClosed <| Ok <| closeEvent False Nothing ] (Connected target)
                    |> Manager.reconnected
                    |> Expect.equal (Connected target)
        , test "reconnected keeps other states" <|
            \() -> [ Unconnected, Connected target ] |> List.map Manager.reconnected |> Expect.equal [ Unconnected, Connected target ]
        , test "canReconnect until the close is final" <|
            \() ->
                [ False, True ]
                    |> List.map (\final -> Manager.canReconnect { close = { code = 1006, reason = "" }, final = final, retryIn = Nothing, time = Nothing, latest = Nothing })
                    |> Expect.equal [ True, False ]
        , describe "decodeCloseEvent"
            [ test "all fields" <|
                \() ->
                    JD.decodeString Manager.decodeCloseEvent """{"code":4404,"reason":"gone","final":true,"retryIn":null}"""
                        |> Expect.equal (Ok { close = { code = 4404, reason = "gone" }, final = True, retryIn = Nothing })
            , test "retry" <|
                \() ->
                    JD.decodeString Manager.decodeCloseEvent """{"code":1006,"reason":"","final":false,"retryIn":1500}"""
                        |> Expect.equal (Ok { close = { code = 1006, reason = "" }, final = False, retryIn = Just 1500 })
            , test "without final and retryIn the close is final" <|
                \() ->
                    JD.decodeString Manager.decodeCloseEvent """{"code":1000,"reason":""}"""
                        |> Expect.equal (Ok { close = { code = 1000, reason = "" }, final = True, retryIn = Nothing })
            ]
        ]
