#!/bin/bash
# Builds and runs a visual check with bonmis1.map terrain, armies, scenery and buildings.
# HUSSARS_LANDSCAPE_MAP=random:<terrain>:<players>:<seed> (e.g. random:Islands:4:42) renders a freshly generated random map instead.
# The map and textures are read from the user's game install at runtime; none are copied into the repo.
# HUSSARS_LANDSCAPE_SEASON=Winter shows the winter terrain tiles and materials.
# HUSSARS_LANDSCAPE_SHOWCASE=<building type, e.g. dencen> (+ _YAW=degrees) puts one such building beside your army and writes it as focus.png.
# Debug: HUSSARS_LANDSCAPE_FOCUS=<object type, e.g. polcen> adds a close-up shot named focus.png;
#        HUSSARS_LANDSCAPE_DEBUG=1 logs texture and mesh details of buildings and dense scenery types.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/build/landscape"
APP="$OUT/HussarsLandscape.app"
UNITY="${UNITY_PATH:-$(ls -d /Applications/Unity/Hub/Editor/6000.7*/Unity.app/Contents/MacOS/Unity 2>/dev/null | sort -V | tail -1 || true)}"
[ -x "$UNITY" ] || { echo "Unity 6.7 not found. Set UNITY_PATH." >&2; exit 1; }

dotnet build "$ROOT/Hussars.slnx" -c Release -v quiet -nologo
mkdir -p "$OUT"
rm -rf "$APP"
if ! "$UNITY" -batchmode -projectPath "$ROOT/unity" \
      -executeMethod Hussars.EditorTools.BuildScript.BuildLandscape -logFile "$OUT/unity-build.log"; then
  echo "Landscape build failed:" >&2
  grep -E "error|Exception" "$OUT/unity-build.log" | tail -30 >&2
  exit 1
fi
codesign --force --deep --sign - "$APP"
rm -rf "$OUT/shots"
mkdir -p "$OUT/shots"
HUSSARS_LANDSCAPE_OUT="$OUT/shots" "$APP/Contents/MacOS/Hussars" -logFile "$OUT/player.log"
test -f "$OUT/shots/overview.png" && test -f "$OUT/shots/fog.png" && test -f "$OUT/shots/selection.png"
test -f "$OUT/shots/result.txt"
grep "\[Hussars\] landscape" "$OUT/player.log"
echo "Screenshots: $OUT/shots"
