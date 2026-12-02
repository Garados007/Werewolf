#!/usr/bin/env bash
# Smoke test of the docker compose stack: builds and starts game server, UI and database together
# with a local Pronto (tools/e2e/compose.yml), waits until everything answers, plays a full game
# with bots (tools/e2e/play-bots.mjs) and stops the stack again. Used by CI (.github/workflows/tests.yml).
#
# Usage: tools/e2e/smoke-test.sh [--build-only | --no-build] [--keep] [--players N]
#   --build-only only build the images (and the Pronto image if needed), then stop
#   --no-build   use the images that are already built
#   --keep       leave the stack running (stop it with: docker compose -p <project> down -v)
#   --players N  number of bots (default 6)
#
# Environment:
#   E2E_PRONTO_IMAGE  Pronto image to use (default werewolf-e2e-pronto)
#   E2E_PRONTO_SRC    Pronto checkout; built as E2E_PRONTO_IMAGE if that image does not exist yet
#   E2E_PROJECT       compose project name (default werewolf-e2e)
#   E2E_GAME_PORT, E2E_UI_PORT, E2E_PRONTO_PORT   host ports (default 8100, 8004, 5000)
#
# Needs docker with compose >= 2.24, node >= 22, curl and openssl.
set -euo pipefail

cd "$(dirname "$0")/../.."

BUILD=1
BUILD_ONLY=0
KEEP=0
PLAYERS=6
while [ $# -gt 0 ]; do
    case "$1" in
        --build-only) BUILD_ONLY=1 ;;
        --no-build) BUILD=0 ;;
        --keep) KEEP=1 ;;
        --players) PLAYERS="$2"; shift ;;
        *) echo "unknown option: $1" >&2; exit 2 ;;
    esac
    shift
done

export E2E_PROJECT="${E2E_PROJECT:-werewolf-e2e}"
export E2E_PRONTO_IMAGE="${E2E_PRONTO_IMAGE:-werewolf-e2e-pronto}"
export E2E_GAME_PORT="${E2E_GAME_PORT:-8100}"
export E2E_UI_PORT="${E2E_UI_PORT:-8004}"
export E2E_PRONTO_PORT="${E2E_PRONTO_PORT:-5000}"
# the root docker-compose.yml interpolates these; their values come from tools/e2e/compose.yml
export GAME_SERVER_NAME="" GAME_SERVER_DOMAIN="" PRONTO_URL="" PRONTO_TOKEN="" OAUTH_USERINFO=""

GAME="http://localhost:$E2E_GAME_PORT"
UI="http://localhost:$E2E_UI_PORT"
PRONTO="http://localhost:$E2E_PRONTO_PORT"

log() { echo "==> $*"; }

# Files for the containers: Pronto token list, maintenance key, empty Mongo keyfile
E2E_TMP="$(mktemp -d)"
export E2E_PRONTO_TOKEN="e2e-$(openssl rand -hex 16)"
echo "$E2E_PRONTO_TOKEN" > "$E2E_TMP/tokens.txt"
openssl rand -hex 32 > "$E2E_TMP/maintenance.key"
: > "$E2E_TMP/keyfile"
# docker on Windows (Git Bash) needs a Windows path
if command -v cygpath > /dev/null; then E2E_TMP="$(cygpath -m "$E2E_TMP")"; fi
export E2E_TMP

compose() { docker compose -p "$E2E_PROJECT" -f docker-compose.yml -f tools/e2e/compose.yml "$@"; }

cleanup() {
    local code=$?
    if [ "$code" -ne 0 ]; then
        log "failed, container logs:"
        compose logs --no-color --tail 200 || true
    fi
    if [ "$KEEP" = 1 ]; then
        log "stack is still running: docker compose -p $E2E_PROJECT down -v"
    else
        log "stopping the stack"
        compose down -v --remove-orphans > /dev/null 2>&1 || true
        rm -rf "$E2E_TMP"
    fi
    exit "$code"
}
trap cleanup EXIT

# Wait until a URL answers with any HTTP status. wait_http name url seconds
wait_http() {
    local name="$1" url="$2" secs="$3" i
    for ((i = 0; i < secs; i++)); do
        if curl -s -o /dev/null --max-time 2 "$url"; then
            log "$name is up ($url)"
            return 0
        fi
        sleep 1
    done
    echo "$name did not answer within $secs s ($url)" >&2
    return 1
}

if ! docker image inspect "$E2E_PRONTO_IMAGE" > /dev/null 2>&1; then
    if [ -z "${E2E_PRONTO_SRC:-}" ]; then
        echo "Pronto image $E2E_PRONTO_IMAGE not found. Build it from https://github.com/Garados007/pronto" >&2
        echo "or set E2E_PRONTO_SRC to a checkout of it." >&2
        exit 1
    fi
    log "building Pronto image $E2E_PRONTO_IMAGE from $E2E_PRONTO_SRC"
    docker build -t "$E2E_PRONTO_IMAGE" "$E2E_PRONTO_SRC"
fi

if [ "$BUILD" = 1 ]; then
    log "building the images"
    compose build
fi
if [ "$BUILD_ONLY" = 1 ]; then
    log "images built"
    exit 0
fi
log "starting the stack (project $E2E_PROJECT)"
compose up -d --no-build

wait_http "Pronto" "$PRONTO/v1/new?game=werewolf" 120
wait_http "game server" "$GAME/" 120
wait_http "UI" "$UI/" 60

# The UI container must serve the compiled Elm app, not only index.html
curl -sf -o /dev/null "$UI/content/index.js" || { echo "UI does not serve /content/index.js" >&2; exit 1; }
log "UI serves /content/index.js"

# The game server registers at Pronto right after the start
server_id=""
for _ in $(seq 1 60); do
    server_id="$(curl -s "$PRONTO/v1/new?game=werewolf&developer=false&fallback=true" \
        | sed -n 's/.*"id":"\([^"]*\)".*/\1/p')"
    [ -n "$server_id" ] && break
    sleep 1
done
[ -n "$server_id" ] || { echo "the game server did not register at Pronto" >&2; exit 1; }
log "game server registered at Pronto (id $server_id)"

log "playing a game with $PLAYERS bots"
node tools/e2e/play-bots.mjs --api "$GAME" --pronto "$PRONTO" --players "$PLAYERS" --timeout 180 --quiet
log "smoke test passed"
