#!/usr/bin/env bash
# Builds Ostra.app for macOS: a self-contained app bundle that needs no .NET install to run.
#
#   ./build-mac.sh              # for this Mac (Apple Silicon or Intel)
#   ./build-mac.sh osx-x64      # for an Intel Mac, from any Mac
#   ./build-mac.sh osx-arm64    # for an Apple Silicon Mac, from any Mac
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
rm -rf "$BIN" "$APP"
dotnet publish src/Varavu.Desktop -c Release -r "$RID" --self-contained true \
  -p:UseAppHost=true -p:Version="$VERSION" -o "$BIN"

mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -R "$BIN"/. "$APP/Contents/MacOS/"
chmod +x "$APP/Contents/MacOS/Varavu"

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>Ostra</string>
  <key>CFBundleDisplayName</key><string>Ostra</string>
  <key>CFBundleIdentifier</key><string>app.ostra.desktop</string>
  <key>CFBundleExecutable</key><string>Varavu</string>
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

# App icon, if a 1024x1024 PNG has been added to assets/logo/ostra-1024.png.
ICON_PNG="../assets/logo/ostra-1024.png"
if [[ -f "$ICON_PNG" ]] && command -v iconutil >/dev/null; then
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
