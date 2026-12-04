module Network.NetworkManager exposing (CloseEvent, ConnectionTarget, DisruptionInfo, Msg(..), NetworkManager(..), canReconnect, connect, decodeCloseEvent, exit, hasError, new, receive, reconnected, socketAddress, subscriptions, update)

import Json.Decode as JD
import Network
import Ports
import Task
import Time exposing (Posix)
import WebSocket


type NetworkManager
    = Unconnected
    | Connected ConnectionTarget
    | DisruptedConnected ConnectionTarget DisruptionInfo


type alias ConnectionTarget =
    { api : String
    , token : String
    }



-- The JS middleware (content/js/websocket.js) is the only reconnect layer. It
-- reports every close; this module only tracks the state for the UI.


type alias DisruptionInfo =
    { close : Network.SocketClose

    -- the middleware gave up and won't reconnect
    , final : Bool

    -- milliseconds from `latest` until the next reconnect attempt
    , retryIn : Maybe Int

    -- time of the first close of this disruption
    , time : Maybe Posix

    -- time of the latest close
    , latest : Maybe Posix
    }


type alias CloseEvent =
    { close : Network.SocketClose
    , final : Bool
    , retryIn : Maybe Int
    }


type Msg
    = WsClosed (Result JD.Error CloseEvent)
    | GotTime Posix


hasError : NetworkManager -> Bool
hasError network =
    case network of
        DisruptedConnected _ _ ->
            True

        _ ->
            False


new : NetworkManager
new =
    Unconnected


connect : String -> String -> ( NetworkManager, Cmd msg )
connect api token =
    ( Connected { api = api, token = token }
    , WebSocket.Connect
        { name = "wss"
        , address = socketAddress api token
        , protocol = ""
        }
        |> WebSocket.send Ports.sendSocketCommand
    )


{-| The websocket URL of the game server `api` for the user `token`. An `http(s)` API URL
becomes `ws(s)`; a bare host name gets `wss://`.
-}
socketAddress : String -> String -> String
socketAddress api token =
    if String.startsWith "http" api then
        "ws"
            ++ String.dropLeft 4 api
            ++ "/ws/"
            ++ token

    else
        "wss://" ++ api ++ "/ws/" ++ token


receive : (Result JD.Error WebSocket.WebSocketMsg -> msg) -> Sub msg
receive tagger =
    WebSocket.receive tagger
        |> Ports.receiveSocketMsg


exit : ( NetworkManager, Cmd msg )
exit =
    ( Unconnected
    , WebSocket.Close
        { name = "wss" }
        |> WebSocket.send Ports.sendSocketCommand
    )



-- Call this for every received message: the server sends the game state after
-- each connect, so a message means the connection works again.


reconnected : NetworkManager -> NetworkManager
reconnected manager =
    case manager of
        DisruptedConnected info _ ->
            Connected info

        _ ->
            manager


update : Msg -> NetworkManager -> ( NetworkManager, Cmd Msg )
update msg manager =
    case ( msg, manager ) of
        ( _, Unconnected ) ->
            ( manager, Cmd.none )

        ( WsClosed (Err _), _ ) ->
            ( manager, Cmd.none )

        ( WsClosed (Ok event), Connected info ) ->
            ( DisruptedConnected info
                { close = event.close
                , final = event.final
                , retryIn = event.retryIn
                , time = Nothing
                , latest = Nothing
                }
            , Task.perform GotTime Time.now
            )

        ( WsClosed (Ok event), DisruptedConnected info close ) ->
            ( DisruptedConnected info
                { close
                    | close = event.close
                    , final = event.final
                    , retryIn = event.retryIn
                }
            , Task.perform GotTime Time.now
            )

        ( GotTime time, DisruptedConnected info close ) ->
            ( DisruptedConnected info
                { close
                    | latest = Just time
                    , time = Just <| Maybe.withDefault time close.time
                }
            , Cmd.none
            )

        ( GotTime _, _ ) ->
            ( manager, Cmd.none )


canReconnect : DisruptionInfo -> Bool
canReconnect close =
    not close.final


decodeCloseEvent : JD.Decoder CloseEvent
decodeCloseEvent =
    JD.map3 CloseEvent
        (JD.map2 Network.SocketClose
            (JD.field "code" JD.int)
            (JD.field "reason" JD.string)
        )
        (JD.oneOf [ JD.field "final" JD.bool, JD.succeed True ])
        (JD.oneOf [ JD.field "retryIn" <| JD.nullable JD.int, JD.succeed Nothing ])


subscriptions : NetworkManager -> Sub Msg
subscriptions model =
    if model == Unconnected then
        Sub.none

    else
        WsClosed
            << JD.decodeValue decodeCloseEvent
            |> Ports.receiveSocketClose
