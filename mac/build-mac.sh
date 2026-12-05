#!/bin/bash
# QRiFi – macOS build: Apple Silicon app (arm64), .dmg (drag & drop install),
#         .pkg for MDM and .zip
# Copyright © 2026 René Leitner
# SPDX-License-Identifier: Apache-2.0 OR MIT
#
# Requirements: macOS 13+ with Xcode Command Line Tools  (xcode-select --install)
#
# Usage:
#   ./build-mac.sh
#       -> ad-hoc signed (free). Fine for MDM rollout of the .pkg.
#
#   SIGN_ID="Developer ID Application: Name (TEAMID)" \
#   INSTALLER_SIGN_ID="Developer ID Installer: Name (TEAMID)" \
#   NOTARY_PROFILE="qrifi-notary" ./build-mac.sh
#       -> signed with Apple Developer ID + notarized (no Gatekeeper warning anywhere).
#          Create the notary profile once with:
#          xcrun notarytool store-credentials qrifi-notary --apple-id ... --team-id ...
#
#   SKIP_DMG_LAYOUT=1 ./build-mac.sh
#       -> DMG without Finder window layout (for headless/CI builds without GUI session)
#
# On the first run macOS asks whether Terminal may control the Finder
# (needed to arrange the DMG window) – please allow.
#
# Output: dist/QRiFi-<version>.dmg, dist/QRiFi-<version>.pkg, dist/QRiFi-<version>-macOS.zip

set -euo pipefail
cd "$(dirname "$0")"

APP_NAME="QRiFi"
VERSION="1.2.0"
BUILD_NUMBER="${BUILD_NUMBER:-1}"
BUNDLE_ID="${BUNDLE_ID:-com.reneleitner.qrifi}"
MIN_MACOS="13.0"
SIGN_ID="${SIGN_ID:--}"                    # "-" = ad-hoc
INSTALLER_SIGN_ID="${INSTALLER_SIGN_ID:-}"
NOTARY_PROFILE="${NOTARY_PROFILE:-}"
COPYRIGHT="Copyright © 2026 René Leitner"

BUILD_DIR="build"
DIST="dist"
APP="$BUILD_DIR/$APP_NAME.app"
ZIP="$DIST/$APP_NAME-$VERSION-macOS.zip"
PKG="$DIST/$APP_NAME-$VERSION.pkg"
DMG="$DIST/$APP_NAME-$VERSION.dmg"
VOL_NAME="$APP_NAME"
SKIP_DMG_LAYOUT="${SKIP_DMG_LAYOUT:-}"

rm -rf "$BUILD_DIR"
mkdir -p "$BUILD_DIR" "$DIST"
rm -f "$ZIP" "$PKG" "$DMG"

echo "==> Compiling (arm64 / Apple Silicon)"
SDK="$(xcrun --show-sdk-path --sdk macosx)"
xcrun swiftc -O -parse-as-library \
    -target "arm64-apple-macos$MIN_MACOS" -sdk "$SDK" \
    QRiFi.swift -o "$BUILD_DIR/$APP_NAME-arm64"

echo "==> Self-test (QR codes must match tests/vectors.txt, translations complete)"
if [ "$(uname -m)" = "arm64" ]; then
    "$BUILD_DIR/$APP_NAME-arm64" --selftest ../tests/vectors.txt
else
    echo "   Skipped: this Mac is not Apple Silicon."
fi

echo "==> Creating app bundle"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BUILD_DIR/$APP_NAME-arm64" "$APP/Contents/MacOS/$APP_NAME"
cp QRiFi.icns "$APP/Contents/Resources/QRiFi.icns"
printf 'APPL????' > "$APP/Contents/PkgInfo"

cat > "$APP/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleDevelopmentRegion</key>     <string>en</string>
    <key>CFBundleExecutable</key>            <string>$APP_NAME</string>
    <key>CFBundleIconFile</key>              <string>QRiFi</string>
    <key>CFBundleIdentifier</key>            <string>$BUNDLE_ID</string>
    <key>CFBundleInfoDictionaryVersion</key> <string>6.0</string>
    <key>CFBundleName</key>                  <string>$APP_NAME</string>
    <key>CFBundleDisplayName</key>           <string>$APP_NAME</string>
    <key>CFBundlePackageType</key>           <string>APPL</string>
    <key>CFBundleShortVersionString</key>    <string>$VERSION</string>
    <key>CFBundleVersion</key>               <string>$BUILD_NUMBER</string>
    <key>CFBundleLocalizations</key>
    <array>
        <string>cs</string><string>da</string><string>de</string><string>en</string><string>es</string><string>fr</string><string>it</string><string>nl</string><string>nb</string><string>pl</string>
        <string>pt</string><string>fi</string><string>sv</string><string>tr</string><string>el</string><string>ru</string><string>uk</string><string>ja</string><string>ko</string><string>zh-Hans</string>
    </array>
    <key>LSApplicationCategoryType</key>     <string>public.app-category.utilities</string>
    <key>LSMinimumSystemVersion</key>        <string>$MIN_MACOS</string>
    <key>LSArchitecturePriority</key>        <array><string>arm64</string></array>
    <key>NSHighResolutionCapable</key>       <true/>
    <key>NSHumanReadableCopyright</key>      <string>$COPYRIGHT</string>
    <key>NSPrincipalClass</key>              <string>NSApplication</string>
</dict>
</plist>
EOF
plutil -lint "$APP/Contents/Info.plist"

echo "==> Signing app ($SIGN_ID)"
if [ "$SIGN_ID" = "-" ]; then
    codesign --force --sign - "$APP"
else
    codesign --force --options runtime --timestamp --sign "$SIGN_ID" "$APP"
fi
codesign --verify --strict --verbose=2 "$APP"

echo "==> Creating ZIP"
ditto -c -k --keepParent "$APP" "$ZIP"

if [ -n "$NOTARY_PROFILE" ] && [ "$SIGN_ID" != "-" ]; then
    echo "==> Notarizing app"
    xcrun notarytool submit "$ZIP" --keychain-profile "$NOTARY_PROFILE" --wait
    xcrun stapler staple "$APP"
    rm -f "$ZIP"
    ditto -c -k --keepParent "$APP" "$ZIP"
fi

echo "==> Creating DMG (drag & drop to Applications)"
DMG_SRC="$BUILD_DIR/dmg"
RW_DMG="$BUILD_DIR/$APP_NAME-rw.dmg"
mkdir -p "$DMG_SRC/.background"
ditto "$APP" "$DMG_SRC/$APP_NAME.app"
ln -s /Applications "$DMG_SRC/Applications"
# Retina-capable background (1x + 2x in one TIFF)
tiffutil -cathidpicheck dmg-background.png "dmg-background@2x.png" -out "$DMG_SRC/.background/background.tiff" >/dev/null
cp QRiFi.icns "$DMG_SRC/.VolumeIcon.icns"

# Unmount a leftover volume with the same name
if [ -d "/Volumes/$VOL_NAME" ]; then hdiutil detach "/Volumes/$VOL_NAME" -force >/dev/null || true; fi

hdiutil create -srcfolder "$DMG_SRC" -volname "$VOL_NAME" -fs HFS+ \
    -format UDRW -size 60m "$RW_DMG" >/dev/null
DEVICE="$(hdiutil attach -readwrite -noverify -noautoopen "$RW_DMG" | awk '/^\/dev\// && !found {print $1; found=1}')"
MOUNT="/Volumes/$VOL_NAME"

# Volume icon (SetFile is part of the Xcode Command Line Tools)
if command -v SetFile >/dev/null 2>&1; then SetFile -a C "$MOUNT" || true; fi

if [ -z "$SKIP_DMG_LAYOUT" ]; then
    # Arrange the Finder window: 600x400, background, icons left/right of the arrow
    if ! osascript <<EOF
tell application "Finder"
    tell disk "$VOL_NAME"
        open
        set current view of container window to icon view
        set toolbar visible of container window to false
        set statusbar visible of container window to false
        set the bounds of container window to {200, 120, 800, 548}
        set viewOptions to the icon view options of container window
        set arrangement of viewOptions to not arranged
        set icon size of viewOptions to 128
        set text size of viewOptions to 13
        set background picture of viewOptions to file ".background:background.tiff"
        set position of item "$APP_NAME.app" of container window to {160, 190}
        set position of item "Applications" of container window to {440, 190}
        close
        open
        update without registering applications
        delay 2
        close
    end tell
end tell
EOF
    then
        echo "   Warning: Finder layout could not be applied (no GUI session or permission denied)."
        echo "            The DMG works anyway, just without the arranged window."
    fi
fi

chmod -Rf go-w "$MOUNT" || true
sync
for i in 1 2 3 4 5; do
    if hdiutil detach "$DEVICE" >/dev/null 2>&1; then break; fi
    sleep 2
    if [ "$i" = 5 ]; then hdiutil detach "$DEVICE" -force >/dev/null; fi
done

hdiutil convert "$RW_DMG" -format UDZO -imagekey zlib-level=9 -o "$DMG" >/dev/null
rm -f "$RW_DMG"

if [ "$SIGN_ID" != "-" ]; then
    codesign --force --timestamp --sign "$SIGN_ID" "$DMG"
    if [ -n "$NOTARY_PROFILE" ]; then
        echo "==> Notarizing DMG"
        xcrun notarytool submit "$DMG" --keychain-profile "$NOTARY_PROFILE" --wait
        xcrun stapler staple "$DMG"
    fi
fi
hdiutil verify "$DMG" >/dev/null && echo "   DMG verified"

echo "==> Creating PKG (installs to /Applications)"
PKGROOT="$BUILD_DIR/pkgroot"
mkdir -p "$PKGROOT/Applications"
ditto "$APP" "$PKGROOT/Applications/$APP_NAME.app"
pkgbuild --analyze --root "$PKGROOT" "$BUILD_DIR/component.plist"
# Always install to /Applications, even if a copy of the app exists elsewhere
plutil -replace 0.BundleIsRelocatable -bool NO "$BUILD_DIR/component.plist"

PKG_ARGS=(--root "$PKGROOT" --component-plist "$BUILD_DIR/component.plist"
          --identifier "$BUNDLE_ID.pkg" --version "$VERSION" --install-location /)
if [ -n "$INSTALLER_SIGN_ID" ]; then
    PKG_ARGS+=(--sign "$INSTALLER_SIGN_ID" --timestamp)
fi
pkgbuild "${PKG_ARGS[@]}" "$PKG"

if [ -n "$NOTARY_PROFILE" ] && [ -n "$INSTALLER_SIGN_ID" ]; then
    echo "==> Notarizing PKG"
    xcrun notarytool submit "$PKG" --keychain-profile "$NOTARY_PROFILE" --wait
    xcrun stapler staple "$PKG"
fi

echo
echo "Done:"
echo "  $DMG   (drag & drop installation)"
echo "  $PKG   (MDM / silent installation)"
echo "  $ZIP"
