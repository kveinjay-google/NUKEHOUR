#!/bin/sh
set -eu
ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/../OpenRA.iOS/native" && pwd)
TASK_BUILD_DIR=$(mktemp -d "${TMPDIR:-/tmp}/openra-platform-stubs.XXXXXX")
TARGETS="ios-arm64 iossimulator-arm64"
DEPLOYMENT_TARGET="${3:-15.0}"
case "$DEPLOYMENT_TARGET" in 14.0|15.0) ;; *) echo "Unsupported deployment target: $DEPLOYMENT_TARGET" >&2; exit 1 ;; esac
if [ "$#" -gt 0 ]; then
    { [ "$#" -eq 2 ] || [ "$#" -eq 3 ]; } || { echo "Usage: $0 [runtime-identifier output-archive [deployment-target]]" >&2; exit 1; }
    TARGETS="$1"
    case "$TARGETS" in ios-arm64|iossimulator-arm64) ;; *) echo "Unsupported iOS runtime: $TARGETS" >&2; exit 1 ;; esac
fi
for TARGET in $TARGETS; do
    if [ "$TARGET" = ios-arm64 ]; then
        SDK=iphoneos
        TRIPLE="arm64-apple-ios${DEPLOYMENT_TARGET}"
    else
        SDK=iphonesimulator
        TRIPLE="arm64-apple-ios${DEPLOYMENT_TARGET}-simulator"
    fi
    SDKROOT_PATH=$(xcrun --sdk "$SDK" --show-sdk-path)
    xcrun clang -target "$TRIPLE" -isysroot "$SDKROOT_PATH" -O2 -c \
        "$ROOT/sdl-platform-stubs.c" -o "$TASK_BUILD_DIR/stubs-$TARGET.o"
    xcrun clang -target "$TRIPLE" -isysroot "$SDKROOT_PATH" -O2 -fobjc-arc -DGLES_SILENCE_DEPRECATION -c \
        "$ROOT/metal-presenter.m" -o "$TASK_BUILD_DIR/metal-$TARGET.o"
    OUTPUT="$ROOT/$TARGET/libSDL2-platform-stubs.a"
    if [ "$#" -ge 2 ]; then OUTPUT="$2"; fi
    mkdir -p "$(dirname "$OUTPUT")"
    xcrun libtool -static -o "$OUTPUT" \
        "$TASK_BUILD_DIR/stubs-$TARGET.o" "$TASK_BUILD_DIR/metal-$TARGET.o"
done
