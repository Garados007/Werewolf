module StylesTest exposing (suite)

import Expect
import Styles
import Test exposing (Test, describe, test)
import Time


at : Int -> Time.Posix
at =
    Time.millisToPosix


dark : { theme : String, background : String }
dark =
    { theme = "#000000", background = "" }


light : { theme : String, background : String }
light =
    { theme = "#ffffff", background = "/bg.png" }


suite : Test
suite =
    describe "Styles"
        [ test "init is not animating" <|
            \() -> Styles.init |> Styles.isAnimating (at 0) |> Expect.equal False
        , test "the first config is taken without animation" <|
            \() ->
                Styles.pushState (at 1000) Styles.init dark
                    |> Expect.all
                        [ .oldConfig >> Expect.equal dark
                        , .newConfig >> Expect.equal dark
                        , .hasOld >> Expect.equal True
                        , Styles.isAnimating (at 1000) >> Expect.equal False
                        ]
        , test "a new config animates from the previous one" <|
            \() ->
                Styles.pushState (at 1000) Styles.init dark
                    |> (\s -> Styles.pushState (at 2000) s light)
                    |> Expect.all
                        [ .oldConfig >> Expect.equal dark
                        , .newConfig >> Expect.equal light
                        , .lastChange >> Expect.equal (at 2000)
                        , Styles.isAnimating (at 3000) >> Expect.equal True
                        , Styles.isAnimating (at 7000) >> Expect.equal False
                        ]
        , test "the same config again changes nothing" <|
            \() ->
                let
                    styles : Styles.Styles
                    styles =
                        Styles.pushState (at 1000) Styles.init dark
                            |> (\s -> Styles.pushState (at 2000) s light)
                in
                Styles.pushState (at 2500) styles light
                    |> Expect.equal styles
        ]
