#!/bin/bash
# Build the werewolf logic plugin and start a local game server on port 8015.
# Run it from server/Werewolf: `../build-and-run.sh` (all paths are relative to that directory).
#
# The server is configured with environment variables only. The repo's .env is NOT read: it belongs
# to docker compose and points at the live pronto. The defaults below target a local pronto
# (http://localhost:5000) and register as a developer server (open the UI with ?dev=1). Override
# them by exporting the variables or in the git-ignored file server/Werewolf/.env.local, e.g.:
#
#   PRONTO_URL=http://localhost:5000
#   PRONTO_TOKEN=local-dev-token
#   PRONTO_DEVELOPER=true

set -e

dotnet run --project ../../tools/LogicCompiler/LogicCompiler.csproj -- \
    -s ../../modes/werewolf/logic/ \
    -t ../../tools/bin \
    -n "Theme.werewolf" \
    --write-ast --write-docs --write-info
if [ ! -f "../../tools/bin/bin.csproj" ]; then
    pushd ../../tools/bin
    # pin the TFM to the server's, otherwise the newest installed SDK decides
    dotnet new classlib -f net11.0
    rm Class1.cs
    dotnet add reference ../../server/Werewolf.Theme.Base/Werewolf.Theme.Base.csproj
    popd
fi
dotnet build ../../tools/bin -o bin/Debug/net11.0

if [ -f .env.local ]; then
    set -a && source .env.local && set +a
fi
export PRONTO_URL="${PRONTO_URL:-http://localhost:5000}"
export PRONTO_TOKEN="${PRONTO_TOKEN:-local-dev-token}"
export PRONTO_DEVELOPER="${PRONTO_DEVELOPER:-true}"
export GAME_SERVER_NAME="${GAME_SERVER_NAME:-LOCAL dev}"
export GAME_SERVER_PLUGINS=bin.dll
export GAME_SERVER_WEBSERVER_PORT="${GAME_SERVER_WEBSERVER_PORT:-8015}"
export GAME_SERVER_DOMAIN="${GAME_SERVER_DOMAIN:-http://localhost:$GAME_SERVER_WEBSERVER_PORT}"
dotnet run
