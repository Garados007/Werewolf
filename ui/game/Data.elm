module Data exposing
    ( ChatEntry(..)
    , ChatLog
    , ChatMessage
    , ChatRoom
    , ChatRooms
    , ChatServiceMessage
    , ChatTarget(..)
    , Game
    , GameGlobalState
    , GameParticipant
    , GamePhase
    , GameResult
    , GameStage
    , GameUser
    , GameUserEntry
    , GameUserStats
    , GameVoting
    , GameVotingOption
    , LobbyJoinToken
    , OnlineInfo
    , RoleTemplates
    , SequenceInfo
    , TextVariable(..)
    , UserConfig
    , UserInfo
    , chatRoomNumber
    , decodeChatMessage
    , decodeChatRooms
    , decodeChatServiceMessage
    , decodeError
    , decodeGameGlobalState
    , decodeGameResult
    , decodeRoleTemplates
    , decodeSequenceInfo
    , decodeTextVariable
    , optionRole
    , optionWeight
    , readableChats
    , selectChatTarget
    , voteWeight
    , writableChats
    )

import Dict exposing (Dict)
import Iso8601
import Json.Decode as JD exposing (Decoder)
import Json.Decode.Pipeline exposing (optional, required)
import Level exposing (LevelData)
import ModeSetting exposing (SettingValue)
import Time exposing (Posix)


type alias UserInfo =
    { username : String
    , picture : String
    }


type alias LobbyJoinToken =
    { token : String
    , aliveUntil : Posix
    }


type alias RoleTemplates =
    Dict String (List String)


decodeRoleTemplates : Decoder RoleTemplates
decodeRoleTemplates =
    JD.dict <| JD.list JD.string


type alias GameGlobalState =
    { game : Game
    , user : String
    , userConfig : UserConfig
    }


type alias Game =
    { leader : String

    -- the user ids in the seating order (a circle: the first sits right of the last); in a
    -- running game the order frozen at its start, seat number = position + 1
    , seats : List String
    , phase : Maybe GamePhase
    , user : Dict String GameUserEntry
    , winner : Maybe (List String)
    , win : Maybe String
    , factions : Dict String String

    -- the roles of the players who changed their role in the last game (user id -> role names)
    , rolePaths : Dict String (List String)

    -- the spare cards of the last game (user id -> role names) and the cards nobody got
    , spares : Dict String (List String)
    , unused : List String
    , config : Dict String Int
    , leaderIsPlayer : Bool
    , deadCanSeeAllRoles : Bool
    , allCanSeeRoleOfDead : Bool
    , autostartVotings : Bool
    , autofinishVotings : Bool
    , votingTimeout : Bool
    , autofinishRound : Bool

    -- the values of the mode settings (name -> value)
    , settings : Dict String SettingValue
    , theme : ( String, String )
    , sequences : List SequenceInfo
    , autoSkip : Bool
    , chats : ChatRooms
    }


{-| The result of a game: the winners (`Nothing` without a result), the name of the win that
ended the game, the faction of each player at the end (user id -> faction; empty in a mode
without factions), the roles of each player who changed their role, in their order (user id
-> role names), the spare cards of each player who was dealt some (user id -> role names) and the
cards nobody got.
-}
type alias GameResult =
    { winner : Maybe (List String)
    , win : Maybe String
    , factions : Dict String String
    , rolePaths : Dict String (List String)
    , spares : Dict String (List String)
    , unused : List String
    }


decodeGameResult : Decoder GameResult
decodeGameResult =
    JD.succeed GameResult
        |> withGameResult


{-| The fields of the result of the last game (`winner`, `win`, `factions`, `role-paths`,
`spares`, `unused`), as the game end and the game data send them.
-}
withGameResult : Decoder (Maybe (List String) -> Maybe String -> Dict String String -> Dict String (List String) -> Dict String (List String) -> List String -> a) -> Decoder a
withGameResult =
    required "winner" (JD.nullable <| JD.list JD.string)
        >> optional "win" (JD.nullable JD.string) Nothing
        >> optional "factions" (JD.dict JD.string) Dict.empty
        >> optional "role-paths" (JD.dict (JD.list JD.string)) Dict.empty
        >> optional "spares" (JD.dict (JD.list JD.string)) Dict.empty
        >> optional "unused" (JD.list JD.string) []


type alias GameUserEntry =
    { role : Maybe GameParticipant
    , user : GameUser
    , online : OnlineInfo
    }


type alias OnlineInfo =
    { isOnline : Bool
    , counter : Int
    , lastChanged : Posix
    }


type alias GamePhase =
    { langId : String
    , stage : GameStage
    , voting : List GameVoting
    }


type alias GameStage =
    { langId : String
    , backgroundId : String
    , theme : String
    }


type alias GameVoting =
    { id : String
    , langId : String
    , started : Bool
    , canVote : Bool
    , maxVoter : Int
    , timeout : Maybe Posix
    , options : Dict String GameVotingOption
    }


type alias GameVotingOption =
    { langId : String
    , vars : Dict String String
    , user : List String

    -- voter -> the weight of the vote, only for votes that don't weigh 1
    , weights : Dict String Int
    }


{-| The weight of the vote of a user for an option (1 unless the server sent another one).
-}
voteWeight : GameVotingOption -> String -> Int
voteWeight option voter =
    Dict.get voter option.weights |> Maybe.withDefault 1


{-| The role of a role choice (a spare card, say): the server sends it as the option `#role`
(no option of the logic has this id) with the role name in the variable `role`.
-}
optionRole : GameVotingOption -> Maybe String
optionRole option =
    if option.langId == "#role" then
        Dict.get "role" option.vars

    else
        Nothing


{-| The sum of the weights of the votes for an option.
-}
optionWeight : GameVotingOption -> Int
optionWeight option =
    List.map (voteWeight option) option.user |> List.sum


type alias GameParticipant =
    { tags : List String
    , role : Maybe String
    , enabled : Bool
    }


type alias GameUser =
    { name : String
    , img : String
    , isGuest : Bool
    , stats : GameUserStats
    , level : LevelData
    }


type alias GameUserStats =
    { winGames : Int
    , killed : Int
    , looseGames : Int
    , leader : Int
    }


type alias UserConfig =
    { theme : String
    , background : String
    }


decodeGameGlobalState : Decoder GameGlobalState
decodeGameGlobalState =
    JD.succeed GameGlobalState
        |> required "game"
            (JD.succeed Game
                |> required "leader" JD.string
                |> required "seats" (JD.list JD.string)
                |> required "phase"
                    (JD.succeed GamePhase
                        |> required "lang-id" JD.string
                        |> required "stage"
                            (JD.succeed GameStage
                                |> required "lang-id" JD.string
                                |> required "background-id" JD.string
                                |> required "theme" JD.string
                            )
                        |> required "voting"
                            (JD.succeed GameVoting
                                |> required "id" JD.string
                                |> required "lang-id" JD.string
                                |> required "started" JD.bool
                                |> required "can-vote" JD.bool
                                |> required "max-voter" JD.int
                                |> required "timeout"
                                    (JD.nullable Iso8601.decoder)
                                |> required "options"
                                    (JD.succeed GameVotingOption
                                        |> required "lang-id" JD.string
                                        |> required "vars" (JD.dict JD.string)
                                        |> required "user" (JD.list JD.string)
                                        |> optional "weights" (JD.dict JD.int) Dict.empty
                                        |> JD.dict
                                    )
                                |> JD.list
                            )
                        |> JD.nullable
                    )
                |> required "users"
                    (JD.succeed GameUserEntry
                        |> required "role"
                            (JD.succeed GameParticipant
                                |> required "tags" (JD.list JD.string)
                                |> required "role" (JD.nullable JD.string)
                                |> required "enabled" JD.bool
                                |> JD.nullable
                            )
                        |> required "user"
                            (JD.succeed GameUser
                                |> required "name" JD.string
                                |> required "img" JD.string
                                |> required "is-guest" JD.bool
                                |> required "stats"
                                    (JD.succeed GameUserStats
                                        |> required "win-games" JD.int
                                        |> required "killed" JD.int
                                        |> required "loose-games" JD.int
                                        |> required "leader" JD.int
                                    )
                                -- level
                                |> required "stats"
                                    (JD.succeed LevelData
                                        |> required "level" JD.int
                                        |> required "current-xp" JD.int
                                        |> required "max-xp" JD.int
                                    )
                            )
                        |> JD.andThen
                            (\x ->
                                JD.succeed OnlineInfo
                                    |> required "is-online" JD.bool
                                    |> required "online-counter" JD.int
                                    |> required "last-online-change" Iso8601.decoder
                                    |> JD.map (\y -> x y)
                            )
                        |> JD.dict
                    )
                |> withGameResult
                |> required "config" (JD.dict JD.int)
                |> required "leader-is-player" JD.bool
                |> required "dead-can-see-all-roles" JD.bool
                |> required "all-can-see-role-of-dead" JD.bool
                |> required "autostart-votings" JD.bool
                |> required "autofinish-votings" JD.bool
                |> required "voting-timeout" JD.bool
                |> required "autofinish-rounds" JD.bool
                |> optional "settings" (JD.dict ModeSetting.decodeValue) Dict.empty
                |> required "theme"
                    (JD.map2 Tuple.pair
                        (JD.index 0 JD.string)
                        (JD.index 1 JD.string)
                    )
                |> required "sequences" (JD.list decodeSequenceInfo)
                |> required "auto-skip" JD.bool
                |> required "chats" decodeChatRooms
            )
        |> required "user" JD.string
        |> required "user-config"
            (JD.succeed UserConfig
                |> required "theme" JD.string
                |> required "background" JD.string
            )


decodeError : Decoder (Maybe String)
decodeError =
    JD.string
        |> JD.nullable
        |> JD.field "error"


{-| An entry of the chat. `roomName` and `roomNumber` are the name and the number
(`chatRoomNumber`) of the chat room of a message, taken when the message arrived: the room may be
gone later.
-}
type alias ChatLog =
    { time : Posix
    , shown : Bool
    , roomName : Maybe String
    , roomNumber : Maybe Int
    , entry : ChatEntry
    }


type ChatEntry
    = ChatEntryMessage ChatMessage
    | ChatEntryService ChatServiceMessage


{-| A chat message. `room` is the id of its chat room, or `Nothing` for the chat of the scene.
-}
type alias ChatMessage =
    { sender : String
    , phase : Maybe String
    , room : Maybe Int
    , message : String
    , canSend : Bool
    }


decodeChatMessage : Decoder ChatMessage
decodeChatMessage =
    JD.succeed ChatMessage
        |> required "sender" JD.string
        |> required "phase" (JD.nullable JD.string)
        |> optional "room" (JD.nullable JD.int) Nothing
        |> required "message" JD.string
        |> required "can-send" JD.bool


{-| The chats the user can read: the chat of the current scene and the chat rooms. The server
sends only the rooms the user can read.
-}
type alias ChatRooms =
    { scene : { canRead : Bool, canWrite : Bool }
    , rooms : List ChatRoom
    }


{-| A chat room. Its `name` is the key of its text `theme.chat.<name>`. `members` are the ids of
the users who write there: the members of the room and the game master who doesn't play.
-}
type alias ChatRoom =
    { id : Int
    , name : String
    , canWrite : Bool
    , members : List String
    }


decodeChatRooms : Decoder ChatRooms
decodeChatRooms =
    JD.succeed ChatRooms
        |> required "scene"
            (JD.succeed (\canRead canWrite -> { canRead = canRead, canWrite = canWrite })
                |> required "can-read" JD.bool
                |> required "can-write" JD.bool
            )
        |> required "rooms"
            (JD.succeed ChatRoom
                |> required "id" JD.int
                |> required "name" JD.string
                |> required "can-write" JD.bool
                |> required "members" (JD.list JD.string)
                |> JD.list
            )


{-| The number of a room among the rooms with the same name (1, 2, …, ordered by their id), or
`Nothing` while no other room has its name. The numbers tell the rooms of this user apart; other
users may know other rooms and see other numbers.
-}
chatRoomNumber : List ChatRoom -> ChatRoom -> Maybe Int
chatRoomNumber rooms room =
    let
        sameName : List ChatRoom
        sameName =
            List.filter (\other -> other.name == room.name) rooms
    in
    if List.length sameName > 1 then
        sameName
            |> List.filter (\other -> other.id < room.id)
            |> List.length
            |> (+) 1
            |> Just

    else
        Nothing


{-| Where a message goes: the chat of the scene or a chat room (with its id and name).
-}
type ChatTarget
    = ChatScene
    | ChatRoomTarget ChatRoom


{-| The chats the user can read.
-}
readableChats : ChatRooms -> List ChatTarget
readableChats chats =
    (if chats.scene.canRead then
        [ ChatScene ]

     else
        []
    )
        ++ List.map ChatRoomTarget chats.rooms


{-| The chat a message goes to: the chosen room (`Nothing` for the chat of the scene) while the
user can write there, otherwise the chat of the scene, otherwise the first room the user can
write in. `Nothing` when the user can write nowhere.
-}
selectChatTarget : ChatRooms -> Maybe (Maybe Int) -> Maybe ChatTarget
selectChatTarget chats chosen =
    let
        writable : List ChatTarget
        writable =
            writableChats chats

        isChosen : ChatTarget -> Bool
        isChosen target =
            case ( target, chosen ) of
                ( ChatScene, Just Nothing ) ->
                    True

                ( ChatRoomTarget room, Just (Just id) ) ->
                    room.id == id

                _ ->
                    False
    in
    case List.filter isChosen writable of
        target :: _ ->
            Just target

        [] ->
            if chats.scene.canWrite then
                Just ChatScene

            else
                List.head writable


{-| The chats the user can write in.
-}
writableChats : ChatRooms -> List ChatTarget
writableChats chats =
    (if chats.scene.canWrite then
        [ ChatScene ]

     else
        []
    )
        ++ (chats.rooms
                |> List.filter .canWrite
                |> List.map ChatRoomTarget
           )


type alias ChatServiceMessage =
    { key : String
    , epic : Bool
    , args : Dict String TextVariable
    }


decodeChatServiceMessage : Decoder ChatServiceMessage
decodeChatServiceMessage =
    JD.succeed ChatServiceMessage
        |> required "key" JD.string
        |> required "epic" JD.bool
        |> required "args" (JD.dict decodeTextVariable)


type TextVariable
    = TextVarPlain String
    | TextVarUser String
    | TextVarVoting String
    | TextVarPhase String
    | TextVarChat String (Maybe Int)
    | TextVarVotingOption String String (Dict String String)


decodeTextVariable : Decoder TextVariable
decodeTextVariable =
    JD.index 0 JD.string
        |> JD.andThen
            (\type_ ->
                case type_ of
                    "Plain" ->
                        JD.index 1 JD.string
                            |> JD.map TextVarPlain

                    "User" ->
                        JD.index 1 JD.string
                            |> JD.map TextVarUser

                    "Voting" ->
                        JD.index 1 JD.string
                            |> JD.map TextVarVoting

                    "Phase" ->
                        JD.index 1 JD.string
                            |> JD.map TextVarPhase

                    "VotingOption" ->
                        JD.dict JD.string
                            |> JD.index 3
                            |> JD.map3 TextVarVotingOption
                                (JD.index 2 <| JD.index 0 JD.string)
                                (JD.index 1 JD.string)

                    _ ->
                        "Unknown variable type "
                            ++ type_
                            |> JD.fail
            )


type alias SequenceInfo =
    { name : String
    , stepName : Maybe String
    , stepIndex : Int
    , stepMax : Int
    , target : Maybe String
    }


decodeSequenceInfo : Decoder SequenceInfo
decodeSequenceInfo =
    JD.succeed SequenceInfo
        |> required "name" JD.string
        |> required "step-name" (JD.nullable JD.string)
        |> required "step-index" JD.int
        |> required "step-max" JD.int
        |> Json.Decode.Pipeline.optional "target" (JD.maybe JD.string) Nothing
