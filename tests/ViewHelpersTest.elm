module ViewHelpersTest exposing (suite)

{-| The logic in view modules: text rendering of the layout, the theme editor's change
detection, the role counter of the room editor and the lobby path cleanup. The views
themselves are not tested.
-}

import Dict
import Expect
import Html
import Language exposing (Language(..))
import LobbyInput
import Network
import Test exposing (Test, describe, test)
import Views.ViewLayout as Layout exposing (LayoutText(..))
import Views.ViewRoomEditor as RoomEditor
import Views.ViewThemeEditor as ThemeEditor


language : Language
language =
    LanguageNode <|
        Dict.fromList
            [ ( "title", LanguageText "Werewolf" )
            , ( "greet", LanguageText "Hi {name}" )
            ]


editor : ThemeEditor.Model
editor =
    ThemeEditor.init { theme = "#333333", background = "" }


suite : Test
suite =
    describe "view helpers"
        [ describe "ViewLayout"
            [ test "render static text" <|
                \() -> Layout.render language (StaticLayoutText "fixed") |> Expect.equal "fixed"
            , test "render language text" <|
                \() -> Layout.render language (LangLayoutText [ "title" ]) |> Expect.equal "Werewolf"
            , test "render missing language text shows the path" <|
                \() -> Layout.render language (LangLayoutText [ "a", "b" ]) |> Expect.equal "a.b"
            , test "render formatted text" <|
                \() ->
                    Layout.render language (LangOptLayoutText [ "greet" ] <| Dict.singleton "name" "Ann")
                        |> Expect.equal "Hi Ann"
            , test "mapButton maps the action and keeps the rest" <|
                \() ->
                    Layout.mapButton String.fromInt
                        { action = 1, img = Layout.LayoutImageSrc "x.svg", hint = StaticLayoutText "h", class = [ "c" ] }
                        |> (\b -> ( b.action, b.hint, b.class ))
                        |> Expect.equal ( "1", StaticLayoutText "h", [ "c" ] )
            , test "mapBanner maps the close message" <|
                \() ->
                    Layout.mapBanner String.fromInt { closeable = Just 2, content = Html.text "" }
                        |> .closeable
                        |> Expect.equal (Just "2")
            ]
        , describe "ViewThemeEditor"
            [ test "a new background url is sent" <|
                \() ->
                    ThemeEditor.update (ThemeEditor.UpdateBgUrl "/bg.png") editor
                        |> Tuple.mapFirst .config
                        |> Expect.equal
                            ( { theme = "#333333", background = "/bg.png" }
                            , [ ThemeEditor.Send { newTheme = Nothing, newBackground = Just "/bg.png" } ]
                            )
            , test "the same background url sends nothing" <|
                \() ->
                    ThemeEditor.update (ThemeEditor.UpdateBgUrl "") editor
                        |> Tuple.second
                        |> Expect.equal []
            , test "events are passed on" <|
                \() ->
                    ThemeEditor.update (ThemeEditor.DoEvent ThemeEditor.Return) editor
                        |> Tuple.second
                        |> Expect.equal [ ThemeEditor.Return ]
            , test "getChanges with theme and background" <|
                \() ->
                    ThemeEditor.getChanges editor (ThemeEditor.init { theme = "#ffffff", background = "/x" })
                        |> Expect.equal [ ThemeEditor.Send { newTheme = Just "#ffffff", newBackground = Just "/x" } ]
            , test "getChanges without change" <|
                \() -> ThemeEditor.getChanges editor editor |> Expect.equal []
            ]
        , describe "ViewRoomEditor.handleNewRoleCount"
            [ test "sets a count" <|
                \() ->
                    RoomEditor.handleNewRoleCount (Dict.singleton "Villager" 2) "Werewolf" (Just 1)
                        |> Expect.equal (expectBuffer <| Dict.fromList [ ( "Villager", 2 ), ( "Werewolf", 1 ) ])
            , test "0 removes the role" <|
                \() ->
                    RoomEditor.handleNewRoleCount (Dict.fromList [ ( "Villager", 2 ), ( "Werewolf", 1 ) ]) "Werewolf" (Just 0)
                        |> Expect.equal (expectBuffer <| Dict.singleton "Villager" 2)
            , test "no number does nothing" <|
                \() ->
                    RoomEditor.handleNewRoleCount Dict.empty "Werewolf" Nothing
                        |> Expect.equal RoomEditor.Noop
            ]
        , describe "LobbyInput.fixPath"
            [ test "removes trailing slashes" <|
                \() ->
                    List.map LobbyInput.fixPath [ "https://w.example///", "https://w.example", "/" ]
                        |> Expect.equal [ "https://w.example", "https://w.example", "" ]
            ]
        ]


expectBuffer : Dict.Dict String Int -> RoomEditor.Msg
expectBuffer config =
    let
        empty : Network.EditGameConfig
        empty =
            Network.editGameConfig
    in
    RoomEditor.SetBuffer config { empty | newConfig = Just config }
