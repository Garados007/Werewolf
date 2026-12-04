module Views.ViewUserPreview exposing (view)

import Avatar
import Data exposing (UserInfo)
import Html exposing (Html, div, text)
import Html.Attributes as HA exposing (class)
import Html.Events as HE
import Language exposing (Language)


view : Language -> Avatar.AvatarStorage -> Bool -> UserInfo -> Html ()
view lang avatar guest user =
    div [ class "user-container" ]
        [ div
            [ class "user-frame"
            , class "me"
            ]
            [ div [ class "user-image-box" ]
                [ div [ class "user-image" ]
                    [ Avatar.viewOrImg avatar user.picture
                    , if guest then
                        Language.getTextOrPath lang
                            [ "user-stats", "guest" ]
                            |> text
                            |> List.singleton
                            |> div [ class "guest" ]

                      else
                        text ""
                    ]
                ]
            , div [ class "user-info-box" ]
                [ div [ class "user-name" ]
                    [ Html.span [] [ text user.username ] ]
                ]
            ]
        , Language.getTextOrPath lang
            [ "init", "reset-user" ]
            |> text
            |> List.singleton
            |> Html.button
                [ HE.onClick () ]
            |> List.singleton
            |> div [ class "reset-user" ]
        ]
