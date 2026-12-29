#!/bin/bash
# Build the shared AVFoundation reader into the current iOS AOT output tree.
set -euo pipefail
runtime_id="$1"
source_file="$2"
output_file="$3"
DEPLOYMENT_TARGET="${4:-15.0}"
case "$DEPLOYMENT_TARGET" in 14.0|15.0) ;; *) echo "Unsupported deployment target: $DEPLOYMENT_TARGET" >&2; exit 1 ;; esac
case "$runtime_id" in
  ios-arm64) sdk=iphoneos; target="arm64-apple-ios${DEPLOYMENT_TARGET}" ;;
  iossimulator-arm64) sdk=iphonesimulator; target="arm64-apple-ios${DEPLOYMENT_TARGET}-simulator" ;;
  iossimulator-x64) sdk=iphonesimulator; target="x86_64-apple-ios${DEPLOYMENT_TARGET}-simulator" ;;
  *) printf 'Unsupported menu-video runtime: %s\n' "$runtime_id" >&2; exit 1 ;;
esac
mkdir -p "$(dirname "$output_file")"
xcrun --sdk "$sdk" clang -target "$target" -isysroot "$(xcrun --sdk "$sdk" --show-sdk-path)" \
  -fobjc-arc -O2 -Wall -Wextra -Werror -Wno-deprecated-declarations \
  -fvisibility=hidden -c "$source_file" -o "${output_file%.a}.o"
xcrun --sdk "$sdk" libtool -static -o "$output_file" "${output_file%.a}.o"
