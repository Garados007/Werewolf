module StorageTest exposing (suite)

import Expect
import Json.Encode as JE
import LocalStorage
import Storage exposing (Key(..))
import Test exposing (Test, describe, test)


empty : Storage.Storage
empty =
    Tuple.first Storage.init


suite : Test
suite =
    describe "Storage"
        [ test "init has no values" <|
            \() ->
                ( Storage.get .guestName empty, Storage.get .streamerMode empty )
                    |> Expect.equal ( Nothing, Nothing )
        , test "set changes the value" <|
            \() ->
                Storage.set (\d -> { d | guestName = Just "Ann" }) empty
                    |> Tuple.first
                    |> Storage.get .guestName
                    |> Expect.equal (Just "Ann")
        , describe "update from local storage"
            [ test "guest name" <|
                \() ->
                    Storage.update (LocalStorage.Item "guestName" <| JE.string "Ann") empty
                        |> Tuple.mapFirst (Storage.get .guestName)
                        |> Expect.equal ( Just "Ann", Just StorageGuestName )
            , test "streamer mode" <|
                \() ->
                    Storage.update (LocalStorage.Item "streamerMode" <| JE.bool True) empty
                        |> Tuple.mapFirst (Storage.get .streamerMode)
                        |> Expect.equal ( Just True, Just StorageStreamerMode )
            , test "null clears the value" <|
                \() ->
                    Storage.set (\d -> { d | guestName = Just "Ann" }) empty
                        |> Tuple.first
                        |> Storage.update (LocalStorage.Item "guestName" JE.null)
                        |> Tuple.mapFirst (Storage.get .guestName)
                        |> Expect.equal ( Nothing, Just StorageGuestName )
            , test "a value of the wrong type is ignored" <|
                \() ->
                    Storage.update (LocalStorage.Item "streamerMode" <| JE.string "yes") empty
                        |> Expect.equal ( empty, Nothing )
            , test "unknown keys are ignored" <|
                \() ->
                    Storage.update (LocalStorage.Item "other" <| JE.string "x") empty
                        |> Expect.equal ( empty, Nothing )
            , test "other responses are ignored" <|
                \() ->
                    Storage.update (LocalStorage.ItemNotFound "guestName") empty
                        |> Expect.equal ( empty, Nothing )
            ]
        ]
