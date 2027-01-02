module Language.Info exposing (LangModeInfo, LangThemeInfo, LanguageInfo, ThemeKey, ThemeRawKey, decodeLangThemeInfo, decodeLanguageInfo, defaultFaction, factionColors, firstTheme, getThemeName, spareCards, toThemeKey, toThemeRawKey)

import Dict exposing (Dict)
import Json.Decode as JD exposing (Decoder)
import Json.Decode.Pipeline exposing (optional, required)
import ModeSetting exposing (SettingInfo)


type alias ThemeKey =
    ( String, String, String )


type alias ThemeRawKey =
    ( String, String )


toThemeKey : ThemeRawKey -> String -> ThemeKey
toThemeKey ( k1, k2 ) k3 =
    ( k1, k2, k3 )


toThemeRawKey : ThemeKey -> ThemeRawKey
toThemeRawKey ( k1, k2, _ ) =
    ( k1, k2 )


type alias LanguageInfo =
    { languages : Dict String String
    , icons : Dict String String
    , modes : Dict String LangModeInfo
    }


firstTheme : LanguageInfo -> Maybe ThemeKey
firstTheme info =
    Dict.foldl
        (\k1 { themes } r1 ->
            case r1 of
                Just r1_ ->
                    Just r1_

                Nothing ->
                    Dict.foldl
                        (\k2 { title } r2 ->
                            case r2 of
                                Just r2_ ->
                                    Just r2_

                                Nothing ->
                                    Dict.foldl
                                        (\k3 _ ->
                                            Just
                                                << Maybe.withDefault
                                                    ( k1, k2, k3 )
                                        )
                                        Nothing
                                        title
                        )
                        Nothing
                        themes
        )
        Nothing
        info.modes


getThemeName : LanguageInfo -> ThemeKey -> Maybe String
getThemeName info ( impl, ui, lang ) =
    info.modes
        |> Dict.get impl
        |> Maybe.andThen (.themes >> Dict.get ui)
        |> Maybe.andThen (.title >> Dict.get lang)


decodeLanguageInfo : Decoder LanguageInfo
decodeLanguageInfo =
    JD.succeed LanguageInfo
        |> required "languages" (JD.dict JD.string)
        |> required "icons" (JD.dict JD.string)
        |> required "modes" (JD.dict decodeLangModeInfo)


type alias LangModeInfo =
    { title : Dict String String
    , themes : Dict String LangThemeInfo

    -- faction -> the characters whose default faction it is
    , factions : Dict String (List String)

    -- the settings the lobby chooses, in their order
    , settings : List SettingInfo

    -- role -> the number of its spare cards (only roles with spare cards)
    , spares : Dict String Int
    }


decodeLangModeInfo : JD.Decoder LangModeInfo
decodeLangModeInfo =
    JD.succeed LangModeInfo
        |> required "title" (JD.dict JD.string)
        |> required "themes" (JD.dict decodeLangThemeInfo)
        |> optional "factions" (JD.dict (JD.list JD.string)) Dict.empty
        |> optional "settings" (JD.list ModeSetting.decodeSettingInfo) []
        |> optional "spares" (JD.dict JD.int) Dict.empty


type alias LangThemeInfo =
    { title : Dict String String
    , default : Maybe String
    , enabled : Bool
    , ignoreCharacter : List String

    -- faction -> CSS color, in the order the factions are listed
    , factionColors : List ( String, String )
    }


decodeLangThemeInfo : JD.Decoder LangThemeInfo
decodeLangThemeInfo =
    JD.succeed LangThemeInfo
        |> required "title" (JD.dict JD.string)
        |> optional "default" (JD.nullable JD.string) Nothing
        |> optional "enabled" JD.bool True
        |> optional "ignore_character" (JD.list JD.string) []
        |> optional "faction_colors" (JD.keyValuePairs JD.string) []


{-| The faction colors of a theme in their order: its own colors, then the ones of its default
themes that it leaves out.
-}
factionColors : LanguageInfo -> ThemeRawKey -> List ( String, String )
factionColors info ( impl, ui ) =
    let
        themes : Dict String LangThemeInfo
        themes =
            Dict.get impl info.modes
                |> Maybe.map .themes
                |> Maybe.withDefault Dict.empty

        collect : List String -> String -> List ( String, String ) -> List ( String, String )
        collect visited name result =
            case Dict.get name themes of
                Just theme ->
                    let
                        added : List ( String, String )
                        added =
                            result
                                ++ List.filter
                                    (\( faction, _ ) -> not <| List.any (Tuple.first >> (==) faction) result)
                                    theme.factionColors
                    in
                    case theme.default of
                        Just next ->
                            if List.member next visited then
                                added

                            else
                                collect (next :: visited) next added

                        Nothing ->
                            added

                Nothing ->
                    result
    in
    collect [ ui ] ui []


{-| The default faction of a character in a mode, if the mode has factions.
-}
defaultFaction : LanguageInfo -> String -> String -> Maybe String
defaultFaction info impl character =
    Dict.get impl info.modes
        |> Maybe.map .factions
        |> Maybe.withDefault Dict.empty
        |> Dict.filter (\_ characters -> List.member character characters)
        |> Dict.keys
        |> List.head


{-| The number of spare cards the role configuration `config` (role -> count) of the mode `impl`
needs: the deal needs one card per player plus these.
-}
spareCards : LanguageInfo -> String -> Dict String Int -> Int
spareCards info impl config =
    let
        spares : Dict String Int
        spares =
            Dict.get impl info.modes
                |> Maybe.map .spares
                |> Maybe.withDefault Dict.empty
    in
    config
        |> Dict.foldl
            (\role count sum ->
                sum + count * (Dict.get role spares |> Maybe.withDefault 0)
            )
            0
