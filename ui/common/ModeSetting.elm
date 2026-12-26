module ModeSetting exposing
    ( SettingInfo
    , SettingType(..)
    , SettingValue(..)
    , decodeSettingInfo
    , decodeValue
    , encodeValue
    , normalize
    , parse
    , validate
    )

{-| The settings of a game mode: the descriptors from the language index (`SettingInfo`) and
the values the lobby chooses (`SettingValue`). The server checks every value again.
-}

import Json.Decode as JD exposing (Decoder)
import Json.Decode.Pipeline exposing (optional, required)
import Json.Encode as JE
import Regex


type SettingType
    = TypeBool
    | TypeInt
    | TypeString
    | TypeOption
    | TypeCharacter


{-| A value: an option setting has the id of the option as its string, a character setting
the user id of the chosen player (or `Nothing`).
-}
type SettingValue
    = SettingBool Bool
    | SettingInt Int
    | SettingString String
    | SettingCharacter (Maybe String)


type alias SettingInfo =
    { name : String
    , type_ : SettingType
    , default : Maybe SettingValue
    , min : Maybe Int
    , max : Maybe Int
    , patterns : List String
    , options : List String
    }


decodeType : Decoder SettingType
decodeType =
    JD.string
        |> JD.andThen
            (\name ->
                case name of
                    "bool" ->
                        JD.succeed TypeBool

                    "int" ->
                        JD.succeed TypeInt

                    "string" ->
                        JD.succeed TypeString

                    "option" ->
                        JD.succeed TypeOption

                    "character" ->
                        JD.succeed TypeCharacter

                    _ ->
                        JD.fail <| "unknown setting type " ++ name
            )


decodeSettingInfo : Decoder SettingInfo
decodeSettingInfo =
    JD.succeed SettingInfo
        |> required "name" JD.string
        |> required "type" decodeType
        |> optional "default" (JD.nullable decodeValue) Nothing
        |> optional "min" (JD.nullable JD.int) Nothing
        |> optional "max" (JD.nullable JD.int) Nothing
        |> optional "patterns" (JD.list JD.string) []
        |> optional "options" (JD.list JD.string) []


{-| A value without its descriptor: a string is a text, an option id or a user id; `null` is a
character setting without a player.
-}
decodeValue : Decoder SettingValue
decodeValue =
    JD.oneOf
        [ JD.map SettingBool JD.bool
        , JD.map SettingInt JD.int
        , JD.map SettingString JD.string
        , JD.null (SettingCharacter Nothing)
        ]


{-| A value with the type of its descriptor: the JSON of a chosen player is a string, so
`decodeValue` reads it as a text.
-}
normalize : SettingInfo -> SettingValue -> SettingValue
normalize info value =
    case ( info.type_, value ) of
        ( TypeCharacter, SettingString id ) ->
            SettingCharacter (Just id)

        _ ->
            value


{-| Reads the text of an input field (int and string settings) and checks it (see `validate`).
The error is a hint at the allowed values.
-}
parse : SettingInfo -> String -> Result String SettingValue
parse info input =
    let
        value : Maybe SettingValue
        value =
            case info.type_ of
                TypeInt ->
                    String.toInt (String.trim input)
                        |> Maybe.map SettingInt

                _ ->
                    Just (SettingString input)
    in
    case value of
        Just x ->
            case validate info x of
                Just problem ->
                    Err problem

                Nothing ->
                    Ok x

        Nothing ->
            Err <| rangeHint info


rangeHint : SettingInfo -> String
rangeHint info =
    case ( info.min, info.max ) of
        ( Just min, Just max ) ->
            String.fromInt min ++ " – " ++ String.fromInt max

        ( Just min, Nothing ) ->
            "≥ " ++ String.fromInt min

        ( Nothing, Just max ) ->
            "≤ " ++ String.fromInt max

        ( Nothing, Nothing ) ->
            "0, 1, 2, …"


encodeValue : SettingValue -> JE.Value
encodeValue value =
    case value of
        SettingBool x ->
            JE.bool x

        SettingInt x ->
            JE.int x

        SettingString x ->
            JE.string x

        SettingCharacter x ->
            Maybe.map JE.string x
                |> Maybe.withDefault JE.null


{-| The problem of a value before it is sent (`Nothing` if it fits): the range of an int, the
patterns of a string. The server checks the rest.
-}
validate : SettingInfo -> SettingValue -> Maybe String
validate info value =
    case value of
        SettingInt x ->
            if Maybe.map (\min -> x < min) info.min == Just True then
                Just <| "≥ " ++ String.fromInt (Maybe.withDefault 0 info.min)

            else if Maybe.map (\max -> x > max) info.max == Just True then
                Just <| "≤ " ++ String.fromInt (Maybe.withDefault 0 info.max)

            else
                Nothing

        SettingString x ->
            info.patterns
                |> List.filter
                    (\pattern ->
                        Regex.fromString pattern
                            |> Maybe.map (\regex -> not <| Regex.contains regex x)
                            |> Maybe.withDefault False
                    )
                |> List.head

        _ ->
            Nothing
