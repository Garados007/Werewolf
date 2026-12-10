FROM alpine:3.24 AS version
RUN apk add --no-cache git
WORKDIR /src
COPY ./.git ./.git
COPY ./version.txt ./
RUN echo "$(cat version.txt)+$(git rev-parse --short HEAD)" > version

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS builder
WORKDIR /src
COPY ./Werewolf.sln ./Werewolf.sln
COPY --from=version /src/version ./version
# the logic compiler (a source generator)
COPY ./compiler ./compiler
# build the mode groups: modes/<group> -> Theme.<group>.dll; the source generator compiles the
# logic of each project
COPY ./server/Werewolf.Theme.Base ./server/Werewolf.Theme.Base
COPY ./modes ./modes
RUN bash modes/generate-projects.sh && \
    mkdir -p /modes && \
    for proj in modes/*/Theme.*.csproj; do \
        dotnet publish --nologo -c RELEASE -o "/modes/$(basename "$proj" .csproj)" \
            /p:version="$(cat "version")" "$proj" || exit $?; \
    done
# build server, add the mode groups as plugins (one line per assembly in plugins.txt); only the
# assembly itself is copied: a mode group has no dependencies besides Werewolf.Theme.Base, which the
# server brings
COPY ./server/Werewolf ./server/Werewolf
RUN mkdir -p /app && \
    dotnet build --nologo -c RELEASE \
        /p:version="$(cat "version")" \
        server/Werewolf/Werewolf.csproj && \
    dotnet publish --nologo -c RELEASE -o /app \
        /p:version="$(cat "version")" \
        server/Werewolf/Werewolf.csproj && \
    rm ./version && \
    for dir in /modes/*; do \
        name="$(basename "$dir")" && \
        cp "$dir/$name.dll" "$dir/$name.pdb" /app/ && \
        echo "$name.dll" >> /app/plugins.txt || exit $?; \
    done

FROM mcr.microsoft.com/dotnet/runtime:11.0
WORKDIR /app
COPY --from=builder /app /app
CMD [ "dotnet", "/app/Werewolf.dll" ]
