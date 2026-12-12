#!/bin/bash
# P2 exit check, headless: builds the engine DLLs, then has Unity render a peasant, a musketeer,
# a hussar (with horse) and the Austrian town centre from your install into PNGs.
# Close the project in Unity first.
#
#   bash tools/preview_models.sh [output dir]      (default: build/preview; stays on your machine)
#
# Optional: UNITY_PATH=/path/to/Unity.app/Contents/MacOS/Unity
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$(mkdir -p "${1:-$ROOT/build/preview}" && cd "${1:-$ROOT/build/preview}" && pwd)"
UNITY="${UNITY_PATH:-$(ls -d /Applications/Unity/Hub/Editor/6000.7*/Unity.app/Contents/MacOS/Unity 2>/dev/null | sort -V | tail -1 || true)}"
[ -x "$UNITY" ] || { echo "Unity 6.7 not found. Set UNITY_PATH." >&2; exit 1; }

dotnet build "$ROOT/Hussars.slnx" -c Release -v quiet -nologo
# Rendering needs a GPU, so no -nographics.
if ! HUSSARS_PREVIEW_OUT="$OUT" "$UNITY" -batchmode -projectPath "$ROOT/unity" \
      -executeMethod Hussars.EditorTools.ModelPreview.RenderBatch -logFile "$ROOT/build/unity-preview.log"; then
  echo "Preview failed. Last lines of build/unity-preview.log:" >&2
  grep -E "error|Exception|\[Hussars\]" "$ROOT/build/unity-preview.log" | tail -30 >&2
  exit 1
fi
grep "\[Hussars\]" "$ROOT/build/unity-preview.log" || true
echo "Images: $OUT"
