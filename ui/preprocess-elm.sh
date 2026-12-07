#!/bin/bash
# Copies the Elm sources of the UI (the source directories of elm.json) to ui/bin and strips the
# debug code on the way, for the optimized build: `cd ui && ./preprocess-elm.sh && cd bin && elm make --optimize ...`.
cd "$(dirname "$0")" || exit 1
# the source directories of elm.json; the same list is used by elm-format in CI and CONTRIBUTING.md
SOURCES="common dev game translation vendor"

function copy () {
    [ -d bin ] && rm -r bin
    mkdir -p bin
    cp elm.json bin/

    for file in $(find $SOURCES -name '*.elm'); do
        echo "preprocess $file"
        dir="$(dirname "bin/$file")"
        [ ! -d "$dir" ] && mkdir -p "$dir"
        # Remove the --!BEGIN ... --!END blocks (\r? keeps them removable in files checked out
        # with CRLF) and every import of the debug modules in ui/common/Debug (`import Debug.…`;
        # the core module Debug has no dot). Imports need no markers: elm-format sorts them and
        # moves comments between them, which would separate an import from its markers.
        cat "$file" | \
            sed -z -e "s/--\!BEGIN\r\?\n\([^-]\|-[^-]\|--[^\!]\|--\![^E]\|--\!E[^N]\|--\!EN[^D]\)*--\!END//g" | \
            sed -e "/^import Debug\./d" \
            > "bin/$file"
    done
    for file in $(find $SOURCES -not -name '*.elm' -and -type f); do
        echo "copy $file"
        dir="$(dirname "bin/$file")"
        [ ! -d "$dir" ] && mkdir -p "$dir"
        cp "$file" "bin/$file"
    done
}

if [[ "$1" == "test" ]]; then
    copy > /dev/null
    pushd bin > /dev/null
    elm make --optimize game/Main.elm
    code=$?
    popd > /dev/null
    rm -r bin
    exit $?
else
    copy
fi
