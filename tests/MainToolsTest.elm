module MainToolsTest exposing (suite)

import Expect
import Main.Tools as Tools
import Test exposing (Test, describe, test)
import Url exposing (Url)
import Url.Parser
import Url.Parser.Query


{-| Parse a test URL; an invalid one becomes `https://invalid/`, which no test expects. -}
url : String -> Url
url text =
    Url.fromString text
        |> Maybe.withDefault
            { protocol = Url.Https, host = "invalid", port_ = Nothing, path = "/", query = Nothing, fragment = Nothing }


{-| Navigation options without a browser key. -}
nav : String -> Tools.NavOptsWith ()
nav text =
    Tools.parseNavOpts (url text) ()


boolParam : String -> Bool
boolParam value =
    Url.Parser.parse (Url.Parser.query <| Tools.queryBool "x")
        (url <| "https://w.example?x=" ++ value)
        |> Maybe.withDefault False


suite : Test
suite =
    describe "Main.Tools"
        [ describe "parseNavOpts"
            [ test "defaults" <|
                \() ->
                    nav "https://w.example/game/1"
                        |> (\n -> ( ( n.dev, n.fail ), n.lang, n.langFallback ))
                        |> Expect.equal ( ( False, False ), "en", Nothing )
            , test "reads every option" <|
                \() ->
                    nav "https://w.example/?dev=1&fail=true&lang=de&lang-fallback-for=fr"
                        |> (\n -> ( ( n.dev, n.fail ), n.lang, n.langFallback ))
                        |> Expect.equal ( ( True, True ), "de", Just "fr" )
            , test "keeps the path and normalizes the query" <|
                \() ->
                    nav "https://w.example/game/1?lang=de&other=x&dev=1"
                        |> .url
                        |> Url.toString
                        |> Expect.equal "https://w.example/game/1?dev=true&lang=de"
            ]
        , describe "queryBool"
            [ test "true values" <|
                \() -> List.map boolParam [ "true", "1" ] |> Expect.equal [ True, True ]
            , test "false and unknown values" <|
                \() -> List.map boolParam [ "false", "0", "yes", "" ] |> Expect.equal [ False, False, False, False ]
            ]
        , describe "navQuery"
            [ test "only lang by default" <|
                \() -> Tools.navQuery (nav "https://w.example/") |> Expect.equal "lang=en"
            , test "all options, encoded" <|
                \() ->
                    Tools.navQuery (nav "https://w.example/?dev=1&fail=1&lang=d%20e&lang-fallback-for=x")
                        |> Expect.equal "dev=true&fail=true&lang=d%20e&lang-fallback-for=x"
            ]
        , test "redirectUri goes to the root with the options" <|
            \() ->
                Tools.redirectUri (nav "https://w.example/game/1?dev=1&code=abc")
                    |> Url.toString
                    |> Expect.equal "https://w.example/?dev=true&lang=en"
        , test "navFail sets the flag" <|
            \() ->
                nav "https://w.example/"
                    |> Tools.navFail True
                    |> Tools.navQuery
                    |> Expect.equal "fail=true&lang=en"
        , test "formEncode" <|
            \() ->
                Tools.formEncode [ ( "a b", "c&d=e" ), ( "x", "" ) ]
                    |> Expect.equal "a%20b=c%26d%3De&x="
        , test "queryBool is a query parser" <|
            \() ->
                Url.Parser.Query.map not (Tools.queryBool "x")
                    |> (\p -> Url.Parser.parse (Url.Parser.query p) (url "https://w.example?x=1"))
                    |> Expect.equal (Just False)
        ]
