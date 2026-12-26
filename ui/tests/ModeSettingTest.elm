module ModeSettingTest exposing (suite)

import Dict
import Expect
import Json.Decode as JD
import Json.Encode as JE
import ModeSetting exposing (SettingInfo, SettingType(..), SettingValue(..))
import Test exposing (Test, describe, test)


info : SettingInfo
info =
    { name = "x"
    , type_ = TypeInt
    , default = Nothing
    , min = Nothing
    , max = Nothing
    , patterns = []
    , options = []
    }


suite : Test
suite =
    describe "ModeSetting"
        [ describe "decodeSettingInfo"
            [ test "an int setting with a range" <|
                \() ->
                    """{"name":"targets","type":"int","default":2,"min":1,"max":3}"""
                        |> JD.decodeString ModeSetting.decodeSettingInfo
                        |> Expect.equal
                            (Ok { info | name = "targets", default = Just (SettingInt 2), min = Just 1, max = Just 3 })
            , test "an option setting" <|
                \() ->
                    """{"name":"same","type":"option","default":"Together","options":["Together","Alone"]}"""
                        |> JD.decodeString ModeSetting.decodeSettingInfo
                        |> Result.map (\x -> ( x.type_, x.default, x.options ))
                        |> Expect.equal (Ok ( TypeOption, Just (SettingString "Together"), [ "Together", "Alone" ] ))
            , test "a character setting without a default" <|
                \() ->
                    """{"name":"p","type":"character","default":null}"""
                        |> JD.decodeString ModeSetting.decodeSettingInfo
                        |> Result.map (\x -> ( x.type_, x.default ))
                        |> Expect.equal (Ok ( TypeCharacter, Nothing ))
            , test "a string setting with patterns" <|
                \() ->
                    """{"name":"s","type":"string","default":"ab","patterns":["^a"]}"""
                        |> JD.decodeString ModeSetting.decodeSettingInfo
                        |> Result.map (\x -> ( x.type_, x.patterns ))
                        |> Expect.equal (Ok ( TypeString, [ "^a" ] ))
            , test "an unknown type fails" <|
                \() ->
                    """{"name":"s","type":"float"}"""
                        |> JD.decodeString ModeSetting.decodeSettingInfo
                        |> Result.toMaybe
                        |> Expect.equal Nothing
            ]
        , describe "values"
            [ test "decode every kind" <|
                \() ->
                    """[true,3,"a",null]"""
                        |> JD.decodeString (JD.list ModeSetting.decodeValue)
                        |> Expect.equal
                            (Ok [ SettingBool True, SettingInt 3, SettingString "a", SettingCharacter Nothing ])
            , test "encode round trip" <|
                \() ->
                    [ SettingBool False, SettingInt -4, SettingString "b", SettingCharacter Nothing ]
                        |> JE.list ModeSetting.encodeValue
                        |> JE.encode 0
                        |> Expect.equal """[false,-4,"b",null]"""
            , test "a chosen player is its user id" <|
                \() ->
                    SettingCharacter (Just "u1")
                        |> ModeSetting.encodeValue
                        |> JE.encode 0
                        |> Expect.equal "\"u1\""
            ]
        , describe "normalize"
            [ test "the id of a chosen player is a character value" <|
                \() ->
                    "{\"player\":\"u1\",\"name\":\"u1\"}"
                        |> JD.decodeString (JD.dict ModeSetting.decodeValue)
                        |> Result.map
                            (\values ->
                                ( Maybe.map (ModeSetting.normalize { info | type_ = TypeCharacter }) (Dict.get "player" values)
                                , Maybe.map (ModeSetting.normalize { info | type_ = TypeString }) (Dict.get "name" values)
                                )
                            )
                        |> Expect.equal (Ok ( Just (SettingCharacter (Just "u1")), Just (SettingString "u1") ))
            ]
        , describe "parse"
            [ test "an int field" <|
                \() ->
                    List.map (ModeSetting.parse { info | min = Just 1, max = Just 10 }) [ " 4 ", "11", "many" ]
                        |> Expect.equal [ Ok (SettingInt 4), Err "≤ 10", Err "1 – 10" ]
            , test "an int field without a range" <|
                \() ->
                    ModeSetting.parse info "x"
                        |> Expect.equal (Err "0, 1, 2, …")
            , test "a string field" <|
                \() ->
                    List.map (ModeSetting.parse { info | type_ = TypeString, patterns = [ "^a" ] }) [ "ab", "b" ]
                        |> Expect.equal [ Ok (SettingString "ab"), Err "^a" ]
            ]
        , describe "validate"
            [ test "an int in its range" <|
                \() ->
                    List.map (SettingInt >> ModeSetting.validate { info | min = Just 1, max = Just 3 }) [ 0, 1, 3, 4 ]
                        |> Expect.equal [ Just "≥ 1", Nothing, Nothing, Just "≤ 3" ]
            , test "a string matches all patterns" <|
                \() ->
                    List.map (SettingString >> ModeSetting.validate { info | type_ = TypeString, patterns = [ "^a", "b$" ] })
                        [ "ab", "xb", "ax" ]
                        |> Expect.equal [ Nothing, Just "^a", Just "b$" ]
            , test "other values pass" <|
                \() ->
                    ModeSetting.validate info (SettingBool True)
                        |> Expect.equal Nothing
            ]
        ]
