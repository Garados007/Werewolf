#!/bin/bash
# Serves the repository root on port 8000 and rebuilds the game (content/index.js) on changes.
cd "$(dirname "$0")"
elm-live \
    --port=8000 \
    --dir=.. \
    --start-page=content/index.html \
    game/Main.elm \
    -x /api \
    -y http://localhost:8015 \
    -u \
    -- --output=../content/index.js
