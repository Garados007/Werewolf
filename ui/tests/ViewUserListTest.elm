module ViewUserListTest exposing (suite)

import Data
import Expect
import Fixtures
import Json.Decode as JD
import Test exposing (Test, describe, test)
import Views.ViewUserList exposing (seatOrder)


{-| The ids of the lobby fixture in the order of the user list, with the seats replaced.
-}
orderWith : String -> Result JD.Error (List String)
orderWith seats =
    Fixtures.sendGameDataLobby
        |> String.replace
            "\"seats\": [ \"6b11f72dba3ba947edfb2271\", \"6b11f72dba3ba947edfb2272\" ]"
            ("\"seats\": " ++ seats)
        |> JD.decodeString Data.decodeGameGlobalState
        |> Result.map (.game >> seatOrder >> List.map Tuple.first)


suite : Test
suite =
    describe "ViewUserList.seatOrder"
        [ test "the list follows the seats" <|
            \() ->
                orderWith "[ \"6b11f72dba3ba947edfb2272\", \"6b11f72dba3ba947edfb2271\" ]"
                    |> Expect.equal (Ok [ "6b11f72dba3ba947edfb2272", "6b11f72dba3ba947edfb2271" ])
        , test "users without a seat come after the seats" <|
            \() ->
                orderWith "[ \"6b11f72dba3ba947edfb2272\" ]"
                    |> Expect.equal (Ok [ "6b11f72dba3ba947edfb2272", "6b11f72dba3ba947edfb2271" ])
        , test "seats of users who left are skipped" <|
            \() ->
                orderWith "[ \"6b11f72dba3ba947edfb2279\", \"6b11f72dba3ba947edfb2271\", \"6b11f72dba3ba947edfb2272\" ]"
                    |> Expect.equal (Ok [ "6b11f72dba3ba947edfb2271", "6b11f72dba3ba947edfb2272" ])
        ]
