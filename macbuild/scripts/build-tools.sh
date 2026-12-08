#!/bin/bash
# 編譯 Mac 版內建工具（arm64、macOS 14 以上、LGPL）：
#   ffmpeg / ffprobe（libmp3lame、libopus、libvpx、libsvtav1、libwebp、VideoToolbox）與 cwebp。
# 全部靜態連結，只依賴系統程式庫，任何 Apple 晶片 Mac 都能跑。
set -euo pipefail
M="$(cd "$(dirname "$0")/.." && pwd)"
SRC="$M/src"; WORK="$M/work"; PREFIX="$M/prefix"; OUT="$M/tools"
P=~/Documents/Ai共用資料夾/監視網頁/progress.py
JOB=formatwheel-mac-bundle
say() { echo "== $*"; python3 "$P" log "$JOB" "$*" >/dev/null 2>&1 || true; }

export MACOSX_DEPLOYMENT_TARGET=14.0
export CFLAGS="-arch arm64 -mmacosx-version-min=14.0 -O2"
export CXXFLAGS="$CFLAGS"
export LDFLAGS="-arch arm64 -mmacosx-version-min=14.0"
export PKG_CONFIG_LIBDIR="$PREFIX/lib/pkgconfig"   # 只看自己編的，不碰 Homebrew
export PKG_CONFIG_PATH="$PKG_CONFIG_LIBDIR"
export PATH="/opt/homebrew/bin:/usr/bin:/bin:/usr/sbin:/sbin"
J=$(sysctl -n hw.ncpu)

mkdir -p "$WORK" "$PREFIX" "$OUT"
unpack() { rm -rf "$WORK/$2"; mkdir -p "$WORK/$2"; tar -xf "$SRC/$1" -C "$WORK/$2" --strip-components 1; cd "$WORK/$2"; }

say "編譯 LAME（MP3）"
unpack lame-4.0.tar.gz lame
./configure --prefix="$PREFIX" --disable-shared --enable-static --disable-frontend --disable-decoder >/dev/null
make -j$J >/dev/null && make install >/dev/null

say "編譯 Opus"
unpack opus-1.6.1.tar.gz opus
./configure --prefix="$PREFIX" --disable-shared --enable-static --disable-doc --disable-extra-programs >/dev/null
make -j$J >/dev/null && make install >/dev/null

say "編譯 libvpx（WebM／VP9）"
unpack libvpx-1.17.0.tar.gz libvpx
./configure --prefix="$PREFIX" --target=arm64-darwin23-gcc --disable-shared --enable-static --enable-pic \
  --disable-examples --disable-tools --disable-docs --disable-unit-tests --enable-vp9-highbitdepth >/dev/null
make -j$J >/dev/null && make install >/dev/null

say "編譯 SVT-AV1（AVIF）"
unpack SVT-AV1-v4.3.0.tar.bz2 svtav1
cmake -S . -B b -G "Unix Makefiles" -DCMAKE_INSTALL_PREFIX="$PREFIX" -DCMAKE_BUILD_TYPE=Release \
  -DBUILD_SHARED_LIBS=OFF -DBUILD_APPS=OFF -DBUILD_TESTING=OFF -DCMAKE_OSX_ARCHITECTURES=arm64 \
  -DCMAKE_OSX_DEPLOYMENT_TARGET=14.0 >/dev/null
cmake --build b -j$J >/dev/null && cmake --install b >/dev/null

say "編譯 libpng（cwebp 讀 PNG 用）"
unpack libpng-1.6.59.tar.xz libpng
./configure --prefix="$PREFIX" --disable-shared --enable-static >/dev/null
make -j$J >/dev/null && make install >/dev/null

say "編譯 libwebp 與 cwebp"
unpack libwebp-1.6.0.tar.gz libwebp
cmake -S . -B b -G "Unix Makefiles" -DCMAKE_INSTALL_PREFIX="$PREFIX" -DCMAKE_BUILD_TYPE=Release \
  -DBUILD_SHARED_LIBS=OFF -DCMAKE_OSX_ARCHITECTURES=arm64 -DCMAKE_OSX_DEPLOYMENT_TARGET=14.0 \
  -DCMAKE_PREFIX_PATH="$PREFIX" -DCMAKE_FIND_ROOT_PATH="$PREFIX;/Library/Developer/CommandLineTools/SDKs/MacOSX.sdk" \
  -DWEBP_BUILD_CWEBP=ON -DWEBP_BUILD_DWEBP=OFF -DWEBP_BUILD_GIF2WEBP=OFF -DWEBP_BUILD_IMG2WEBP=OFF \
  -DWEBP_BUILD_VWEBP=OFF -DWEBP_BUILD_WEBPINFO=OFF -DWEBP_BUILD_WEBPMUX=OFF -DWEBP_BUILD_EXTRAS=OFF \
  -DWEBP_BUILD_ANIM_UTILS=OFF -DCMAKE_DISABLE_FIND_PACKAGE_JPEG=ON -DCMAKE_DISABLE_FIND_PACKAGE_TIFF=ON \
  -DCMAKE_DISABLE_FIND_PACKAGE_GIF=ON -DPNG_LIBRARY="$PREFIX/lib/libpng16.a" -DPNG_PNG_INCLUDE_DIR="$PREFIX/include" >/dev/null
cmake --build b -j$J >/dev/null && cmake --install b >/dev/null
cp b/cwebp "$OUT/cwebp"

say "編譯 FFmpeg 9.1（LGPL）"
unpack ffmpeg-9.1.tar.xz ffmpeg
./configure --prefix="$PREFIX" --arch=arm64 --target-os=darwin --cc=clang \
  --extra-cflags="$CFLAGS -I$PREFIX/include" --extra-ldflags="$LDFLAGS -L$PREFIX/lib" \
  --pkg-config-flags=--static --disable-shared --enable-static --extra-libs=-liconv \
  --disable-autodetect --enable-videotoolbox --enable-audiotoolbox --enable-zlib --enable-bzlib --enable-iconv \
  --enable-libmp3lame --enable-libopus --enable-libvpx --enable-libsvtav1 --enable-libwebp \
  --disable-ffplay --disable-doc --disable-network --disable-debug >/dev/null
make -j$J >/dev/null
cp ffmpeg ffprobe "$OUT/"
strip -x "$OUT"/ffmpeg "$OUT"/ffprobe "$OUT"/cwebp
cp COPYING.LGPLv2.1 "$OUT/FFmpeg-LICENSE.txt"
say "工具編譯完成"
