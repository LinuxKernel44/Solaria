#!/usr/bin/env bash
# Usage : tools/build.sh [setup] [dev|essai|bureau|release] [version] [code]
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
unity="${UNITY_EDITOR:-$HOME/Unity/Hub/Editor/6000.7.1f1/Editor/Unity}"
sdk="${ANDROID_HOME:-$HOME/Android/Sdk}"
# Unity 6000.7 ne sait pas lire la liste des cmdline-tools 23 : on lui présente un SDK fait de liens,
# identique à celui du système sauf que « latest » y désigne la version 21.
if [ -z "${SOLARIA_SDK:-}" ] && [ -d "$sdk/cmdline-tools/21.0" ]; then
    view="$root/build/android-sdk"
    mkdir -p "$view/cmdline-tools"
    for entry in "$sdk"/* "$sdk"/.knownPackages; do
        name="$(basename "$entry")"
        [ "$name" != cmdline-tools ] && [ -e "$entry" ] && ln -sfn "$entry" "$view/$name"
    done
    ln -sfn "$sdk/cmdline-tools/21.0" "$view/cmdline-tools/latest"
    ln -sfn "$sdk/cmdline-tools/21.0" "$view/cmdline-tools/21.0"
    SOLARIA_SDK="$view"
fi
export SOLARIA_SDK="${SOLARIA_SDK:-$sdk}"
export SOLARIA_NDK="${SOLARIA_NDK:-$sdk/ndk/27.2.12479018}"
export SOLARIA_JDK="${SOLARIA_JDK:-/usr/lib/jvm/java-17-openjdk}"
export SOLARIA_KEYSTORE="${SOLARIA_KEYSTORE:-$HOME/.solaria-signing/solaria-release.p12}"
export SOLARIA_PASSWORD_FILE="${SOLARIA_PASSWORD_FILE:-$HOME/.solaria-signing/keystore-password.txt}"
logs="$root/build/logs"
mkdir -p "$logs"

run() {   # nom, méthode, options...
    local name="$1" method="$2" target="${target:-Android}"; shift 2
    if ! "$unity" -batchmode -quit -nographics -projectPath "$root/Solaria" -buildTarget "$target" \
            -executeMethod "Solaria.EditorTools.Build.$method" -logFile "$logs/$name.log" "$@"; then
        grep -E "error CS|Shader error|\[Solaria\]|Exception|BuildFailed|Error:" "$logs/$name.log" | sort -u | head -40
        echo "échec, voir $logs/$name.log" >&2
        exit 1
    fi
    grep -E "\[Solaria\]" "$logs/$name.log" || true
}

if [ "${1:-}" = setup ]; then run setup Setup; shift; fi
kind="${1:-}"
[ -z "$kind" ] && exit 0
export SOLARIA_VERSION="${2:-0.1.0}" SOLARIA_CODE="${3:-1}"
case "$kind" in
    release) run release Android -release ;;
    essai)   run essai Android -essai ;;
    dev)     run dev Android ;;
    bureau)  target=Linux64 run bureau Desktop ;;
    *)       echo "type inconnu : $kind" >&2; exit 2 ;;
esac
ls -lh "$root/build/"*.apk 2>/dev/null || true
