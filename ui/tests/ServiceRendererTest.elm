module ServiceRendererTest exposing (suite)

import Data exposing (TextVariable(..))
import Dict
import EventData exposing (EventData(..))
import Expect exposing (Expectation)
import Fixtures
import Json.Decode as JD
import Language exposing (Language(..))
import Language.ServiceRenderer as Renderer exposing (TextToken(..))
import Parser
import Test exposing (Test, describe, test)
import Test.Html.Query as Query
import Test.Html.Selector as Selector


node : List ( String, Language ) -> Language
node =
    LanguageNode << Dict.fromList


{-| theme.voting.{DailyVoting,default}.… texts
-}
language : Language
language =
    node
        [ ( "theme"
          , node
                [ ( "voting"
                  , node
                        [ ( "DailyVoting"
                          , node
                                [ ( "title", LanguageText "Daily vote" )
                                , ( "options", node [ ( "character", LanguageText "Kill {name}" ) ] )
                                ]
                          )
                        , ( "default"
                          , node
                                [ ( "title-logs", LanguageText "a vote" )
                                , ( "options", node [ ( "skip", LanguageText "Skip ({count})" ) ] )
                                ]
                          )
                        ]
                  )
                ]
          )
        ]


parse : String -> Result String (List TextToken)
parse =
    Parser.run Renderer.parser >> Result.mapError Parser.deadEndsToString


{-| `theme.logs.<key>` text for the recorded phase message.
-}
logText : String -> Language
logText text =
    node [ ( "theme", node [ ( "logs", node [ ( "Werewolf.Theme.Chats.NextPhaseLog", LanguageText text ) ] ) ] ) ]


{-| Render the recorded `epic` message (`Fixtures.chatServiceMessagePhase`) in the recorded
running game with `renderEpic`, and check the output.
-}
expectEpic : Language -> List Selector.Selector -> Expectation
expectEpic lang selectors =
    case
        ( JD.decodeString EventData.decodeEventData Fixtures.sendGameDataRunning
        , JD.decodeString EventData.decodeEventData Fixtures.chatServiceMessagePhase
        )
    of
        ( Ok (SendGameData state), Ok (ChatServiceMessage message) ) ->
            Renderer.renderEpic lang state.game Dict.empty message
                |> Query.fromHtml
                |> Query.has selectors

        _ ->
            Expect.fail "the fixtures don't decode"


suite : Test
suite =
    describe "Language.ServiceRenderer"
        [ describe "parser"
            [ test "text with variables" <|
                \() ->
                    parse "{voter} votes for {option}."
                        |> Expect.equal (Ok [ TokenVariable "voter", TokenRaw " votes for ", TokenVariable "option", TokenRaw "." ])
            , test "plain text" <|
                \() -> parse "no variables" |> Expect.equal (Ok [ TokenRaw "no variables" ])
            , test "empty text" <|
                \() -> parse "" |> Expect.equal (Ok [])
            , test "variables next to each other" <|
                \() -> parse "{a}{b}" |> Expect.equal (Ok [ TokenVariable "a", TokenVariable "b" ])
            , test "unclosed variable fails" <|
                \() ->
                    parse "text {open"
                        |> Result.toMaybe
                        |> Expect.equal Nothing
            ]
        , test "rawTextKey" <|
            \() ->
                Renderer.rawTextKey { key = "Werewolf.Theme.Chats.NextPhaseLog", epic = True, args = Dict.empty }
                    |> Expect.equal [ "theme", "logs", "Werewolf.Theme.Chats.NextPhaseLog" ]
        , describe "getVotingTitle"
            [ test "title of the voting" <|
                \() -> Renderer.getVotingTitle language "DailyVoting" |> Expect.equal (Just "Daily vote")
            , test "default log title" <|
                \() -> Renderer.getVotingTitle language "MajorSelection" |> Expect.equal (Just "a vote")
            , test "no texts" <|
                \() -> Renderer.getVotingTitle LanguageUnknown "DailyVoting" |> Expect.equal Nothing
            ]
        , describe "getVotingOptionText"
            [ test "option text of the voting" <|
                \() ->
                    Renderer.getVotingOptionText language "DailyVoting" "character" (Dict.singleton "name" "Heidi")
                        |> Expect.equal (Just "Kill Heidi")
            , test "default option text" <|
                \() ->
                    Renderer.getVotingOptionText language "DailyVoting" "skip" (Dict.singleton "count" "2")
                        |> Expect.equal (Just "Skip (2)")
            , test "unknown option" <|
                \() ->
                    Renderer.getVotingOptionText language "DailyVoting" "other" Dict.empty
                        |> Expect.equal Nothing
            ]
        , describe "renderEpic"
            [ test "formats the log text of the message" <|
                \() ->
                    expectEpic (logText "Next phase: {phase}")
                        [ Selector.class "special-content", Selector.text "Next phase: " ]
            , test "without a log text it shows the default output" <|
                \() ->
                    expectEpic LanguageUnknown
                        [ Selector.class "default"
                        , Selector.text "#Werewolf.Theme.Chats.NextPhaseLog: {phase=<OracleView>}"
                        ]
            , test "a broken log text shows the parse error" <|
                \() ->
                    expectEpic (logText "Next phase: {phase")
                        [ Selector.text "Language Parse Error [ theme, logs, Werewolf.Theme.Chats.NextPhaseLog ]" ]
            ]
        , test "renderDefaultVariable" <|
            \() ->
                [ TextVarPlain "text"
                , TextVarUser "42"
                , TextVarVoting "DailyVoting"
                , TextVarPhase "Night"
                , TextVarChat "dead" Nothing
                , TextVarChat "witch" (Just 2)
                , TextVarVotingOption "DailyVoting" "character" (Dict.fromList [ ( "name", "Heidi" ), ( "id", "7" ) ])
                ]
                    |> List.map Renderer.renderDefaultVariable
                    |> Expect.equal
                        [ "text"
                        , "<#42>"
                        , "<DailyVoting>"
                        , "<Night>"
                        , "<dead>"
                        , "<witch 2>"
                        , "<DailyVoting:character> {id=7, name=Heidi}"
                        ]
        ]
