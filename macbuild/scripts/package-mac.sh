#!/bin/bash
# 把 Mac 繁體中文版打包成「下載就能用」的 DMG（Apple 晶片）：
#   FormatWheel.app/Contents/Helpers/      ffmpeg、ffprobe、cwebp（自己編的 LGPL 版）
#   FormatWheel.app/Contents/Library/      LibreOffice.app（官方原檔，保留官方簽名）
set -euo pipefail
R="$(cd "$(dirname "$(realpath "$0")")/../.." && pwd)"
M="$R/macbuild"; MAC="$R/mac"
VERSION=$(/usr/libexec/PlistBuddy -c "Print CFBundleShortVersionString" "$MAC/Resources/Info.plist")
NAME="FormatWheel-Mac-zh-TW-$VERSION-AppleSilicon"

(cd "$MAC" && ./build.sh)
APP="$M/stage/FormatWheel.app"
rm -rf "$M/stage" && mkdir -p "$M/stage"
ditto "$MAC/build/FormatWheel.app" "$APP"

mkdir -p "$APP/Contents/Helpers" "$APP/Contents/Library"
for t in ffmpeg ffprobe cwebp; do
  cp "$M/tools/$t" "$APP/Contents/Helpers/$t"
  codesign --force --sign - --identifier "com.formatwheel.app.$t" "$APP/Contents/Helpers/$t"
done
ditto "$M/LibreOffice.app" "$APP/Contents/Library/LibreOffice.app"
codesign --force --sign - "$APP"          # 不加 --deep，LibreOffice 保留官方簽名
codesign --verify --strict "$APP" && echo "簽名驗證 OK"

# 授權與原始碼
mkdir -p "$M/stage/原始碼"
cp "$M/src/"*.tar.* "$M/stage/原始碼/"
cp "$R/發佈文件/Mac/"*.txt "$R/發佈文件/原作授權（MIT）.txt" "$M/stage/"
cp "$M/tools/FFmpeg-LICENSE.txt" "$M/stage/原始碼/"
ln -s /Applications "$M/stage/Applications"

mkdir -p "$R/交付"
rm -f "$R/交付/$NAME.dmg"
hdiutil create -volname "格式輪盤 $VERSION" -srcfolder "$M/stage" -ov -format ULFO "$R/交付/$NAME.dmg" >/dev/null
ls -lh "$R/交付/$NAME.dmg"
