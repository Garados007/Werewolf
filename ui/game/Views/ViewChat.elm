module Views.ViewChat exposing (Msg(..), view)

import Data
import Dict exposing (Dict)
import Html exposing (Html, div, text)
import Html.Attributes as HA exposing (class)
import Html.Events as HE
import Html.Tools exposing (onNotShiftEnter)
import Language exposing (Language)
import Language.ServiceRenderer


type Msg
    = SetInput String
    | SetRoom (Maybe Int)
    | Send (Maybe Data.ChatTarget) String
    | Close


view :
    Language
    -> Data.Game
    -> Dict String Data.GameUser
    -> List Data.ChatLog
    -> Maybe (Maybe Int)
    -> String
    -> Html Msg
view lang game removedUser chats chosenRoom input =
    let
        target : Maybe Data.ChatTarget
        target =
            Data.selectChatTarget game.chats chosenRoom
    in
    div [ class "chat-box" ]
        [ chats
            |> List.reverse
            |> List.map
                (\{ entry, roomName, roomNumber } ->
                    case entry of
                        Data.ChatEntryMessage message ->
                            viewChatEntry lang game removedUser roomName roomNumber message

                        Data.ChatEntryService message ->
                            viewChatService lang game removedUser message
                )
            |> div [ class "chat-history", HA.id "chat-box-history" ]
        , viewMembers lang game removedUser target
        , div
            [ HA.classList
                [ ( "chat-input-box", True )
                , ( "disabled", target == Nothing )
                ]
            ]
            [ viewSelector lang game target
            , Html.textarea
                [ HA.value input

                -- server limit: chat-max-length in config.ini
                , HA.maxlength 1000
                , HA.disabled <| target == Nothing
                , HA.placeholder <|
                    if target == Nothing then
                        Language.getTextOrPath lang [ "chat", "cannot-write" ]

                    else
                        ""
                , HE.onInput SetInput
                , onNotShiftEnter <| Send target input
                ]
                []
            , div
                [ class "chat-input-send"
                , HE.onClick <| Send target input
                ]
                []
            ]
        , div
            [ class "chat-box-close"
            , HE.onClick Close
            ]
            [ text "X" ]
        ]


{-| Chooses the chat for the next message. It shows only while the user can write in more than one
chat.
-}
viewSelector : Language -> Data.Game -> Maybe Data.ChatTarget -> Html Msg
viewSelector lang game selected =
    let
        writable : List Data.ChatTarget
        writable =
            Data.writableChats game.chats

        value : Data.ChatTarget -> String
        value target =
            case target of
                Data.ChatScene ->
                    "scene"

                Data.ChatRoomTarget room ->
                    String.fromInt room.id

        label : Data.ChatTarget -> String
        label target =
            case target of
                Data.ChatScene ->
                    game.phase
                        |> Maybe.andThen (\phase -> Language.getText lang [ "theme", "scene", phase.langId ])
                        |> Maybe.withDefault (Language.getTextOrPath lang [ "chat", "scene" ])

                Data.ChatRoomTarget room ->
                    roomLabel lang game room
    in
    if List.length writable > 1 then
        writable
            |> List.map
                (\target ->
                    Html.option
                        [ HA.value <| value target
                        , HA.selected <| Just target == selected
                        ]
                        [ text <| label target ]
                )
            |> Html.select
                [ class "chat-input-room"
                , HA.title <| Language.getTextOrPath lang [ "chat", "select" ]
                , HE.onInput (SetRoom << String.toInt)
                ]

    else
        text ""


{-| The name of a chat room, with its number while the user knows several rooms with this name.
-}
roomLabel : Language -> Data.Game -> Data.ChatRoom -> String
roomLabel lang game room =
    Language.getTextOrPath lang [ "theme", "chat", room.name ]
        ++ (Data.chatRoomNumber game.chats.rooms room
                |> Maybe.map (\number -> " " ++ String.fromInt number)
                |> Maybe.withDefault ""
           )


{-| Who writes in the chosen chat room: its members and the game master who doesn't play.
-}
viewMembers : Language -> Data.Game -> Dict String Data.GameUser -> Maybe Data.ChatTarget -> Html Msg
viewMembers lang game removedUser target =
    case target of
        Just (Data.ChatRoomTarget room) ->
            let
                name : String -> String
                name id =
                    case Dict.get id game.user of
                        Just entry ->
                            entry.user.name

                        Nothing ->
                            Dict.get id removedUser
                                |> Maybe.map .name
                                |> Maybe.withDefault ("#" ++ id)
            in
            div
                [ class "chat-members"
                , HA.title <| Language.getTextOrPath lang [ "chat", "members" ]
                ]
                [ Html.span [ class "chat-members-room" ] [ text <| roomLabel lang game room ++ ":" ]
                , room.members
                    |> List.map name
                    |> List.sortBy String.toLower
                    |> String.join ", "
                    |> text
                ]

        _ ->
            text ""


viewChatEntry : Language -> Data.Game -> Dict String Data.GameUser -> Maybe String -> Maybe Int -> Data.ChatMessage -> Html Msg
viewChatEntry lang game removedUser roomName roomNumber chat =
    List.filterMap identity
        [ case ( chat.room, chat.phase ) of
            ( Just _, _ ) ->
                Just <| Language.ServiceRenderer.TokenVariable "chat"

            ( Nothing, Just _ ) ->
                Just <| Language.ServiceRenderer.TokenVariable "phase"

            ( Nothing, Nothing ) ->
                Nothing
        , Just <| Language.ServiceRenderer.TokenRaw " "
        , Just <| Language.ServiceRenderer.TokenVariable "user"
        , Just <| Language.ServiceRenderer.TokenRaw " "
        , Just <| Language.ServiceRenderer.TokenRaw chat.message
        ]
        |> Language.ServiceRenderer.renderTextTokens lang
            game
            removedUser
            (List.filterMap identity
                [ Maybe.map (Tuple.pair "phase" << Data.TextVarPhase) chat.phase
                , chat.room
                    |> Maybe.map
                        (\id ->
                            ( "chat"
                            , Data.TextVarChat (Maybe.withDefault ("#" ++ String.fromInt id) roomName) roomNumber
                            )
                        )
                , Just <| ( "user", Data.TextVarUser chat.sender )
                ]
                |> Dict.fromList
            )
        |> List.singleton
        |> div
            [ HA.classList
                [ ( "chat", True )
                , ( "can-send", chat.canSend )
                ]
            , HA.title <|
                if chat.canSend then
                    ""

                else
                    Language.getTextOrPath lang
                        [ "chat", "not-allowed" ]
            ]


viewChatService : Language -> Data.Game -> Dict String Data.GameUser -> Data.ChatServiceMessage -> Html Msg
viewChatService lang game removedUser chat =
    div
        [ HA.classList
            [ ( "chat", True )
            , ( "service", True )
            ]
        ]
        [ Language.ServiceRenderer.render lang game removedUser chat ]
