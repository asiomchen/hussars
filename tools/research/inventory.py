#!/usr/bin/env python3
"""List what's inside your Cossacks 3 data folder: file types, counts and sizes.

Usage (from tools/research):
    uv run inventory.py                  # uses COSSACKS3_PATH or the default Mac Steam path
    uv run inventory.py "/path/to/Cossacks 3"

Only reads. Prints a table; nothing is copied or written.
"""

import os
import sys
from collections import defaultdict
from pathlib import Path

DEFAULT = Path("~/Library/Application Support/Steam/steamapps/common/Cossacks 3").expanduser()


def human(n: float) -> str:
    for unit in ("B", "KB", "MB", "GB"):
        if n < 1024:
            return f"{n:.1f} {unit}"
        n /= 1024
    return f"{n:.1f} TB"


def main() -> int:
    root = Path(sys.argv[1] if len(sys.argv) > 1 else os.environ.get("COSSACKS3_PATH", DEFAULT)).expanduser()
    data = root / "data"
    if not (data / "scripts" / "dmscript.global").exists():
        print(f"Not a Cossacks 3 install: {root}", file=sys.stderr)
        return 1

    by_ext = defaultdict(lambda: [0, 0])      # ext -> [count, bytes]
    by_dir = defaultdict(lambda: [0, 0])      # top-level folder -> [count, bytes]
    for path in data.rglob("*"):
        if not path.is_file():
            continue
        size = path.stat().st_size
        ext = path.suffix.lower() or "(none)"
        top = path.relative_to(data).parts[0]
        for table, key in ((by_ext, ext), (by_dir, top)):
            table[key][0] += 1
            table[key][1] += size

    total_files = sum(c for c, _ in by_ext.values())
    total_bytes = sum(b for _, b in by_ext.values())
    print(f"{root}\n{total_files} files, {human(total_bytes)} in data/\n")

    print(f"{'folder':<16}{'files':>8}{'size':>12}")
    for key, (count, size) in sorted(by_dir.items(), key=lambda kv: -kv[1][1]):
        print(f"{key:<16}{count:>8}{human(size):>12}")

    print(f"\n{'extension':<16}{'files':>8}{'size':>12}")
    for key, (count, size) in sorted(by_ext.items(), key=lambda kv: -kv[1][1]):
        print(f"{key:<16}{count:>8}{human(size):>12}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
