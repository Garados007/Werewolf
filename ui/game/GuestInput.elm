module GuestInput exposing (Model, Msg(..), init, singleLang, singleLangBlock, update, view)

import Avatar
import Data exposing (UserInfo)
import Debounce
import Html exposing (Html, div)
import Html.Attributes as HA exposing (class)
import Html.Events as HE
import Language exposing (Language)
import Storage exposing (Storage)
import Triple


type alias Model =
    { name : String
    , email : String
    , debouncer : Debounce.Model String
    }


type Msg
    = SetName String
    | SetEmail String
    | Debounce (Debounce.Msg String)
    | DoContinue


init : Storage -> Model
init storage =
    { name =
        Storage.get .guestName storage
            |> Maybe.withDefault ""
    , email = ""
    , debouncer = Debounce.init 250 ""
    }


singleLangBlock : Language -> List String -> List (Html msg)
singleLangBlock lang =
    List.singleton
        << singleLang lang


singleLang : Language -> List String -> Html msg
singleLang lang =
    Html.text
        << Language.getTextOrPath lang


view : Avatar.AvatarStorage -> Model -> Language -> Html Msg
view avatar model lang =
    div [ class "guest-input-box" ]
        [ div [ class "input" ]
            [ singleLangBlock lang
                [ "init", "guest-input", "name" ]
                |> div [ class "name" ]
            , div [ class "value" ]
                [ Html.input
                    [ HA.type_ "text"
                    , HA.value model.name

                    -- server limit: name-max-length in config.ini
                    , HA.maxlength 32
                    , HE.onInput SetName
                    ]
                    []
                ]
            ]
        , div [ class "profile-image" ]
            [ Avatar.view avatar <|
                if model.email == "" then
                    model.name

                else
                    Debounce.settled model.debouncer
            ]
        , div [ class "input" ]
            [ singleLangBlock lang
                [ "init", "guest-input", "image-code" ]
                |> div [ class "name" ]
            , singleLangBlock lang
                [ "init", "guest-input", "image-hint" ]
                |> div [ class "hint" ]
            , div [ class "value" ]
                [ Html.input
                    [ HA.type_ "text"
                    , HA.value model.email
                    , HA.maxlength 100
                    , HE.onInput SetEmail
                    , HA.placeholder model.name
                    ]
                    []
                ]
            ]
        , div [ class "button" ]
            [ singleLangBlock lang
                [ "init", "guest-input", "continue" ]
                |> Html.button
                    [ HE.onClick DoContinue
                    , HA.disabled <| String.trim model.name == ""
                    ]
            ]
        ]


update : Avatar.AvatarStorage -> Msg -> Model -> ( Model, Cmd Msg, Maybe UserInfo )
update avatar msg model =
    case msg of
        SetName name ->
            if model.email == "" then
                Debounce.update
                    (Debounce.Change name)
                    model.debouncer
                    |> (\( new, cmd, _ ) ->
                            Triple.triple
                                { model
                                    | name = name
                                    , debouncer = new
                                }
                                (Cmd.map Debounce cmd)
                                Nothing
                       )

            else
                Triple.triple
                    { model | name = name }
                    Cmd.none
                    Nothing

        SetEmail email ->
            Debounce.update
                (Debounce.Change <|
                    if email == "" then
                        model.name

                    else
                        email
                )
                model.debouncer
                |> (\( new, cmd, _ ) ->
                        Triple.triple
                            { model
                                | email = email
                                , debouncer = new
                            }
                            (Cmd.map Debounce cmd)
                            Nothing
                   )

        Debounce sub ->
            Debounce.update sub model.debouncer
                |> (\( new, cmd, _ ) ->
                        Triple.triple
                            { model | debouncer = new }
                            (Cmd.batch
                                [ Cmd.map Debounce cmd
                                , Avatar.request avatar <| Debounce.settled new
                                ]
                            )
                            Nothing
                   )

        DoContinue ->
            if String.trim model.name == "" then
                Triple.triple model Cmd.none Nothing

            else
                Triple.triple
                    model
                    Cmd.none
                <|
                    Just <|
                        Data.UserInfo (String.trim model.name) <|
                            (++) "@" <|
                                if model.email == "" then
                                    model.name

                                else
                                    model.email
