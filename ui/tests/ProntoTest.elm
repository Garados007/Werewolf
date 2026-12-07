module ProntoTest exposing (suite)

import Expect
import Fixtures
import Json.Decode as JD
import Pronto
import Test exposing (Test, describe, test)
import Time


config : Pronto.ProntoConfig
config =
    { host = "https://pronto.example" }


suite : Test
suite =
    describe "Pronto"
        [ describe "decoders"
            [ test "target host" <|
                \() ->
                    JD.decodeString Pronto.decodeTargetHost Fixtures.prontoTargetHost
                        |> Expect.equal
                            (Ok
                                { id = "ca4935693fe4412b80dde5d9d19da8fd"
                                , apiUri = "http://localhost:18110"
                                , gameUri = "http://localhost:18110"
                                }
                            )
            , test "server state (last-seen without time zone)" <|
                \() ->
                    JD.decodeString Pronto.decodeServerState Fixtures.prontoServerInfo
                        |> Expect.equal
                            (Ok
                                { id = "ca4935693fe4412b80dde5d9d19da8fd"
                                , lastSeen = Time.millisToPosix 1796339584254
                                , lastSeenSec = 23.014002
                                , info =
                                    { name = "LOCAL dev"
                                    , uri = "http://localhost:18110"
                                    , developer = False
                                    , fallback = False
                                    , full = False
                                    , maintenance = False
                                    , maxClients = Nothing
                                    , games =
                                        [ { name = "werewolf"
                                          , uri = "http://localhost:18110"
                                          , rooms = 1
                                          , maxRooms = Nothing
                                          , clients = 0
                                          }
                                        ]
                                    }
                                }
                            )
            , test "server info: missing or null flags are False" <|
                \() ->
                    JD.decodeString Pronto.decodeServerState
                        """{"id":"1","last-seen":"2026-12-03 23:13:04","last-seen-sec":1,"info":{"name":"n","uri":"u","developer":null,"max-clients":20,"games":[]}}"""
                        |> Result.map (\s -> ( ( s.info.developer, s.info.fallback ), ( s.info.full, s.info.maintenance ), s.info.maxClients ))
                        |> Expect.equal (Ok ( ( False, False ), ( False, False ), Just 20 ))
            , test "server state with an invalid date" <|
                \() ->
                    JD.decodeString Pronto.decodeServerState
                        """{"id":"1","last-seen":"yesterday","last-seen-sec":1,"info":{"name":"n","uri":"u","games":[]}}"""
                        |> Result.toMaybe
                        |> Expect.equal Nothing
            , test "join token info" <|
                \() ->
                    JD.decodeString Pronto.decodeJoinTokenInfo Fixtures.prontoJoinToken
                        |> Expect.equal
                            (Ok
                                { server = "ca4935693fe4412b80dde5d9d19da8fd"
                                , game = "werewolf"
                                , lobby = "oBI9VlExOf5PlkRDERxqZdcT"
                                , apiUri = "http://localhost:18110"
                                , gameUri = Just "http://localhost:18110"
                                }
                            )
            , test "join token info without game uri" <|
                \() ->
                    JD.decodeString Pronto.decodeJoinTokenInfo
                        """{"server":"s","game":"werewolf","lobby":"l","api-uri":"a","game-uri":null}"""
                        |> Result.map .gameUri
                        |> Expect.equal (Ok Nothing)
            ]
        , describe "urls"
            [ test "server info" <|
                \() ->
                    Pronto.serverInfoUrl config "a b"
                        |> Expect.equal "https://pronto.example/v1/info/a%20b"
            , test "target host with default arguments" <|
                \() ->
                    Pronto.targetHostUrl config (Pronto.getTargetHostArgs "werewolf")
                        |> Expect.equal "https://pronto.example/v1/new?game=werewolf&developer=false&fallback=true"
            , test "target host for developers without fallback" <|
                \() ->
                    Pronto.targetHostUrl config { game = "were wolf", developer = True, fallback = False }
                        |> Expect.equal "https://pronto.example/v1/new?game=were%20wolf&developer=true&fallback=false"
            , test "join token" <|
                \() ->
                    Pronto.joinTokenInfoUrl config "AB/1"
                        |> Expect.equal "https://pronto.example/v1/token/AB%2F1"
            ]
        ]
