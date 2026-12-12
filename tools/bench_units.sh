#!/bin/bash
# P3 exit benchmark: builds a release macOS player (Mono, arm64) with 10,000 animated units and runs it:
# 4 s warm-up, then 10 s timed per view (RTS camera, whole army), then a close-up. Prints avg / p95 frame time; screenshots go to build/bench/shots.
# Needs the Cossacks 3 install (loaded at run time). Close the project in Unity first.
#
#   bash tools/bench_units.sh            (HUSSARS_BENCH_UNITS=10000 HUSSARS_BENCH_BUILDINGS=300 HUSSARS_BENCH_SECONDS=10 to change; HUSSARS_BENCH_VSYNC=1 for vsync on;
#                                         the buildings are a synthetic city of real building types across the army's field)
#   SKIP_BUILD=1 bash tools/bench_units.sh   re-run the last build
#
# Optional: UNITY_PATH=/path/to/Unity.app/Contents/MacOS/Unity
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/build/bench"
APP="$OUT/HussarsBench.app"
UNITY="${UNITY_PATH:-$(ls -d /Applications/Unity/Hub/Editor/6000.7*/Unity.app/Contents/MacOS/Unity 2>/dev/null | sort -V | tail -1 || true)}"
[ -x "$UNITY" ] || { echo "Unity 6.7 not found. Set UNITY_PATH." >&2; exit 1; }

if [ -z "${SKIP_BUILD:-}" ]; then
  dotnet build "$ROOT/Hussars.slnx" -c Release -v quiet -nologo
  mkdir -p "$OUT"
  rm -rf "$APP"
  # Rendering features need the URP asset; harmless if it exists already.
  "$UNITY" -batchmode -nographics -quit -projectPath "$ROOT/unity" \
    -executeMethod Hussars.EditorTools.HussarsSetup.ConfigureUrpBatch -logFile "$OUT/unity-urp.log" || { tail -30 "$OUT/unity-urp.log" >&2; exit 1; }
  # No -nographics: shaders are compiled for Metal.
  if ! "$UNITY" -batchmode -quit -projectPath "$ROOT/unity" \
        -executeMethod Hussars.EditorTools.BuildScript.BuildBench -logFile "$OUT/unity-build.log"; then
    echo "Bench build failed. Errors:" >&2
    grep -E "error|Exception" "$OUT/unity-build.log" | head -30 >&2
    exit 1
  fi
  codesign --force --deep --sign - "$APP"
fi

rm -rf "$OUT/shots" "$OUT/result.txt"
mkdir -p "$OUT/shots"
HUSSARS_BENCH_OUT="$OUT/result.txt" HUSSARS_BENCH_SHOTS="$OUT/shots" "$APP/Contents/MacOS/Hussars" -logFile "$OUT/player.log" || true
if [ ! -f "$OUT/result.txt" ]; then
  echo "The benchmark wrote no result. Player log tail:" >&2
  tail -30 "$OUT/player.log" >&2
  exit 1
fi
cat "$OUT/result.txt"
echo "Screenshots: $OUT/shots"
