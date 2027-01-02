module Views.ViewGamePhase exposing (Msg(..), view)

import Data
import Dict
import Html exposing (Html, div, text)
import Html.Attributes as HA exposing (class)
import Html.Events as HE
import Language exposing (Language)
import Maybe.Extra
import Network exposing (Request(..), SocketRequest(..))
import Time exposing (Posix)
import Url


type Msg
    = Noop
    | Send Request


view : Language -> Posix -> Data.Game -> Data.GamePhase -> Bool -> String -> Html Msg
view lang now game phase isLeader myId =
    let
        viewVoting : Data.GameVoting -> Html Msg
        viewVoting voting =
            div [ class "voting-box" ]
                [ div [ class "voting-header" ]
                    [ Language.getText lang
                        [ "theme", "voting", voting.langId, "title" ]
                        |> Maybe.Extra.orElseLazy
                            (\() ->
                                Language.getText lang
                                    [ "theme", "voting", "default", "title" ]
                            )
                        |> (\value ->
                                case value of
                                    Just x ->
                                        x

                                    Nothing ->
                                        "theme.voting." ++ voting.langId ++ ".title"
                           )
                        |> text
                        |> List.singleton
                        |> div [ class "title" ]
                    , div [ class "status" ]
                        [ Language.getTextOrPath lang
                            [ "game"
                            , "voting"
                            , if voting.started then
                                "started"

                              else
                                "not-started"
                            ]
                            |> text
                            |> List.singleton
                            |> div
                                [ HA.classList
                                    [ ( "started-state", True )
                                    , ( "started", voting.started )
                                    ]
                                ]
                        , Language.getTextOrPath lang
                            [ "game"
                            , "voting"
                            , if voting.canVote then
                                "can-vote"

                              else
                                "cannot-vote"
                            ]
                            |> text
                            |> List.singleton
                            |> div
                                [ HA.classList
                                    [ ( "can-vote-state", True )
                                    , ( "can-vote", voting.canVote )
                                    ]
                                ]
                        ]
                    ]
                , Dict.toList voting.options
                    |> List.map
                        (\( oid, option ) ->
                            div
                                [ HA.classList
                                    [ ( "voting-option", True )
                                    , ( "button", True )
                                    , List.member myId option.user
                                        |> Tuple.pair "voted"
                                    ]
                                , HA.title <|
                                    if List.isEmpty option.user then
                                        Language.getTextOrPath lang
                                            [ "game", "voting", "nobody-has-voted" ]

                                    else
                                        option.user
                                            |> List.map
                                                (\uid ->
                                                    (case Dict.get uid game.user of
                                                        Just { user } ->
                                                            user.name

                                                        Nothing ->
                                                            uid
                                                    )
                                                        ++ (case Data.voteWeight option uid of
                                                                1 ->
                                                                    ""

                                                                weight ->
                                                                    " ×" ++ String.fromInt weight
                                                           )
                                                )
                                            |> String.join ", "
                                            |> Tuple.pair "list"
                                            |> List.singleton
                                            |> Dict.fromList
                                            |> Language.getTextFormatOrPath lang
                                                [ "game", "voting", "has-voted-list" ]
                                , HE.onClick <|
                                    if voting.started && voting.canVote then
                                        Send <| SockReq <| Vote voting.id oid

                                    else
                                        Noop
                                ]
                                [ div
                                    [ class "bar"
                                    , (100
                                        * (toFloat <| Data.optionWeight option)
                                        / (Dict.values voting.options
                                            |> List.map Data.optionWeight
                                            |> List.sum
                                            |> max voting.maxVoter
                                            |> max 1
                                            |> toFloat
                                          )
                                        |> String.fromFloat
                                      )
                                        ++ "%"
                                        |> HA.style "width"
                                    ]
                                    []
                                , case Data.optionRole option of
                                    -- a role choice shows the card: image and name of the role
                                    Just role ->
                                        Html.span [ class "voting-option-role" ]
                                            [ -- the object shows its content when the role has no image
                                              Html.node "object"
                                                [ "/content/img/roles/"
                                                    ++ Url.percentEncode (Tuple.first game.theme)
                                                    ++ "/"
                                                    ++ Url.percentEncode role
                                                    ++ ".png"
                                                    |> HA.attribute "data"
                                                , HA.type_ "image/png"
                                                ]
                                                [ Html.img [ HA.src "/content/img/assasin.svg", HA.alt "" ] [] ]
                                            , Language.getTextOrPath lang [ "theme", "character", role, "name" ]
                                                |> text
                                            ]

                                    Nothing ->
                                        Language.getTextFormat lang
                                            [ "theme", "voting", voting.langId, "options", option.langId ]
                                            option.vars
                                            |> Maybe.Extra.orElseLazy
                                                (\() ->
                                                    Language.getTextFormatOrPath lang
                                                        [ "theme", "voting", "default", "options", option.langId ]
                                                        option.vars
                                                        |> Just
                                                )
                                            |> Maybe.withDefault option.langId
                                            |> text
                                            |> List.singleton
                                            |> Html.span []
                                ]
                        )
                    |> div [ class "voting-options" ]
                , List.filterMap identity
                    [ if isLeader && not game.leaderIsPlayer then
                        Just <|
                            if voting.started then
                                div
                                    [ class "button"
                                    , VotingFinish voting.id
                                        |> SockReq
                                        |> Send
                                        |> HE.onClick
                                    ]
                                    [ Language.getTextOrPath lang
                                        [ "game", "voting", "button", "end" ]
                                        |> text
                                    ]

                            else
                                div
                                    [ class "button"
                                    , VotingStart voting.id
                                        |> SockReq
                                        |> Send
                                        |> HE.onClick
                                    ]
                                    [ Language.getTextOrPath lang
                                        [ "game", "voting", "button", "start" ]
                                        |> text
                                    ]

                      else
                        Nothing
                    , if voting.started && (isLeader || voting.canVote) then
                        Maybe.andThen
                            (\time ->
                                let
                                    seconds : Int
                                    seconds =
                                        Time.posixToMillis time
                                            - Time.posixToMillis now
                                            |> (\t -> t // 1000)
                                            |> max 0
                                in
                                if seconds <= 30 then
                                    let
                                        missingPlayer : Int
                                        missingPlayer =
                                            Dict.values voting.options
                                                |> List.map (.user >> List.length)
                                                |> List.sum
                                                |> (-) voting.maxVoter
                                    in
                                    div
                                        [ class "button"
                                        , VotingWait voting.id
                                            |> SockReq
                                            |> Send
                                            |> HE.onClick
                                        , Dict.fromList
                                            [ String.fromInt seconds
                                                |> Tuple.pair "time-left"
                                            , missingPlayer
                                                * 45
                                                |> String.fromInt
                                                |> Tuple.pair "max-time"
                                            ]
                                            |> Language.getTextFormatOrPath lang
                                                [ "game", "voting", "button", "add-time-hint" ]
                                            |> HA.title
                                        ]
                                        [ String.fromInt seconds
                                            |> Tuple.pair "time-left"
                                            |> List.singleton
                                            |> Dict.fromList
                                            |> Language.getTextFormatOrPath lang
                                                [ "game", "voting", "button", "add-time" ]
                                            |> text
                                        ]
                                        |> Just

                                else
                                    Nothing
                            )
                            voting.timeout

                      else
                        Nothing
                    ]
                    |> (\list ->
                            if List.isEmpty list then
                                text ""

                            else
                                div [ class "voting-controls" ] list
                       )
                ]

        viewSequence : Data.SequenceInfo -> Html Msg
        viewSequence sequence =
            div [ class "sequence-box" ]
                [ div [ class "marker" ] []
                , div [ class "sequence-step" ]
                    [ String.concat
                        [ "("
                        , String.fromInt sequence.stepIndex
                        , " / "
                        , String.fromInt sequence.stepMax
                        , ")"
                        ]
                        |> text
                    ]
                , div [ class "sequence-name-box" ]
                    [ Language.getTextOrPath lang
                        [ "theme"
                        , "sequence"
                        , sequence.name
                        , "name"
                        ]
                        |> text
                        |> List.singleton
                        |> div [ class "sequence-name" ]
                    , div [ class "sequence-stepname" ] <|
                        List.singleton <|
                            text <|
                                Maybe.withDefault "" <|
                                    Maybe.Extra.orElseLazy
                                        (\() ->
                                            Just <|
                                                Language.getTextOrPath lang <|
                                                    case sequence.stepName of
                                                        Just name ->
                                                            [ "theme", "sequence", "default", "step", name ]

                                                        Nothing ->
                                                            [ "theme", "sequence", "default", "init" ]
                                        )
                                    <|
                                        Language.getText lang <|
                                            case sequence.stepName of
                                                Just name ->
                                                    [ "theme", "sequence", sequence.name, "step", name ]

                                                Nothing ->
                                                    [ "theme", "sequence", sequence.name, "init" ]
                    ]
                ]
    in
    div [ class "phase-container" ]
        [ List.map viewSequence game.sequences
            |> div
                [ HA.classList
                    [ ( "phase-sequences", True )
                    , ( "auto-skip", game.autoSkip )
                    ]
                ]
        , List.map viewVoting phase.voting
            |> div [ class "phase-votings" ]
        ]
