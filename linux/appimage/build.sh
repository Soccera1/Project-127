#!/usr/bin/env bash
set -euo pipefail

if [[ $# != 3 ]]; then
    echo "Usage: bash linux/appimage/build.sh APPIMAGETOOL RUNTIME OUTPUT.AppImage" >&2
    exit 2
fi
if [[ $(uname -m) != x86_64 ]]; then
    echo "The Project 1.27 AppImage build requires an x86-64 host." >&2
    exit 1
fi
builder=$(realpath "$1")
runtime=$(realpath "$2")
output=$(realpath -m "$3")
repository=$(cd "$(dirname "$0")/../.." && pwd)
version=$(git -C "$repository" rev-parse --short HEAD)
stage=$(mktemp -d)
trap 'rm -rf -- "$stage"' EXIT

appdir="$stage/Project127.AppDir"
bundle="$appdir/usr/lib/project127-runtime"
make -C "$repository/linux" install PREFIX=/usr DESTDIR="$appdir"
desktop-file-edit --set-key=X-AppImage-Version --set-value="$version" \
    "$appdir/usr/share/applications/project127.desktop"
install -Dm755 "$repository/linux/appimage/AppRun" "$appdir/AppRun"
ln -s usr/share/applications/project127.desktop "$appdir/project127.desktop"
ln -s usr/share/icons/hicolor/512x512/apps/project127.png "$appdir/project127.png"
ln -s project127.png "$appdir/.DirIcon"

mono=$(readlink -f "$(command -v mono)")
install -m755 "$mono" "$appdir/usr/bin/mono"
mkdir -p "$appdir/usr/lib/mono" "$appdir/etc" "$bundle" "$(dirname "$output")"
cp -a /usr/lib/mono/4.5 /usr/lib/mono/gac "$appdir/usr/lib/mono/"
# The SDK profile also links to optional compiler assemblies outside the runtime.
find "$appdir/usr/lib/mono" -xtype l -delete
cp -a /etc/mono "$appdir/etc/"

find_library() {
    ldconfig -p | awk -v name="$1" '$1 == name && !found { path=$NF; found=1 } END { if (found) print path; else exit 1 }'
}

gdiplus=$(find_library libgdiplus.so.0)
mono_posix=$(find_library libMonoPosixHelper.so)
mono_native=$(find_library libmono-native.so.0)
mono_tls=$(find_library libmono-btls-shared.so)
install -m755 "$gdiplus" "$bundle/libgdiplus.so.0"
install -m755 "$mono_posix" "$bundle/libMonoPosixHelper.so"
install -m755 "$mono_native" "$bundle/libmono-native.so.0"
install -m755 "$mono_tls" "$bundle/libmono-btls-shared.so"
ln -s libgdiplus.so.0 "$bundle/libgdiplus.so"
ln -s libmono-native.so.0 "$bundle/libmono-native.so"

# Mono's native library maps can resolve directly against usr/lib or usr/lib64.
for library in libMonoPosixHelper.so libmono-native.so libmono-native.so.0 libmono-btls-shared.so; do
    ln -s "project127-runtime/$library" "$appdir/usr/lib/$library"
done
ln -s lib "$appdir/usr/lib64"

# Keep glibc on the host. RPATH keeps the bundled libraries out of Steam and Wine.
dependencies=$(ldd "$mono" "$gdiplus" "$mono_posix" "$mono_native" "$mono_tls")
if [[ "$dependencies" == *"not found"* ]]; then
    printf '%s\n' "$dependencies" >&2
    exit 1
fi
while read -r name path; do
    case "$name" in
        libc.so.*|libm.so.*|libdl.so.*|libpthread.so.*|librt.so.*|libresolv.so.*|libutil.so.*|libanl.so.*|ld-linux*) continue ;;
    esac
    if [[ ! -e "$bundle/$name" ]]; then
        install -m755 "$path" "$bundle/$name"
    fi
done < <(awk '$2 == "=>" && $3 ~ /^\// { print $1, $3 }' <<< "$dependencies")

patchelf --force-rpath --set-rpath "\$ORIGIN/../lib/project127-runtime" "$appdir/usr/bin/mono"
find "$bundle" -type f -exec patchelf --force-rpath --set-rpath "\$ORIGIN" {} \;
install -Dm644 "$repository/LICENSE" "$appdir/usr/share/doc/project127/LICENSE"
env ARCH=x86_64 VERSION="$version" APPIMAGE_EXTRACT_AND_RUN=1 \
    "$builder" --runtime-file "$runtime" "$appdir" "$output"
(
    cd "$(dirname "$output")"
    asset=$(basename "$output")
    sha512sum -- "$asset" > "$asset.sha512"
)
