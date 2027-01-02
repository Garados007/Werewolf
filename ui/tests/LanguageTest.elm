module LanguageTest exposing (suite)

import Dict
import Expect
import Json.Decode as JD
import Language exposing (Language(..))
import Language.Config as Config
import Language.Info as Info
import Network exposing (NetworkRequest(..))
import Test exposing (Test, describe, test)


{-| A small language tree:

    { "title": "Werewolf", "greet": "Hello {name} from {town}", "menu": { "open": "Open" } }

-}
english : Language
english =
    Dict.fromList
        [ ( "title", LanguageText "Werewolf" )
        , ( "greet", LanguageText "Hello {name} from {town}" )
        , ( "menu", LanguageNode <| Dict.singleton "open" (LanguageText "Open") )
        ]
        |> LanguageNode


german : Language
german =
    LanguageNode <| Dict.singleton "title" (LanguageText "Werwolf")


info : Info.LanguageInfo
info =
    { languages = Dict.fromList [ ( "de", "Deutsch" ), ( "en", "English" ) ]
    , icons = Dict.empty
    , modes =
        Dict.fromList
            [ ( "ModeA"
              , { title = Dict.singleton "en" "Mode A"
                , themes =
                    Dict.fromList
                        [ ( "dark", { title = Dict.fromList [ ( "de", "Dunkel" ), ( "en", "Dark" ) ], default = Nothing, enabled = True, ignoreCharacter = [], factionColors = [] } )
                        , ( "light", { title = Dict.singleton "en" "Light", default = Nothing, enabled = True, ignoreCharacter = [], factionColors = [] } )
                        ]
                , factions = Dict.empty
                , settings = []
                , spares = Dict.empty
                }
              )
            , ( "ModeB"
              , { title = Dict.empty
                , themes = Dict.singleton "default" { title = Dict.singleton "en" "Default", default = Nothing, enabled = True, ignoreCharacter = [], factionColors = [] }
                , factions = Dict.empty
                , settings = []
                , spares = Dict.empty
                }
              )
            ]
    }


suite : Test
suite =
    describe "Language system"
        [ languageTests
        , infoTests
        , configTests
        ]


languageTests : Test
languageTests =
    describe "Language"
        [ describe "getText"
            [ test "leaf" <|
                \() -> Language.getText english [ "title" ] |> Expect.equal (Just "Werewolf")
            , test "nested" <|
                \() -> Language.getText english [ "menu", "open" ] |> Expect.equal (Just "Open")
            , test "path ends at a node" <|
                \() -> Language.getText english [ "menu" ] |> Expect.equal Nothing
            , test "path goes through a leaf" <|
                \() -> Language.getText english [ "title", "x" ] |> Expect.equal Nothing
            , test "missing key" <|
                \() -> Language.getText english [ "nope" ] |> Expect.equal Nothing
            , test "unknown language" <|
                \() -> Language.getText Language.empty [ "title" ] |> Expect.equal Nothing
            , test "alternate prefers the first language" <|
                \() ->
                    Language.getText (Language.alternate german english) [ "title" ]
                        |> Expect.equal (Just "Werwolf")
            , test "alternate falls back to the second language" <|
                \() ->
                    Language.getText (Language.alternate german english) [ "menu", "open" ]
                        |> Expect.equal (Just "Open")
            ]
        , describe "getTextFormat"
            [ test "replaces every variable" <|
                \() ->
                    Language.getTextFormat english [ "greet" ] (Dict.fromList [ ( "name", "Ann" ), ( "town", "Hollow" ) ])
                        |> Expect.equal (Just "Hello Ann from Hollow")
            , test "keeps unknown variables" <|
                \() ->
                    Language.getTextFormat english [ "greet" ] (Dict.singleton "name" "Ann")
                        |> Expect.equal (Just "Hello Ann from {town}")
            , test "missing text" <|
                \() ->
                    Language.getTextFormat english [ "nope" ] Dict.empty
                        |> Expect.equal Nothing
            ]
        , describe "...OrPath"
            [ test "getTextOrPath with text" <|
                \() -> Language.getTextOrPath english [ "title" ] |> Expect.equal "Werewolf"
            , test "getTextOrPath shows the path" <|
                \() -> Language.getTextOrPath english [ "a", "b" ] |> Expect.equal "a.b"
            , test "getTextFormatOrPath with text" <|
                \() ->
                    Language.getTextFormatOrPath english [ "greet" ] (Dict.fromList [ ( "name", "A" ), ( "town", "B" ) ])
                        |> Expect.equal "Hello A from B"
            , test "getTextFormatOrPath shows path and variables" <|
                \() ->
                    Language.getTextFormatOrPath english [ "a", "b" ] (Dict.fromList [ ( "x", "1" ), ( "y", "2" ) ])
                        |> Expect.equal "a.b(x: 1, y: 2)"
            ]
        , describe "getLanguage"
            [ test "found" <|
                \() ->
                    Language.getLanguage (Dict.singleton "en" english) (Just "en")
                        |> Expect.equal english
            , test "missing key" <|
                \() ->
                    Language.getLanguage (Dict.singleton "en" english) (Just "de")
                        |> Expect.equal LanguageUnknown
            , test "no key" <|
                \() ->
                    Language.getLanguage (Dict.singleton "en" english) Nothing
                        |> Expect.equal LanguageUnknown
            ]
        , describe "decodeLanguage"
            [ test "nested object" <|
                \() ->
                    JD.decodeString Language.decodeLanguage
                        """{"title":"Werewolf","greet":"Hello {name} from {town}","menu":{"open":"Open"}}"""
                        |> Expect.equal (Ok english)
            , test "other values become unknown" <|
                \() ->
                    JD.decodeString Language.decodeLanguage """{"count":3,"list":["a"]}"""
                        |> Expect.equal
                            (Ok <| LanguageNode <| Dict.fromList [ ( "count", LanguageUnknown ), ( "list", LanguageUnknown ) ])
            ]
        ]


infoTests : Test
infoTests =
    describe "Language.Info"
        [ test "toThemeKey and toThemeRawKey" <|
            \() ->
                Info.toThemeKey ( "ModeA", "dark" ) "de"
                    |> Expect.all
                        [ Expect.equal ( "ModeA", "dark", "de" )
                        , Info.toThemeRawKey >> Expect.equal ( "ModeA", "dark" )
                        ]
        , test "firstTheme: first mode, theme and language in key order" <|
            \() -> Info.firstTheme info |> Expect.equal (Just ( "ModeA", "dark", "de" ))
        , test "firstTheme skips modes without theme titles" <|
            \() ->
                Info.firstTheme
                    { info
                        | modes =
                            Dict.fromList
                                [ ( "A", { title = Dict.empty, themes = Dict.singleton "t" { title = Dict.empty, default = Nothing, enabled = True, ignoreCharacter = [], factionColors = [] }, factions = Dict.empty, settings = [], spares = Dict.empty } )
                                , ( "B", { title = Dict.empty, themes = Dict.singleton "u" { title = Dict.singleton "en" "U", default = Nothing, enabled = True, ignoreCharacter = [], factionColors = [] }, factions = Dict.empty, settings = [], spares = Dict.empty } )
                                ]
                    }
                    |> Expect.equal (Just ( "B", "u", "en" ))
        , test "firstTheme without modes" <|
            \() -> Info.firstTheme { info | modes = Dict.empty } |> Expect.equal Nothing
        , test "getThemeName" <|
            \() -> Info.getThemeName info ( "ModeA", "dark", "en" ) |> Expect.equal (Just "Dark")
        , test "getThemeName for a missing language" <|
            \() -> Info.getThemeName info ( "ModeA", "light", "de" ) |> Expect.equal Nothing
        , test "decodeLanguageInfo reads the settings of a mode" <|
            \() ->
                JD.decodeString Info.decodeLanguageInfo
                    """{"languages":{},"icons":{},"modes":{"M":{"title":{},"themes":{},"settings":[{"name":"on","type":"bool","default":true}]}}}"""
                    |> Result.map (.modes >> Dict.get "M" >> Maybe.map (.settings >> List.map .name))
                    |> Expect.equal (Ok <| Just [ "on" ])
        , test "decodeLanguageInfo with defaults" <|
            \() ->
                JD.decodeString Info.decodeLanguageInfo
                    """{"languages":{"de":"Deutsch"},"icons":{"de":"de.svg"},"modes":{"M":{"title":{"de":"M"},"themes":{"t":{"title":{"de":"T"}}}}}}"""
                    |> Result.map (.modes >> Dict.get "M" >> Maybe.andThen (.themes >> Dict.get "t"))
                    |> Expect.equal
                        (Ok <| Just { title = Dict.singleton "de" "T", default = Nothing, enabled = True, ignoreCharacter = [], factionColors = [] })
        , test "decodeLanguageInfo with all theme fields" <|
            \() ->
                JD.decodeString Info.decodeLangThemeInfo
                    """{"title":{},"default":"de","enabled":false,"ignore_character":["Amor"],"faction_colors":{"Wolves":"#b3261e","Village":"#3d8b37"}}"""
                    |> Expect.equal
                        (Ok
                            { title = Dict.empty
                            , default = Just "de"
                            , enabled = False
                            , ignoreCharacter = [ "Amor" ]
                            , factionColors = [ ( "Wolves", "#b3261e" ), ( "Village", "#3d8b37" ) ]
                            }
                        )
        , test "factionColors takes the missing colors from the default theme, in order" <|
            \() ->
                JD.decodeString Info.decodeLanguageInfo factionInfo
                    |> Result.map (\x -> Info.factionColors x ( "M", "dark" ))
                    |> Expect.equal (Ok [ ( "Wolves", "#000000" ), ( "Village", "#00ff00" ), ( "Flutist", "#0000ff" ) ])
        , test "factionColors stops at a circle of default themes" <|
            \() ->
                JD.decodeString Info.decodeLanguageInfo factionInfo
                    |> Result.map (\x -> Info.factionColors x ( "M", "loop" ))
                    |> Expect.equal (Ok [ ( "Village", "#111111" ) ])
        , test "defaultFaction finds the faction of a character" <|
            \() ->
                JD.decodeString Info.decodeLanguageInfo factionInfo
                    |> Result.map (\x -> ( Info.defaultFaction x "M" "Werewolf", Info.defaultFaction x "M" "Unknown" ))
                    |> Expect.equal (Ok ( Just "Wolves", Nothing ))
        , test "spareCards counts the spare cards of each configured role" <|
            \() ->
                JD.decodeString Info.decodeLanguageInfo factionInfo
                    |> Result.map
                        (\x ->
                            ( Info.spareCards x "M" (Dict.fromList [ ( "Thief", 2 ), ( "Villager", 5 ), ( "Werewolf", 1 ) ])
                            , Info.spareCards x "Other" (Dict.singleton "Thief" 1)
                            )
                        )
                    |> Expect.equal (Ok ( 4, 0 ))
        ]


factionInfo : String
factionInfo =
    """{"languages":{},"icons":{},"modes":{"M":{"title":{},"factions":{"Village":["Villager","Hunter"],"Wolves":["Werewolf"]},"spares":{"Thief":2},"themes":{
        "default":{"title":{},"faction_colors":{"Village":"#00ff00","Wolves":"#ff0000","Flutist":"#0000ff"}},
        "dark":{"title":{},"default":"default","faction_colors":{"Wolves":"#000000"}},
        "loop":{"title":{},"default":"loop","faction_colors":{"Village":"#111111"}}}}}}"""


configTests : Test
configTests =
    let
        base : Config.LangConfig
        base =
            Config.init "en"
                |> Config.setRoot "en" english
                |> Config.setRoot "de" german
    in
    describe "Language.Config"
        [ test "init" <|
            \() ->
                Config.unwrap (Config.init "de")
                    |> (\c -> ( c.lang, Dict.isEmpty c.root, Dict.isEmpty c.themes ))
                    |> Expect.equal ( "de", True, True )
        , test "wrap and unwrap" <|
            \() ->
                Config.unwrap (Config.wrap <| Config.unwrap base)
                    |> .root
                    |> Expect.equal (Config.unwrap base).root
        , test "getRootLang" <|
            \() -> Config.getRootLang base |> Expect.equal english
        , test "getRootLang without root language" <|
            \() -> Config.getRootLang (Config.init "fr") |> Expect.equal LanguageUnknown
        , test "getLang: theme text first, then root text" <|
            \() ->
                Config.getLang
                    (Config.setTheme ( "ModeA", "dark", "en" ) german base)
                    (Just ( "ModeA", "dark" ))
                    |> (\lang -> ( Language.getText lang [ "title" ], Language.getText lang [ "menu", "open" ] ))
                    |> Expect.equal ( Just "Werwolf", Just "Open" )
        , test "getLang without theme" <|
            \() ->
                Language.getText (Config.getLang base Nothing) [ "title" ]
                    |> Expect.equal (Just "Werewolf")
        , test "setCurrent to the same language requests nothing" <|
            \() ->
                Config.setCurrent "en" (Just ( "ModeA", "dark" )) base
                    |> Tuple.second
                    |> Expect.equal []
        , test "setCurrent requests missing root and theme texts" <|
            \() ->
                Config.setCurrent "fr" (Just ( "ModeA", "dark" )) base
                    |> Tuple.mapFirst (Config.unwrap >> .lang)
                    |> Expect.equal ( "fr", [ GetRootLang "fr", GetLang ( "ModeA", "dark", "fr" ) ] )
        , test "setCurrent requests nothing that is loaded" <|
            \() ->
                Config.setCurrent "de" (Just ( "ModeA", "dark" )) (Config.setTheme ( "ModeA", "dark", "de" ) german base)
                    |> Tuple.second
                    |> Expect.equal []
        , test "verifyHasTheme" <|
            \() ->
                ( Config.verifyHasTheme ( "ModeA", "dark" ) base
                , Config.verifyHasTheme ( "ModeA", "dark" ) (Config.setTheme ( "ModeA", "dark", "en" ) german base)
                )
                    |> Expect.equal ( [ GetLang ( "ModeA", "dark", "en" ) ], [] )
        , test "setInfo" <|
            \() ->
                Config.setInfo info base
                    |> Config.unwrap
                    |> .info
                    |> .languages
                    |> Expect.equal info.languages
        ]
