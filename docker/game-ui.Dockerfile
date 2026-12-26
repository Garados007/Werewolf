FROM alpine:3.25 AS version
RUN apk add --no-cache git
WORKDIR /src
COPY ./.git ./.git
COPY ./version.txt ./
RUN echo "$(cat version.txt)-$(git rev-parse --short HEAD)" > version

FROM ubuntu:26.04 AS builder
ARG ELM_VERSION=0.19.3
ARG ELM_SHA256=d11702b31577ed8b720b9d81c52c8a19a52b72b1fcfadef0fcad92f21798c58a
# game id at pronto; a preview build (werewolf-next) only sees the servers and lobbies of that id
ARG PRONTO_GAME=werewolf
# true for a preview build: the page title starts with a construction sign and the icon is red
ARG PREVIEW=false
# The download from GitHub releases fails now and then; retry it and print errors (no -q).
RUN apt-get -qq update -y && \
    apt-get -qq install -y --no-install-recommends ca-certificates wget && \
    rm -rf /var/lib/apt/lists/* && \
    wget -nv --tries=5 --waitretry=5 --retry-connrefused --retry-on-http-error=429,500,502,503,504 \
        https://github.com/elm/compiler/releases/download/${ELM_VERSION}/elm-${ELM_VERSION}-linux-x64.gz \
        -O elm.gz && \
    echo "${ELM_SHA256}  elm.gz" | sha256sum -c - && \
    gunzip elm.gz && \
    chmod +x elm && \
    mv elm /bin/
WORKDIR /src
COPY ./ui /src/ui
COPY --from=version /src/version ./version
RUN chmod +x ui/preprocess-elm.sh && \
    ui/preprocess-elm.sh && \
    cd ui/bin && \
    rm -r common/Debug && \
    ver="$(cat /src/version)" && \
    sed -i "/^version =\$/{n;s/\".*\"/\"$ver\"/}" common/Config.elm && \
    if ! grep -q "^    \"$ver\"\$" common/Config.elm; then \
        echo "error: version $ver not written to ui/common/Config.elm" >&2; exit 1; \
    fi && \
    case "$PRONTO_GAME" in \
        "" | *[!a-z0-9-]*) echo "error: PRONTO_GAME must be lower-case letters, digits and -" >&2; exit 1 ;; \
    esac && \
    sed -i "/^prontoGame =\$/{n;s/\".*\"/\"$PRONTO_GAME\"/}" common/Config.elm && \
    if ! grep -A1 "^prontoGame =\$" common/Config.elm | grep -q "^    \"$PRONTO_GAME\"\$"; then \
        echo "error: PRONTO_GAME not written to ui/common/Config.elm" >&2; exit 1; \
    fi && \
    case "$PREVIEW" in \
        true) sed -i "/^preview =\$/{n;s/False/True/}" common/Config.elm && \
            if ! grep -A1 "^preview =\$" common/Config.elm | grep -q "^    True\$"; then \
                echo "error: PREVIEW not written to ui/common/Config.elm" >&2; exit 1; \
            fi ;; \
        false) ;; \
        *) echo "error: PREVIEW must be true or false" >&2; exit 1 ;; \
    esac && \
    mkdir /content && \
    mkdir /content/special && \
    elm make --optimize --output=/content/index.js game/Main.elm && \
    elm make --optimize --output=/content/special/translation.html translation/Translation/Main.elm

FROM node:26-slim AS js-compressor
RUN npm install uglify-js --global
WORKDIR /content
COPY --from=builder /content/index.js /content/source.js
RUN uglifyjs \
        source.js \
        --compress 'pure_funcs=[F2,F3,F4,F5,F6,F7,F8,F9,A2,A3,A4,A5,A6,A7,A8,A9],pure_getters,unsafe_comps,unsafe' \
        --mangle 'reserved=[F2,F3,F4,F5,F6,F7,F8,F9,A2,A3,A4,A5,A6,A7,A8,A9]' \
        --output index.js && \
    rm source.js

FROM node:26-slim AS css-compressor
RUN npm install -g csso-cli && \
    npm install -g clean-css-cli
WORKDIR /content
COPY ./content /content
RUN mkdir -p bin && \
    cd css && \
    cp style.css orig.style.css && \
    cp orig.style.css ../bin/ && \
    cleancss --inline all -O2 --source-map \
        -o style.min.css \
        orig.style.css && \
    cd .. && \
    csso -i css/style.min.css \
        --input-source-map css/style.min.css.map \
        -o bin/style.css \
        -s file \
        -u css/usage.json

FROM alpine:3.25 AS vendor
RUN apk add --no-cache git
WORKDIR /src
COPY . .
RUN git submodule update --init --recursive

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS logic-builder
WORKDIR /src
COPY ./Werewolf.sln ./Werewolf.sln
# build tools
COPY ./compiler ./compiler
RUN mkdir -p /tools && \
    dotnet publish --nologo -c RELEASE -o /tools \
        compiler/W5Logic.Cli/W5Logic.Cli.csproj
# the info JSON of every mode group (a folder in modes/ with a logic/ folder)
COPY ./modes ./modes
RUN for logic in /src/modes/*/logic; do \
            name="$(basename "$(dirname "$logic")")" && \
            dotnet /tools/W5Logic.Cli.dll \
                --no-build \
                --write-info-path /data/themes/${name}.json \
                --source "$logic" \
                --target /tmp/logic \
                --namespace Theme.${name} || exit $?; \
            echo -n " --mode /data/themes/${name}.json" >> /data/themes/call; \
        done

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS lang-builder
COPY --from=vendor /src/content/vendor/flag-icon-css /src/content/vendor/flag-icon-css
COPY ./compiler/LogicTools /src/compiler/LogicTools
COPY ./tools/LangConv /src/tools/LangConv
WORKDIR /src/tools/LangConv
RUN dotnet build
COPY --from=logic-builder /data/themes /data/themes
# texts and images of the modes; the packer writes content/lang and the mode folders in content/img
COPY ./content/lang/raw /src/content/lang/raw
COPY ./modes /src/modes
RUN dotnet run -d /src/content/lang --no-print-missing-lang-string-warning $(cat /data/themes/call) && \
    rm -r /src/content/lang/raw

FROM httpd:2.4
ARG PREVIEW=false
COPY --from=js-compressor /content /usr/local/apache2/htdocs/content
COPY --from=builder /content/special /usr/local/apache2/htdocs/content/special
COPY --from=vendor /src/content /usr/local/apache2/htdocs/content
COPY --from=css-compressor /content/bin /usr/local/apache2/htdocs/content/css
COPY ./docker/httpd.conf /usr/local/apache2/conf/httpd.conf
COPY --from=version /src/version /usr/local/apache2/htdocs/content/version
RUN rm -r /usr/local/apache2/htdocs/content/lang
COPY --from=lang-builder /src/content/lang /usr/local/apache2/htdocs/content/lang
COPY --from=lang-builder /src/content/img /usr/local/apache2/htdocs/content/img
RUN ver="$(cat /usr/local/apache2/htdocs/content/version)" && \
    sed -i "s@/content/index.js\"@/content/index.js?_v=$ver\"@" \
        /usr/local/apache2/htdocs/content/index.html && \
    if ! grep -q "/content/index.js?_v=$ver\"" /usr/local/apache2/htdocs/content/index.html; then \
        echo "error: cache buster not written to index.html" >&2; exit 1; \
    fi
# preview build: construction sign in the title before the UI has loaded, and the red icon
RUN if [ "$PREVIEW" = true ]; then \
        page=/usr/local/apache2/htdocs/content/index.html && \
        sed -i -e "s@<title>@<title>\&#x1F6A7; @" \
            -e "s@/content/Werwolf_Bild.ico\"@/content/Werwolf_Bild.next.ico\"@" "$page" && \
        grep -q "<title>&#x1F6A7; " "$page" && \
        grep -q "/content/Werwolf_Bild.next.ico\"" "$page" || \
            { echo "error: preview title or icon not written to index.html" >&2; exit 1; }; \
    fi
