#!/usr/bin/env python3
"""List Cossacks 3 sound libraries (`data/sounds/*/*.snd`) and their clips.

Usage (from tools/research):
    uv run snd.py [root]                 # summary of every .snd in the install
    uv run snd.py units [root]           # full clip table of one library (units, interface, ambient)
    uv run snd.py --check [root]         # parse every .snd and verify every .ogg exists

Root defaults to COSSACKS3_PATH or the default Mac Steam path. Only reads.
`.ogg` files are standard Ogg Vorbis; `.snd` is struct text (docs/formats/sound.md).
"""
import os
import sys
from pathlib import Path

import structtext


def root_from(argv):
    for arg in argv:
        if arg.startswith("-"):
            continue
        if arg not in ("units", "interface", "ambient"):
            return Path(arg).expanduser()
    return Path(os.environ.get("COSSACKS3_PATH", structtext.DEFAULT)).expanduser()


def main(argv):
    root = root_from(argv)
    want = next((a for a in argv if a in ("units", "interface", "ambient")), None)
    check = "--check" in argv
    files = sorted((root / "data" / "sounds").rglob("*.snd"))
    if not files:
        print(f"no .snd files under {root / 'data' / 'sounds'}")
        return 1
    game = structtext.Game(root)
    bad = 0
    for path in files:
        if want and path.stem.lower() != want:
            continue
        clips = [(n, d) for n, d in game.sections(path) if d.get("Name") and d.get("Path")]
        missing = [d["Path"] for _, d in clips if not game.path(d["Path"]).exists()]
        bad += len(missing)
        print(f"{path.stem}: {len(clips)} clips" + (f", {len(missing)} missing" if missing else ""))
        for missing_path in missing:
            print("  missing:", missing_path)
        if want:
            for _, d in clips:
                print(f"  {d['Name']:<20} vol={d.get('DefVolume', '1'):<5} prio={d.get('DefPriority', '1000'):<6} "
                      f"{d.get('VolumeGroup', ''):<12} {d['Path']}")
    for warning in game.warnings:
        print("warning:", warning)
    return 1 if check and bad else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
