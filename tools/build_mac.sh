#!/bin/bash
# Builds the engine libraries, builds the Unity app for Apple silicon, signs it,
# and checks that it is native arm64 with a valid signature.
#
#   bash tools/build_mac.sh
#
# Optional:
#   UNITY_PATH=/path/to/Unity.app/Contents/MacOS/Unity   (default: newest 6000.7.x in Unity Hub)
#   HUSSARS_SIGN_IDENTITY="Developer ID Application: Name (TEAMID)"  (default: ad-hoc "-")
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
APP="$ROOT/build/mac/Hussars.app"
LOG="$ROOT/build/unity-build.log"

UNITY="${UNITY_PATH:-}"
if [ -z "$UNITY" ]; then
  UNITY="$(ls -d /Applications/Unity/Hub/Editor/6000.7*/Unity.app/Contents/MacOS/Unity 2>/dev/null | sort -V | tail -1 || true)"
fi
if [ -z "$UNITY" ] || [ ! -x "$UNITY" ]; then
  echo "Unity 6.7 (6000.7.x) not found. Install it with Unity Hub, or set UNITY_PATH." >&2
  exit 1
fi

echo "== 1/5 Engine libraries (dotnet)"
dotnet build "$ROOT/Hussars.slnx" -c Release

echo "== 2/5 Native trackpad gestures"
bash "$ROOT/tools/build_native_mac.sh"

echo "== 3/5 Unity build ($UNITY)"
mkdir -p "$ROOT/build"
rm -rf "$APP"
if ! "$UNITY" -batchmode -nographics -quit \
      -projectPath "$ROOT/unity" \
      -executeMethod Hussars.EditorTools.BuildScript.BuildMac \
      -logFile "$LOG"; then
  echo "Unity build failed. Last lines of $LOG:" >&2
  tail -40 "$LOG" >&2
  exit 1
fi

echo "== 4/5 Signing"
IDENTITY="${HUSSARS_SIGN_IDENTITY:--}"
if [ "$IDENTITY" = "-" ]; then
  # Ad-hoc: runs on this Mac. Other Macs will warn until we sign with a Developer ID.
  codesign --force --deep --sign - "$APP"
else
  # Developer ID + hardened runtime (needed for notarization later).
  codesign --force --deep --options runtime \
    --entitlements "$ROOT/tools/hussars.entitlements" \
    --sign "$IDENTITY" "$APP"
fi

echo "== 5/5 Checks"
BIN="$APP/Contents/MacOS/Hussars"
ARCHS="$(lipo -archs "$BIN")"
echo "Architecture: $ARCHS"
if [ "$ARCHS" != "arm64" ]; then
  echo "Expected arm64 only." >&2
  exit 1
fi
codesign --verify --deep --strict "$APP" && echo "Signature: valid ($IDENTITY)"

echo
echo "Done: $APP"
echo "Run it with: open \"$APP\""
