#!/bin/sh
set -eu
launcher_dir=$(dirname "$(readlink -f "$0")")
exec mono "$launcher_dir/Project127.Linux.exe" "$@"
