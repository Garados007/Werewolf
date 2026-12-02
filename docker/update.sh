#!/bin/bash
# Update a running Werewolf setup to the newest images, one service at a time.
#
# Run it in the folder of your compose file (or set COMPOSE_FILE / COMPOSE_PROJECT_NAME, which
# docker compose reads itself). It works with any number of game servers: every service of the
# compose file is updated on its own, so only one game server drains at a time while the others
# keep accepting new players (pronto sends them there).
#
#   1. `docker compose pull` (or `docker compose build` with --build). The old containers keep running.
#   2. For every service: `docker compose up -d --no-deps --wait <service>`. Compose recreates the
#      container only if its image or configuration changed, otherwise nothing happens. A game server
#      gets SIGTERM, stops accepting new games, lets running games finish (drain-timeout, 30 min by
#      default) and quits; compose waits for it (`stop_grace_period`) and starts the new container.
#   3. Remove dangling images.
#
# Safe to run from cron or a systemd timer: a second run while one is busy exits at once, and a run
# without new images changes nothing. Example crontab entry (every 10 minutes):
#   */10 * * * * cd /srv/werewolf && ./docker/update.sh >> /var/log/werewolf-update.log 2>&1
#
# Options:
#   --build          build the images locally instead of pulling them (needed if a service has a
#                    `build:` section but no published image)
#   --skip <service> don't touch this service (can be repeated), e.g. --skip db
#   --dry-run        only show what would be recreated

set -euo pipefail

build=false
dry_run=false
skip=()
while [ $# -gt 0 ]; do
    case "$1" in
        --build) build=true ;;
        --dry-run) dry_run=true ;;
        --skip)
            [ $# -ge 2 ] || { echo "--skip needs a service name" >&2; exit 2; }
            skip+=("$2"); shift ;;
        -h|--help) sed -n '2,/^$/p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) echo "unknown option: $1 (see --help)" >&2; exit 2 ;;
    esac
    shift
done

log() {
    echo "[$(date '+%F %T')] $*"
}

# only one update at a time
if command -v flock > /dev/null; then
    exec 9> "${TMPDIR:-/tmp}/werewolf-update.lock"
    if ! flock -n 9; then
        log "another update is still running"
        exit 0
    fi
fi

docker compose config --quiet || exit $?
mapfile -t services < <(docker compose config --services)

if $build; then
    log "build images"
    docker compose build
else
    log "pull images"
    # fails if an image can't be pulled; nothing has been restarted at that point
    docker compose pull --quiet
fi

is_skipped() {
    local s
    for s in "${skip[@]+"${skip[@]}"}"; do
        [ "$s" = "$1" ] && return 0
    done
    return 1
}

for service in "${services[@]}"; do
    if is_skipped "$service"; then
        log "skip $service"
        continue
    fi
    if $dry_run; then
        docker compose up -d --no-deps --dry-run "$service" 2>&1 | sed "s/^/[$service] /"
        continue
    fi
    log "update $service"
    start=$(date +%s)
    docker compose up -d --no-deps --wait "$service"
    log "$service is up ($(( $(date +%s) - start )) s)"
done

$dry_run || docker image prune -f > /dev/null
log "done"
