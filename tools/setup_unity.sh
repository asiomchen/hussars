#!/bin/bash
# One-time Unity setup, headless: builds the engine DLLs, installs the DOTS/URP
# packages, creates the URP pipeline asset and the boot scene. Close the project in Unity first.
#
#   bash tools/setup_unity.sh
#
# Optional: UNITY_PATH=/path/to/Unity.app/Contents/MacOS/Unity
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PROJECT="$ROOT/unity"
mkdir -p "$ROOT/build"

UNITY="${UNITY_PATH:-}"
if [ -z "$UNITY" ]; then
  UNITY="$(ls -d /Applications/Unity/Hub/Editor/6000.7*/Unity.app/Contents/MacOS/Unity 2>/dev/null | sort -V | tail -1 || true)"
fi
if [ -z "$UNITY" ] || [ ! -x "$UNITY" ]; then
  echo "Unity 6.7 (6000.7.x) not found. Install it with Unity Hub, or set UNITY_PATH." >&2
  exit 1
fi
VERSION="$(basename "$(dirname "$(dirname "$(dirname "$(dirname "$UNITY")")")")")"
echo "Using Unity $VERSION"

# The project is open only if a running process holds the lock file. A file left
# behind by a crashed or failed batch run is harmless; Unity reuses it.
LOCK="$PROJECT/Temp/UnityLockfile"
if [ -f "$LOCK" ] && lsof "$LOCK" >/dev/null 2>&1; then
  echo "The project is open in a running Unity editor:" >&2
  lsof "$LOCK" >&2
  echo "Save and close that editor, then run again." >&2
  exit 1
fi

# Point the project at the installed editor version (the repo's first guess was 6000.7.0f1).
if [[ "$VERSION" == 6000.7.* ]]; then
  printf 'm_EditorVersion: %s\n' "$VERSION" > "$PROJECT/ProjectSettings/ProjectVersion.txt"
fi

echo "== 1/4 Engine libraries (dotnet)"
dotnet build "$ROOT/Hussars.slnx" -c Release

echo "== 2/4 Installing packages (first run downloads a lot; can take several minutes)"
# No -quit: package installs are asynchronous; the method exits the editor itself.
if ! "$UNITY" -batchmode -nographics -projectPath "$PROJECT" \
      -executeMethod Hussars.EditorTools.HussarsSetup.InstallPackagesBatch \
      -logFile "$ROOT/build/unity-setup-packages.log"; then
  echo "Package install failed. Last lines of build/unity-setup-packages.log:" >&2
  tail -40 "$ROOT/build/unity-setup-packages.log" >&2
  exit 1
fi
grep "\[Hussars\]" "$ROOT/build/unity-setup-packages.log" || true

echo "== 3/4 Configuring the URP render pipeline"
if ! "$UNITY" -batchmode -nographics -quit -projectPath "$PROJECT" \
      -executeMethod Hussars.EditorTools.HussarsSetup.ConfigureUrpBatch \
      -logFile "$ROOT/build/unity-setup-urp.log"; then
  echo "URP setup failed. Last lines of build/unity-setup-urp.log:" >&2
  tail -40 "$ROOT/build/unity-setup-urp.log" >&2
  exit 1
fi
grep "\[Hussars\]" "$ROOT/build/unity-setup-urp.log" || true

echo "== 4/4 Creating the boot scene"
if ! "$UNITY" -batchmode -nographics -quit -projectPath "$PROJECT" \
      -executeMethod Hussars.EditorTools.HussarsSetup.CreateBootSceneBatch \
      -logFile "$ROOT/build/unity-setup-scene.log"; then
  echo "Scene creation failed. Last lines of build/unity-setup-scene.log:" >&2
  tail -40 "$ROOT/build/unity-setup-scene.log" >&2
  exit 1
fi
grep "\[Hussars\]" "$ROOT/build/unity-setup-scene.log" || true

echo
echo "Unity setup done. Next: bash tools/build_mac.sh"
