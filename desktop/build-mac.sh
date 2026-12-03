#!/usr/bin/env bash
# Builds Ostra.app for macOS: a self-contained app bundle that needs no .NET install to run.
#
#   ./build-mac.sh              # for this Mac (Apple Silicon or Intel)
#   ./build-mac.sh osx-x64      # for an Intel Mac, from any Mac
#   ./build-mac.sh osx-arm64    # for an Apple Silicon Mac, from any Mac
#   ./build-mac.sh universal    # for both, on a Mac with Xcode's command line tools (about twice the size)
#
# The result is publish/mac/Ostra.app. Drag it into Applications, or open it from Finder.
# It is signed ad hoc (no Apple developer account). If macOS still says it cannot be opened,
# right-click the app, choose Open, then Open again; this is needed once.
set -euo pipefail

cd "$(dirname "$0")"

RID="${1:-}"
if [[ -z "$RID" ]]; then
  case "$(uname -m)" in
    arm64) RID=osx-arm64 ;;
    x86_64) RID=osx-x64 ;;
    *) echo "Unknown Mac processor $(uname -m). Pass osx-arm64 or osx-x64." >&2; exit 1 ;;
  esac
fi

VERSION="${OSTRA_VERSION:-0.2.0}"
OUT="publish/mac"
BIN="$OUT/bin-$RID"
APP="$OUT/Ostra.app"

echo "Building Ostra $VERSION for $RID..."
rm -rf "$OUT/bin-"* "$APP"

publish() { # runtime id, output folder
  dotnet publish src/Ostra.Desktop -c Release -r "$1" --self-contained true \
    -p:UseAppHost=true -p:Version="$VERSION" -o "$2"
}

mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
if [[ "$RID" == universal ]]; then
  # .NET's own libraries differ per processor, so lipo cannot merge two builds into one folder. Both are
  # kept side by side, and a small launcher, merged with lipo, starts the one for this Mac.
  publish osx-arm64 "$APP/Contents/Resources/arm64"
  publish osx-x64 "$APP/Contents/Resources/x86_64"
  mkdir -p "$BIN"
  cat > "$BIN/launcher.c" <<'C'
#include <libgen.h>
#include <mach-o/dyld.h>
#include <stdint.h>
#include <stdio.h>
#include <unistd.h>

#ifdef __arm64__
#define ARCH "arm64"
#else
#define ARCH "x86_64"
#endif

int main(int argc, char **argv) {
    char self[4096], target[4300];
    uint32_t size = sizeof self;
    if (_NSGetExecutablePath(self, &size) != 0) return 1;
    snprintf(target, sizeof target, "%s/../Resources/" ARCH "/Ostra", dirname(self));
    argv[0] = target;
    execv(target, argv);
    perror("Ostra");
    return 1;
}
C
  for a in arm64 x86_64; do
    clang -arch "$a" -mmacosx-version-min=11.0 -O2 -o "$BIN/launcher-$a" "$BIN/launcher.c"
  done
  lipo -create "$BIN/launcher-arm64" "$BIN/launcher-x86_64" -output "$APP/Contents/MacOS/Ostra"
else
  publish "$RID" "$BIN"
  cp -R "$BIN"/. "$APP/Contents/MacOS/"
fi
chmod +x "$APP/Contents/MacOS/Ostra"

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>Ostra</string>
  <key>CFBundleDisplayName</key><string>Ostra</string>
  <key>CFBundleIdentifier</key><string>app.ostra.desktop</string>
  <key>CFBundleExecutable</key><string>Ostra</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleVersion</key><string>$VERSION</string>
  <key>CFBundleIconFile</key><string>Ostra.icns</string>
  <key>LSMinimumSystemVersion</key><string>11.0</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.finance</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSPrincipalClass</key><string>NSApplication</string>
</dict>
</plist>
PLIST

# App icon: the Icon Composer document if there is one (see assets/icon/ICON-COMPOSER.md),
# otherwise an .icns made from assets/logo/ostra-1024.png.
ICON_DOC="../assets/icon/Ostra.icon"
ICON_PNG="../assets/logo/ostra-1024.png"
if [[ -d "$ICON_DOC" ]] && xcrun --find actool >/dev/null 2>&1; then
  # Writes Assets.car (the layered icon) and Ostra.icns (for older macOS).
  # actool needs absolute paths.
  if ! LOG=$(xcrun actool "$PWD/$ICON_DOC" --compile "$PWD/$APP/Contents/Resources" --app-icon Ostra \
    --platform macosx --minimum-deployment-target 11.0 \
    --output-partial-info-plist "$PWD/$OUT/icon.plist" --errors --warnings 2>&1); then
    echo "$LOG" >&2
    exit 1
  fi
  rm -f "$OUT/icon.plist"
  /usr/libexec/PlistBuddy -c "Add :CFBundleIconName string Ostra" "$APP/Contents/Info.plist"
  echo "Icon: compiled from Ostra.icon."
elif [[ -f "$ICON_PNG" ]] && command -v iconutil >/dev/null; then
  SET="$OUT/Ostra.iconset"
  rm -rf "$SET" && mkdir -p "$SET"
  for s in 16 32 128 256 512; do
    sips -z $s $s "$ICON_PNG" --out "$SET/icon_${s}x${s}.png" >/dev/null
    sips -z $((s*2)) $((s*2)) "$ICON_PNG" --out "$SET/icon_${s}x${s}@2x.png" >/dev/null
  done
  iconutil -c icns "$SET" -o "$APP/Contents/Resources/Ostra.icns"
  rm -rf "$SET"
fi

# Ad hoc signature, so Apple Silicon Macs will run it. Only possible on a Mac.
if command -v codesign >/dev/null; then
  xattr -cr "$APP" 2>/dev/null || true
  codesign --force --deep --sign - "$APP"
  echo "Signed ad hoc."
else
  echo "Not on a Mac: the bundle is built but not signed. Run this script on the Mac to sign it." >&2
fi

rm -rf "$BIN"
echo "Done: $(pwd)/$APP"
