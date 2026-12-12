#!/bin/bash
# Builds the macOS trackpad-gesture plugin (arm64) into the Unity project (gitignored folder).
#
#   bash tools/build_native_mac.sh
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/unity/Assets/Plugins/Hussars/macOS"
mkdir -p "$OUT"
clang -dynamiclib -arch arm64 -fobjc-arc -O2 -mmacosx-version-min=12.0 \
  -framework Cocoa -install_name @rpath/libHussarsGestures.dylib \
  -o "$OUT/libHussarsGestures.dylib" "$ROOT/tools/native/HussarsGestures.m"
echo "Built $OUT/libHussarsGestures.dylib"
