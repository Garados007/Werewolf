module Views.ViewRoleInfo exposing (view)

import Html exposing (Html, div, text)
import Html.Attributes exposing (class)
import Language exposing (Language)


view : Language -> String -> Html Never
view lang roleKey =
    Language.getTextOrPath lang
        [ "theme", "character", roleKey, "info" ]
        |> String.lines
        |> List.map
            (Html.p [] << List.singleton << text)
        |> div [ class "role-info" ]
