#!/usr/bin/env bash
set -euo pipefail

image=$(realpath "$1")
version=$2
fixture=$(mktemp -d)
pid=
cleanup() {
    if [[ -n "$pid" ]]; then
        kill "$pid" 2>/dev/null || true
        wait "$pid" 2>/dev/null || true
    fi
    rm -rf -- "$fixture"
}
trap cleanup EXIT

export XDG_CONFIG_HOME="$fixture/config" XDG_CACHE_HOME="$fixture/cache" XDG_STATE_HOME="$fixture/state"
mkdir -p "$XDG_CONFIG_HOME/project-127" "$fixture/game/update"
touch "$fixture/game/GTA5.exe" "$fixture/game/update/update.rpf"
printf '<settings><game>%s</game></settings>\n' "$fixture/game" > "$XDG_CONFIG_HOME/project-127/settings.xml"

cd "$fixture"
APPIMAGE_EXTRACT_AND_RUN=1 "$image" status | grep -Fx 'GTA V Legacy detected'
"$image" --appimage-extract >/dev/null
grep -Fx "X-AppImage-Version=$version" "$fixture/squashfs-root/project127.desktop"
launcher="$fixture/squashfs-root/AppRun"
"$launcher" &
pid=$!
timeout 15 xdotool search --sync --onlyvisible --name '^Project 1\.27$' >/dev/null
