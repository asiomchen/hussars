#!/usr/bin/env python3
"""Inventory of the shipped GUI scripts: files, hotkeys, shortcuts, locale keys and image names.

A read-only working aid for writing docs/ui/*.md and docs/behavior/*.md. It reads the user's own
Cossacks 3 install and writes a plain text report; nothing from the game is copied into the repo.

Usage (from tools/research):
    uv run gui_inventory.py                       # uses COSSACKS3_PATH or the default Mac Steam path
    uv run gui_inventory.py "D:/SteamLibrary/steamapps/common/Cossacks 3"
    uv run gui_inventory.py --out ../../.artifacts/gui-inventory.txt

Sections:
  files            every data/gui/**/*.inc with size and line count
  hotkeys.cfg      Key -> Action entries (default gameplay bindings)
  shortcuts        RegisterGUIShortcut* calls: name, key, filter, event, handler
  locale keys      GetLocaleTableListItemByID('table', 'key') grouped by file
  image names      quoted material names that look like HUD atlases (hud.*, icons.*, unitpanel.*, btn.*, ...)
"""

import argparse
import os
import re
import sys
from collections import defaultdict
from pathlib import Path

DEFAULT = Path("~/Library/Application Support/Steam/steamapps/common/Cossacks 3").expanduser()

SHORTCUT_RE = re.compile(r"RegisterGUIShortcut\w*\s*\(([^;]*)\)\s*;")
LOCALE_RE = re.compile(r"GetLocaleTableListItemByID\s*\(\s*'([^']+)'\s*,\s*'([^']+)'")
IMAGE_RE = re.compile(r"'((?:hud|icons|unitpanel|btn|tex\d+|sign|minimap|hint|res|bld|unit|upg|defence|weapon|control)[A-Za-z0-9_.%+-]*)'")
HOTKEY_FIELD = re.compile(r"^\s*(Key|Action)\s*=\s*(.*?)\s*$")


def q(value: str) -> str:
    """Shorten quoted argument values for a readable table."""
    return value.strip().strip("'\"")


def shortcut_rows(path: Path):
    rows = []
    for text in path.read_text(encoding="cp1251", errors="replace").splitlines():
        for m in SHORTCUT_RE.finditer(text):
            args = [a.strip() for a in m.group(1).split(",")]
            if len(args) < 7:
                continue  # a multi-line or generated call; the literal call pattern covers the rest
            rows.append((args[1].strip("'\""), args[2].strip("'\""), args[3].strip("'\""), args[4].strip("'\""), args[5].strip("'\"")))
    return rows


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("game", nargs="?", default=os.environ.get("COSSACKS3_PATH", str(DEFAULT)))
    ap.add_argument("--out", help="write the report to this file instead of stdout")
    args = ap.parse_args()

    data = Path(args.game).expanduser() / "data"
    if not (data / "gui" / "menu.inc").is_dir():
        print(f"Not a Cossacks 3 install: {data}", file=sys.stderr)
        return 1

    out = []

    def line(s: str = ""):
        out.append(s)

    files = sorted(p for p in (data / "gui").rglob("*.inc") if p.is_file())
    line("GUI SCRIPT FILES")
    line(f"{'file':<58}{'lines':>7}{'bytes':>9}")
    for p in files:
        rel = p.relative_to(data).as_posix()
        raw = p.read_bytes()
        line(f"{rel:<58}{raw.count(b'\\n') + 1:>7}{len(raw):>9}")

    # hotkeys.cfg
    hk = data / "game" / "var" / "hotkeys.cfg"
    if hk.exists():
        line()
        line("HOTKEYS.CFG")
        line(f"{'key':<16}action")
        key, action = None, None
        for raw in hk.read_text(encoding="cp1251", errors="replace").splitlines():
            m = HOTKEY_FIELD.match(raw)
            if not m:
                continue
            if m.group(1) == "Key":
                if key is not None and (key or action):
                    line(f"{key:<16}{action}")
                key, action = m.group(2), ""
            elif m.group(1) == "Action":
                action = m.group(2)
        if key is not None and (key or action):
            line(f"{key:<16}{action}")

    # RegisterGUIShortcut calls
    line()
    line("REGISTERED GUI SHORTCUTS")
    line(f"{'file':<40}{'name':<26}{'key':<20}{'filter':<14}{'event':<10}handler")
    for p in files:
        rel = p.relative_to(data).as_posix()
        for name, key, flt, event, handler in shortcut_rows(p):
            line(f"{rel:<40}{name:<26}{key:<20}{flt:<14}{event:<10}{handler}")

    # locale keys per file
    line()
    line("LOCALE KEYS USED (GetLocaleTableListItemByID)")
    locale_by_file = defaultdict(set)
    for p in files:
        text = p.read_text(encoding="cp1251", errors="replace")
        for table, key in LOCALE_RE.findall(text):
            locale_by_file[(p.relative_to(data).as_posix(), table)].add(key)
    for (rel, table), keys in sorted(locale_by_file.items()):
        line(f"[{rel}] {table}: {len(keys)} keys")
        line("  " + ", ".join(sorted(keys)))

    # image/material names per file
    line()
    line("IMAGE / MATERIAL NAMES")
    images_by_file = defaultdict(set)
    for p in files:
        text = p.read_text(encoding="cp1251", errors="replace")
        for name in IMAGE_RE.findall(text):
            images_by_file[p.relative_to(data).as_posix()].add(name)
    for rel, names in sorted(images_by_file.items()):
        line(f"[{rel}] {len(names)} names")
        line("  " + ", ".join(sorted(names)))

    report = "\n".join(out) + "\n"
    if args.out:
        dest = Path(args.out)
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_text(report, encoding="utf-8")
        print(f"Wrote {dest} ({len(report)} chars)")
    else:
        sys.stdout.write(report)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
