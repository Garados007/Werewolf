module EventDataTest exposing (suite)

import Data
import Dict
import EventData exposing (EventData(..))
import Expect
import Fixtures
import Json.Decode as JD
import ModeSetting exposing (SettingValue(..))
import Test exposing (Test, describe, test)
import Time


decode : String -> Result String EventData
decode =
    JD.decodeString EventData.decodeEventData
        >> Result.mapError JD.errorToString


{-| Decode a fixture and compare it with the expected event.
-}
expectEvent : EventData -> String -> Expect.Expectation
expectEvent expected json =
    decode json |> Expect.equal (Ok expected)


posix : Int -> Time.Posix
posix =
    Time.millisToPosix


suite : Test
suite =
    describe "EventData.decodeEventData"
        [ describe "recorded server events"
            [ test "SendGameData in the lobby" <|
                \() ->
                    case decode Fixtures.sendGameDataLobby of
                        Ok (SendGameData state) ->
                            Expect.all
                                [ \s -> Expect.equal "6b11f72dba3ba947edfb2271" s.user
                                , \s -> Expect.equal Nothing s.game.phase
                                , \s -> Expect.equal "6b11f72dba3ba947edfb2271" s.game.leader
                                , \s -> Expect.equal [ "6b11f72dba3ba947edfb2271", "6b11f72dba3ba947edfb2272" ] s.game.seats
                                , \s -> Expect.equal 2 (Dict.size s.game.user)
                                ]
                                state

                        other ->
                            Expect.fail <| "unexpected result: " ++ resultName other
            , test "SendGameData of a running game" <|
                \() ->
                    case decode Fixtures.sendGameDataRunning of
                        Ok (SendGameData state) ->
                            Expect.all
                                [ \s -> Expect.equal 8 (Dict.size s.game.user)
                                , \s ->
                                    Expect.equal (Just "DailyVote")
                                        (Maybe.map .langId s.game.phase)
                                , \s ->
                                    Expect.equal (Just "#34a3fe")
                                        (Maybe.map (.stage >> .theme) s.game.phase)
                                , \s ->
                                    Expect.equal [ "73" ]
                                        (s.game.phase
                                            |> Maybe.map (.voting >> List.map .id)
                                            |> Maybe.withDefault []
                                        )
                                , \s ->
                                    Expect.equal (Just 2)
                                        (s.game.phase
                                            |> Maybe.andThen (.voting >> List.head)
                                            |> Maybe.andThen (.options >> Dict.get "4")
                                            |> Maybe.map (.user >> List.length)
                                        )
                                , \s -> Expect.equal ( "Theme.werewolf.Mode_BasicWerewolf", "default" ) s.game.theme
                                , \s ->
                                    Expect.equal
                                        { scene = { canRead = True, canWrite = True }
                                        , rooms = [ { id = 1, name = "dead", canWrite = False, members = [ "6b11f889db3fbf6d47961e8e" ] } ]
                                        }
                                        s.game.chats
                                , \s -> Expect.equal Nothing s.game.winner
                                , \s -> Expect.equal [] s.game.sequences
                                ]
                                state

                        other ->
                            Expect.fail <| "unexpected result: " ++ resultName other
            , test "submit-roles" <|
                \() ->
                    case decode Fixtures.submitRoles of
                        Ok (SubmitRoles roles) ->
                            Dict.get "Theme.werewolf.Mode_BasicWerewolf" roles
                                |> Maybe.map (List.take 2)
                                |> Expect.equal (Just [ "Villager", "Werewolf" ])

                        other ->
                            Expect.fail <| "unexpected result: " ++ resultName other
            , test "SetGameConfig" <|
                \() ->
                    Fixtures.setGameConfig
                        |> expectEvent
                            (SetGameConfig
                                { config =
                                    Dict.fromList
                                        [ ( "Hunter", 1 )
                                        , ( "Oracle", 1 )
                                        , ( "Villager", 3 )
                                        , ( "Werewolf", 2 )
                                        , ( "Witch", 1 )
                                        ]
                                , leaderIsPlayer = True
                                , deadCanSeeAllRoles = True
                                , allCanSeeRoleOfDead = False
                                , autostartVotings = True
                                , autofinishVotings = False
                                , votingTimeout = True
                                , autofinishRound = True
                                , theme = ( "Theme.werewolf.Mode_BasicWerewolf", "default" )
                                , settings = Dict.empty
                                }
                            )
            , test "SetGameConfig with mode settings" <|
                \() ->
                    case
                        decode
                            (String.replace "\"autofinish-rounds\": true,"
                                "\"autofinish-rounds\": true, \"settings\": {\"flag\": true, \"count\": 3, \"kind\": \"Official\", \"player\": null},"
                                Fixtures.setGameConfig
                            )
                    of
                        Ok (SetGameConfig config) ->
                            Expect.equal
                                (Dict.fromList
                                    [ ( "count", SettingInt 3 )
                                    , ( "flag", SettingBool True )
                                    , ( "kind", SettingString "Official" )
                                    , ( "player", SettingCharacter Nothing )
                                    ]
                                )
                                config.settings

                        other ->
                            Expect.fail <| "unexpected result: " ++ resultName other
            , test "GameStart" <|
                \() ->
                    case decode Fixtures.gameStart of
                        Ok (GameStart participants) ->
                            Expect.all
                                [ \p -> Expect.equal 8 (Dict.size p)
                                , \p ->
                                    Dict.get "6b11f6bbba3ba947edfb226d" p
                                        |> Expect.equal
                                            (Just <| Just { tags = [], role = Just "Villager", enabled = True })
                                ]
                                participants

                        other ->
                            Expect.fail <| "unexpected result: " ++ resultName other
            , test "NextPhase" <|
                \() -> expectEvent (NextPhase <| Just "OracleView") Fixtures.nextPhase
            , test "NextPhase without a phase" <|
                \() -> expectEvent (NextPhase Nothing) """{"$type":"NextPhase","phase":null}"""
            , test "AddVoting" <|
                \() ->
                    case decode Fixtures.addVoting of
                        Ok (AddVoting voting) ->
                            Expect.all
                                [ \v -> Expect.equal "8" v.id
                                , \v -> Expect.equal "MajorSelection" v.langId
                                , \v -> Expect.equal ( True, True, 6 ) ( v.started, v.canVote, v.maxVoter )
                                , \v -> Expect.equal (Just <| posix 1796339666655) v.timeout
                                , \v -> Expect.equal 6 (Dict.size v.options)
                                , \v ->
                                    Dict.get "0" v.options
                                        |> Expect.equal
                                            (Just
                                                { langId = "character"
                                                , vars = Dict.singleton "name" "Heidi"
                                                , user = []
                                                , weights = Dict.empty
                                                }
                                            )
                                ]
                                voting

                        other ->
                            Expect.fail <| "unexpected result: " ++ resultName other
            , test "SetVotingVote" <|
                \() ->
                    expectEvent (SetVotingVote "10" "1" "6b11f6bbba3ba947edfb226c" Dict.empty)
                        Fixtures.setVotingVote
            , test "SetVotingVote with a weight" <|
                \() ->
                    Fixtures.setVotingVote
                        |> String.replace "\"voter\": \"6b11f6bbba3ba947edfb226c\"" "\"voter\": \"6b11f6bbba3ba947edfb226c\", \"weights\": { \"6b11f6bbba3ba947edfb226c\": 2 }"
                        |> expectEvent (SetVotingVote "10" "1" "6b11f6bbba3ba947edfb226c" (Dict.singleton "6b11f6bbba3ba947edfb226c" 2))
            , test "SetVotingTimeout" <|
                \() ->
                    expectEvent (SetVotingTimeout "10" <| Just <| posix 1796339668293)
                        Fixtures.setVotingTimeout
            , test "SetVotingTimeout without timeout" <|
                \() ->
                    expectEvent (SetVotingTimeout "10" Nothing)
                        """{"$type":"SetVotingTimeout","id":"10","timeout":null}"""
            , test "RemoveVoting" <|
                \() -> expectEvent (RemoveVoting "10") Fixtures.removeVoting
            , test "OnRoleInfoChanged" <|
                \() ->
                    expectEvent
                        (OnRoleInfoChanged (Just "6b11f6bbba3ba947edfb226b")
                            { tags = [ "HasHealPotion", "Killed" ], role = Just "Witch", enabled = False }
                        )
                        Fixtures.onRoleInfoChanged
            , test "OnRoleInfoChanged with an unknown role" <|
                \() ->
                    expectEvent
                        (OnRoleInfoChanged (Just "6b11f6bbba3ba947edfb226b")
                            { tags = [], role = Nothing, enabled = True }
                        )
                        Fixtures.onRoleInfoChangedUnknownRole
            , test "PlayerNotification" <|
                \() ->
                    expectEvent
                        (PlayerNotification "KilledAtNight"
                            [ "6b11f6bbba3ba947edfb226b", "6b11f6bbba3ba947edfb226f" ]
                        )
                        Fixtures.playerNotification
            , test "SendSequences" <|
                \() ->
                    expectEvent
                        (SendSequences
                            [ { name = "HunterKill", stepName = Just "vote", stepIndex = 1, stepMax = 1, target = Just "Frank" }
                            , { name = "MajorInheritance", stepName = Just "vote", stepIndex = 1, stepMax = 1, target = Just "Heidi" }
                            ]
                            True
                        )
                        Fixtures.sendSequences
            , test "SendSequences without sequences" <|
                \() -> expectEvent (SendSequences [] True) Fixtures.sendSequencesEmpty
            , test "ChatServiceMessage of a vote" <|
                \() ->
                    expectEvent
                        (ChatServiceMessage
                            { key = "Werewolf.Theme.Chats.SetVotingVoteLog"
                            , epic = False
                            , args =
                                Dict.fromList
                                    [ ( "option"
                                      , Data.TextVarVotingOption "MajorSelection"
                                            "character"
                                            (Dict.singleton "name" "Heidi")
                                      )
                                    , ( "voter", Data.TextVarUser "6b11f6bbba3ba947edfb226e" )
                                    , ( "voting", Data.TextVarVoting "MajorSelection" )
                                    ]
                            }
                        )
                        Fixtures.chatServiceMessageVote
            , test "ChatServiceMessage of a phase" <|
                \() ->
                    expectEvent
                        (ChatServiceMessage
                            { key = "Werewolf.Theme.Chats.NextPhaseLog"
                            , epic = True
                            , args = Dict.singleton "phase" (Data.TextVarPhase "OracleView")
                            }
                        )
                        Fixtures.chatServiceMessagePhase
            , test "GameEnd of a server without win and factions" <|
                \() ->
                    case decode Fixtures.gameEnd of
                        Ok (GameEnd { winner, win, factions }) ->
                            Expect.equal ( Just 6, Nothing, Dict.empty ) ( Maybe.map List.length winner, win, factions )

                        other ->
                            Expect.fail <| "unexpected result: " ++ resultName other
            , test "GameEnd with the win and the factions" <|
                \() ->
                    expectEvent
                        (GameEnd
                            { winner = Just [ "a", "b" ]
                            , win = Just "OnlyVillager"
                            , factions = Dict.fromList [ ( "a", "Village" ), ( "b", "Village" ), ( "c", "Wolves" ) ]
                            , rolePaths = Dict.singleton "c" [ "Thief", "Werewolf" ]
                            , spares = Dict.singleton "c" [ "Villager", "Villager" ]
                            , unused = [ "Werewolf" ]
                            }
                        )
                        Fixtures.gameEndWithFactions
            , test "GameEnd without winner" <|
                \() ->
                    expectEvent (GameEnd { winner = Nothing, win = Nothing, factions = Dict.empty, rolePaths = Dict.empty, spares = Dict.empty, unused = [] })
                        """{"$type":"GameEnd","winner":null,"win":null,"factions":{}}"""
            , test "SendStats" <|
                \() ->
                    case decode Fixtures.sendStats of
                        Ok (SendStats stats) ->
                            Expect.all
                                [ \s -> Expect.equal 8 (Dict.size s)
                                , \s ->
                                    Dict.get "6b11f6bbba3ba947edfb2270" s
                                        |> Expect.equal
                                            (Just
                                                ( { winGames = 0, killed = 1, looseGames = 1, leader = 0 }
                                                , { level = 0, xp = 0, maxXp = 40 }
                                                )
                                            )
                                ]
                                stats

                        other ->
                            Expect.fail <| "unexpected result: " ++ resultName other
            , test "OnlineNotification" <|
                \() ->
                    expectEvent
                        (OnlineNotification "6b11f6bbba3ba947edfb226d"
                            { isOnline = True, counter = 1, lastChanged = posix 1796339387621 }
                        )
                        Fixtures.onlineNotification
            , test "AddParticipant" <|
                \() ->
                    expectEvent
                        (AddParticipant "6b11f72eba3ba947edfb2273"
                            { name = "Bob"
                            , img = "@I22uXeAdIGrn5Jci90VA"
                            , isGuest = True
                            , stats = { winGames = 0, killed = 0, looseGames = 0, leader = 0 }
                            , level = { level = 0, xp = 0, maxXp = 40 }
                            }
                        )
                        Fixtures.addParticipant
            , test "ChatEvent" <|
                \() ->
                    expectEvent
                        (ChatEvent
                            { sender = "6b11f72dba3ba947edfb2271"
                            , phase = Nothing
                            , room = Nothing
                            , message = "hello"
                            , canSend = True
                            }
                        )
                        Fixtures.chatEvent
            , test "ChatEvent in a chat room" <|
                \() ->
                    expectEvent
                        (ChatEvent
                            { sender = "6b11f889db3fbf6d47961e8e"
                            , phase = Just "Witch"
                            , room = Just 2
                            , message = "who dies?"
                            , canSend = True
                            }
                        )
                        Fixtures.chatEventRoom
            , test "SendChatRooms" <|
                \() ->
                    expectEvent
                        (SendChatRooms
                            { scene = { canRead = True, canWrite = False }
                            , rooms =
                                [ { id = 1, name = "dead", canWrite = False, members = [] }
                                , { id = 2, name = "night", canWrite = True, members = [ "6b11f889db3fbf6d47961e8e" ] }
                                ]
                            }
                        )
                        Fixtures.sendChatRooms
            , test "GetJoinToken" <|
                \() ->
                    expectEvent
                        (GetJoinToken { token = "P8A9", aliveUntil = posix 1796340403757 })
                        Fixtures.getJoinToken
            , test "ErrorMessage" <|
                \() -> expectEvent (ErrorMessage "player is not a participant") Fixtures.errorMessage
            , test "OnLeaderChanged" <|
                \() -> expectEvent (OnLeaderChanged "6b11f72dba3ba947edfb2272") Fixtures.onLeaderChanged
            ]
        , describe "events from the server classes"
            [ test "RemoveParticipant" <|
                \() -> expectEvent (RemoveParticipant "6b11f72eba3ba947edfb2273") Fixtures.removeParticipant
            , test "SeatsChanged" <|
                \() -> expectEvent (SeatsChanged [ "6b11f72dba3ba947edfb2272", "6b11f72dba3ba947edfb2271" ]) Fixtures.seatsChanged
            , test "SetUserConfig" <|
                \() ->
                    expectEvent
                        (SetUserConfig { theme = "#336699", background = "/content/img/bg.png" })
                        Fixtures.setUserConfig
            , test "SendStage" <|
                \() ->
                    expectEvent
                        (SendStage
                            { langId = "DailyVote"
                            , backgroundId = "/content/img/stage/Werewolf.Theme.Default.Stages.DayStage/background-day.png"
                            , theme = "#34a3fe"
                            }
                        )
                        Fixtures.sendStage
            , test "MultiPlayerNotification" <|
                \() ->
                    expectEvent
                        (Dict.fromList
                            [ ( "HunterKill", [ "6b11f6bbba3ba947edfb226f", "6b11f6bbba3ba947edfb226d" ] )
                            , ( "KilledAtNight", [ "6b11f6bbba3ba947edfb226b" ] )
                            ]
                            |> MultiPlayerNotification
                        )
                        Fixtures.multiPlayerNotification
            , test "RemoveVotingVote" <|
                \() ->
                    expectEvent (RemoveVotingVote "10" "1" "6b11f6bbba3ba947edfb226c")
                        Fixtures.removeVotingVote
            , test "EnterMaintenance" <|
                \() ->
                    expectEvent (Maintenance (Just "update") (posix 1796341500000))
                        Fixtures.enterMaintenance
            , test "Success" <|
                \() -> expectEvent Success Fixtures.success
            ]
        , describe "invalid input"
            [ test "unknown event type" <|
                \() ->
                    decode """{"$type":"DoesNotExist"}"""
                        |> Result.mapError (String.contains "unknown event DoesNotExist")
                        |> Expect.equal (Err True)
            , test "missing $type" <|
                \() ->
                    decode """{"id":"1"}"""
                        |> isErr
                        |> Expect.equal True
            , -- The server never sends a null config; the decoder stays strict anyway.
              test "SetUserConfig with a null config is rejected" <|
                \() ->
                    decode """{"$type":"SetUserConfig","user-config":null}"""
                        |> isErr
                        |> Expect.equal True
            ]
        ]


isErr : Result e a -> Bool
isErr result =
    case result of
        Ok _ ->
            False

        Err _ ->
            True


resultName : Result String EventData -> String
resultName result =
    case result of
        Err e ->
            "Err " ++ e

        Ok _ ->
            "Ok with another event"
