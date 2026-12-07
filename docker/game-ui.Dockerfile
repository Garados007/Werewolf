FROM alpine:3.24 AS version
RUN apk add --no-cache git
WORKDIR /src
COPY ./.git ./.git
COPY ./version.txt ./
RUN echo "$(cat version.txt)-$(git rev-parse --short HEAD)" > version

FROM ubuntu:25.10 AS builder
ARG ELM_VERSION=0.19.3
ARG ELM_SHA256=d11702b31577ed8b720b9d81c52c8a19a52b72b1fcfadef0fcad92f21798c58a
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
COPY ./elm.json /src/
COPY ./ui /src/ui
COPY ./preprocess-elm.sh /src/
COPY --from=version /src/version ./version
RUN chmod +x preprocess-elm.sh && \
    ./preprocess-elm.sh && \
    cd bin && \
    rm -r ui/common/Debug && \
    ver="$(cat /src/version)" && \
    sed -i "/^version =\$/{n;s/\".*\"/\"$ver\"/}" ui/common/Config.elm && \
    if ! grep -q "^    \"$ver\"\$" ui/common/Config.elm; then \
        echo "error: version $ver not written to ui/common/Config.elm" >&2; exit 1; \
    fi && \
    mkdir /content && \
    mkdir /content/special && \
    elm make --optimize --output=/content/index.js ui/game/Main.elm && \
    elm make --optimize --output=/content/special/translation.html ui/translation/Translation/Main.elm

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

FROM alpine:3.24 AS vendor
RUN apk add --no-cache git
WORKDIR /src
COPY . .
RUN git submodule update --init --recursive

FROM eclipse-temurin:25-jre AS grammar-builder
WORKDIR /src
COPY ./compiler/LogicCompiler/grammar ./
COPY ./compiler/LogicCompiler/antlr-4.13.1-complete.jar ./
RUN java -jar antlr-4.13.1-complete.jar -message-format vs2005 -long-messages -Werror -Dlanguage=CSharp -no-listener -package LogicCompiler.Grammar W5LogicLexer.g4 W5LogicParser.g4

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS logic-builder
WORKDIR /src
COPY ./Werewolf.sln ./Werewolf.sln
# build tools
COPY ./compiler ./compiler
COPY --from=grammar-builder /src ./compiler/LogicCompiler/grammar
RUN mkdir -p /tools && \
    dotnet publish --nologo -c RELEASE -o /tools \
        compiler/LogicCompiler/LogicCompiler.csproj
# the info JSON of every mode group (a folder in modes/ with a logic/ folder)
COPY ./modes ./modes
RUN for logic in /src/modes/*/logic; do \
            name="$(basename "$(dirname "$logic")")" && \
            dotnet /tools/LogicCompiler.dll \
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
