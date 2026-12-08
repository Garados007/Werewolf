#!/bin/bash
# Build the mode groups (plugins) and start a local game server on port 8015.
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

# build every mode group (modes/<group> -> Theme.<group>.dll) and copy it next to the server
bash ../../modes/generate-projects.sh
plugins=""
for proj in ../../modes/*/Theme.*.csproj; do
    name="$(basename "$proj" .csproj)"
    dotnet build "$proj"
    mkdir -p bin/Debug/net11.0
    cp "$(dirname "$proj")/bin/Debug/net11.0/$name.dll" "$(dirname "$proj")/bin/Debug/net11.0/$name.pdb" bin/Debug/net11.0/
    plugins="$plugins $name.dll"
done

if [ -f .env.local ]; then
    set -a && source .env.local && set +a
fi
export PRONTO_URL="${PRONTO_URL:-http://localhost:5000}"
export PRONTO_TOKEN="${PRONTO_TOKEN:-local-dev-token}"
export PRONTO_DEVELOPER="${PRONTO_DEVELOPER:-true}"
export GAME_SERVER_NAME="${GAME_SERVER_NAME:-LOCAL dev}"
export GAME_SERVER_PLUGINS="${plugins# }"
export GAME_SERVER_WEBSERVER_PORT="${GAME_SERVER_WEBSERVER_PORT:-8015}"
export GAME_SERVER_DOMAIN="${GAME_SERVER_DOMAIN:-http://localhost:$GAME_SERVER_WEBSERVER_PORT}"
dotnet run
