#!/bin/bash
# P3 camera check, headless: builds the engine DLLs and the gesture plugin, then has Unity run scripted
# input through the RTS camera rig, check the maths and render screenshots. Close the project in Unity first.
#
#   bash tools/camera_demo.sh [output dir]      (default: build/camera)
#
# Optional: UNITY_PATH=/path/to/Unity.app/Contents/MacOS/Unity
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$(mkdir -p "${1:-$ROOT/build/camera}" && cd "${1:-$ROOT/build/camera}" && pwd)"
UNITY="${UNITY_PATH:-$(ls -d /Applications/Unity/Hub/Editor/6000.7*/Unity.app/Contents/MacOS/Unity 2>/dev/null | sort -V | tail -1 || true)}"
[ -x "$UNITY" ] || { echo "Unity 6.7 not found. Set UNITY_PATH." >&2; exit 1; }

dotnet build "$ROOT/Hussars.slnx" -c Release -v quiet -nologo
bash "$ROOT/tools/build_native_mac.sh"
# Rendering needs a GPU, so no -nographics.
if ! HUSSARS_CAMERA_OUT="$OUT" "$UNITY" -batchmode -projectPath "$ROOT/unity" \
      -executeMethod Hussars.EditorTools.CameraDemo.RenderBatch -logFile "$ROOT/build/unity-camera.log"; then
  echo "Camera demo failed. Last lines of build/unity-camera.log:" >&2
  grep -E "error|Exception|\[Hussars\]" "$ROOT/build/unity-camera.log" | tail -30 >&2
  exit 1
fi
grep "\[Hussars\]" "$ROOT/build/unity-camera.log" || true
echo "Images: $OUT"
