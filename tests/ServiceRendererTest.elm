module ServiceRendererTest exposing (suite)

import Data exposing (TextVariable(..))
import Dict
import Expect
import Language exposing (Language(..))
import Language.ServiceRenderer as Renderer exposing (TextToken(..))
import Parser
import Test exposing (Test, describe, test)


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
        , test "renderDefaultVariable" <|
            \() ->
                [ TextVarPlain "text"
                , TextVarUser "42"
                , TextVarVoting "DailyVoting"
                , TextVarPhase "Night"
                , TextVarVotingOption "DailyVoting" "character" (Dict.fromList [ ( "name", "Heidi" ), ( "id", "7" ) ])
                ]
                    |> List.map Renderer.renderDefaultVariable
                    |> Expect.equal
                        [ "text"
                        , "<#42>"
                        , "<DailyVoting>"
                        , "<Night>"
                        , "<DailyVoting:character> {id=7, name=Heidi}"
                        ]
        ]
