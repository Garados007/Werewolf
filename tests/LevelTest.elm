module LevelTest exposing (suite)

import Expect
import Level exposing (LevelData)
import Test exposing (Test, describe, test)
import Time


at : Int -> Time.Posix
at =
    Time.millisToPosix


old : LevelData
old =
    { level = 1, xp = 50, maxXp = 100 }


{-| Animates from `old` to `new`, starting at time 0.
-}
animated : LevelData -> Level.Level
animated new =
    Level.init (at 0) old
        |> Level.updateData (at 0) new


suite : Test
suite =
    describe "Level"
        [ test "a new level is shown as it is" <|
            \() -> Level.init (at 0) old |> Level.getData (at 9999) |> Expect.equal old
        , test "a new level is not animating" <|
            \() -> Level.init (at 0) old |> Level.isAnimating |> Expect.equal False
        , test "an update starts the animation" <|
            \() -> animated { level = 2, xp = 30, maxXp = 120 } |> Level.isAnimating |> Expect.equal True
        , describe "getData while animating to the next level"
            [ test "first second: the xp bar of the old level fills up" <|
                \() ->
                    animated { level = 2, xp = 30, maxXp = 120 }
                        |> Level.getData (at 500)
                        |> Expect.equal { level = 1, xp = 75, maxXp = 100 }
            , test "second second: the xp of the new level grow" <|
                \() ->
                    animated { level = 2, xp = 30, maxXp = 120 }
                        |> Level.getData (at 1500)
                        |> Expect.equal { level = 2, xp = 15, maxXp = 120 }
            , test "the animation stops at the new data" <|
                \() ->
                    animated { level = 2, xp = 30, maxXp = 120 }
                        |> Level.getData (at 5000)
                        |> Expect.equal { level = 2, xp = 30, maxXp = 120 }
            ]
        , test "levels in between use 1000 xp" <|
            \() ->
                animated { level = 4, xp = 10, maxXp = 200 }
                    |> Level.getData (at 1500)
                    |> Expect.equal { level = 2, xp = 500, maxXp = 1000 }
        , test "xp within the same level" <|
            \() ->
                animated { level = 1, xp = 90, maxXp = 100 }
                    |> Level.getData (at 250)
                    |> Expect.equal { level = 1, xp = 60, maxXp = 100 }
        , test "an update during the animation continues from the shown value" <|
            \() ->
                animated { level = 2, xp = 30, maxXp = 120 }
                    |> Level.updateData (at 500) { level = 2, xp = 60, maxXp = 120 }
                    -- 500 ms after the second update: the bar continues from 75/100 of level 1
                    |> Level.getData (at 1000)
                    |> Expect.equal { level = 1, xp = 88, maxXp = 100 }
        ]
