#!/bin/bash
set -euo pipefail
root=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd)
out="${1:?Provide a dedicated compatibility output directory}"
cache="${2:?Provide source archive directory containing SDL2-2.30.10.tar.gz and freetype-2.13.3.tar.gz}"
mkdir -p "$out/sources" "$out/native/ios-arm64"
if [ -e "$out/sources/SDL2-2.30.10" ]; then
 echo "Use a fresh output directory to avoid applying SDL patches twice." >&2; exit 1
fi
tar -xzf "$cache/SDL2-2.30.10.tar.gz" -C "$out/sources"
tar -xzf "$cache/freetype-2.13.3.tar.gz" -C "$out/sources"
for patchfile in "$root"/ios/OpenRA.iOS/native/patches/*.patch; do
 patch -d "$out/sources/SDL2-2.30.10/src/video/uikit" -p0 < "$patchfile"
done
sdk=$(xcrun --sdk iphoneos --show-sdk-path)
cmake -S "$out/sources/SDL2-2.30.10" -B "$out/sdl-build" -DCMAKE_SYSTEM_NAME=iOS -DCMAKE_OSX_SYSROOT="$sdk" -DCMAKE_OSX_ARCHITECTURES=arm64 -DCMAKE_OSX_DEPLOYMENT_TARGET=14.0 -DCMAKE_BUILD_TYPE=Release -DSDL_SHARED=OFF -DSDL_STATIC=ON -DSDL_TEST=OFF -DSDL_TESTS=OFF -DSDL_INSTALL=OFF -DSDL_METAL=ON -DCMAKE_C_FLAGS=-Werror=unguarded-availability-new
cmake --build "$out/sdl-build" --parallel 4
cmake -S "$out/sources/freetype-2.13.3" -B "$out/ft-build" -DCMAKE_SYSTEM_NAME=iOS -DCMAKE_OSX_SYSROOT="$sdk" -DCMAKE_OSX_ARCHITECTURES=arm64 -DCMAKE_OSX_DEPLOYMENT_TARGET=14.0 -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=OFF -DFT_DISABLE_HARFBUZZ=TRUE -DFT_DISABLE_BZIP2=TRUE -DFT_DISABLE_PNG=TRUE -DFT_DISABLE_ZLIB=TRUE -DFT_DISABLE_BROTLI=TRUE
cmake --build "$out/ft-build" --parallel 4
python3 "$root/packaging/audit_ios_sdl_metal.py" "$out/sdl-build/libSDL2.a"
cp "$out/sdl-build/libSDL2.a" "$out/native/ios-arm64/libSDL2.a"
cp "$out/ft-build/libfreetype.a" "$out/native/ios-arm64/libfreetype.a"
xcrun clang -target arm64-apple-ios14.0 -isysroot "$sdk" -O2 -fobjc-arc -Werror=unguarded-availability-new -c "$root/ios/OpenRA.iOS/native/metric-kit/OpenRAMetricKit.m" -o "$out/native/metrickit.o"
xcrun libtool -static -o "$out/native/ios-arm64/libOpenRAMetricKit.a" "$out/native/metrickit.o"
