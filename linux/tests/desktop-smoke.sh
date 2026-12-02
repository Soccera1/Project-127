#!/bin/sh
set -eu

stage=$1
launcher="$stage/usr/bin/project127"
export XDG_CONFIG_HOME="$stage/xdg-config"
export XDG_CACHE_HOME="$stage/xdg-cache"
export XDG_STATE_HOME="$stage/xdg-state"
mkdir -p "$XDG_CONFIG_HOME/project-127"
printf '<settings />\n' > "$XDG_CONFIG_HOME/project-127/settings.xml"

test -s "$stage/usr/share/icons/hicolor/512x512/apps/project127.png"

find_window() {
    timeout 12 xdotool search --sync --onlyvisible --name "$1"
}

cd "$stage"
pid=
stop_launcher() {
    if [ -n "$pid" ]; then
        kill "$pid" 2>/dev/null || true
        wait "$pid" 2>/dev/null || true
        pid=
    fi
}
trap stop_launcher EXIT

start_launcher() {
    "$launcher" &
    pid=$!
    main=$(find_window '^Project 1\.27$')
}

start_launcher
xdotool windowfocus "$main" key Alt+n
notes=$(find_window '^Speedrun notes$')
xdotool windowfocus "$notes" key Alt+e
sample=$(find_window '^Example note file .* Speedrun notes$')
xdotool windowfocus "$sample" key ctrl+Right ctrl+Right ctrl+a ctrl+c
xclip -selection clipboard -o | grep -Fq 'Do Prologue'

stop_launcher
start_launcher
xdotool windowfocus "$main" key Alt+f
find_window '^GTA V save files$' >/dev/null
printf 'Installed launcher, bundled note, and save window passed the desktop smoke test.\n'
