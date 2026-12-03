module Html.Tools exposing (onNotShiftEnter)

import Html
import Html.Events as HE
import Json.Decode as JD


onNotShiftEnter : msg -> Html.Attribute msg
onNotShiftEnter event =
    HE.custom "keydown" <|
        JD.andThen
            (\( code, shift ) ->
                if code == 13 && not shift then
                    JD.succeed
                        { message = event
                        , stopPropagation = True
                        , preventDefault = True
                        }

                else
                    JD.fail "shift+enter"
            )
        <|
            JD.map2
                Tuple.pair
                HE.keyCode
            <|
                JD.field "shiftKey" JD.bool
