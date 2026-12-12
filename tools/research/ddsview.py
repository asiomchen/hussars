#!/usr/bin/env python3
"""Decode a DXT1/DXT3/DXT5 .dds (mip 0) to PNG: RGB, alpha as greyscale, and an alpha-tint composite. Stdlib only.

Usage (from tools/research):
    uv run ddsview.py <file.dds> --out <dir> [--tint r,g,b] [--scale N]

<file.dds> is a path, or relative to COSSACKS3_PATH (or the default Mac Steam path)/data.
Writes <dir>/<stem>_rgb.png, _alpha.png and _tint.png (lerp(rgb, rgb*tint, alpha); default tint 1,0,0, 0..1 floats
or 0..255 ints). Write outside the repo: the images are game content. --scale N keeps every Nth pixel.
Alpha meaning: see docs/formats/materials.md.
"""

import os
import struct
import sys
import zlib
from pathlib import Path

DEFAULT = Path("~/Library/Application Support/Steam/steamapps/common/Cossacks 3").expanduser()
ROOT = Path(os.environ.get("COSSACKS3_PATH", DEFAULT)).expanduser()


def rgb565(c):
    return (((c >> 11) & 31) * 255 // 31, ((c >> 5) & 63) * 255 // 63, (c & 31) * 255 // 31)


def color_block(b, off, dxt1):
    c0, c1, bits = struct.unpack_from("<HHI", b, off)
    p0, p1 = rgb565(c0), rgb565(c1)
    if c0 > c1 or not dxt1:
        pal = [p0, p1, tuple((2 * x + y) // 3 for x, y in zip(p0, p1)), tuple((x + 2 * y) // 3 for x, y in zip(p0, p1))]
    else:   # DXT1 3-colour mode; index 3 is transparent black
        pal = [p0, p1, tuple((x + y) // 2 for x, y in zip(p0, p1)), (0, 0, 0)]
    return [(pal[(bits >> 2 * i) & 3], 255 if not dxt1 or c0 > c1 or (bits >> 2 * i) & 3 != 3 else 0) for i in range(16)]


def alpha5_block(b, off):
    a0, a1 = b[off], b[off + 1]
    bits = int.from_bytes(b[off + 2:off + 8], "little")
    if a0 > a1:
        pal = [a0, a1] + [((7 - i) * a0 + i * a1) // 7 for i in range(1, 7)]
    else:
        pal = [a0, a1] + [((5 - i) * a0 + i * a1) // 5 for i in range(1, 5)] + [0, 255]
    return [pal[(bits >> 3 * i) & 7] for i in range(16)]


def alpha3_block(b, off):
    bits = int.from_bytes(b[off:off + 8], "little")
    return [((bits >> 4 * i) & 15) * 17 for i in range(16)]


def decode(b):
    """-> (w, h, rgb bytes, alpha bytes) of mip 0. Raises ValueError for anything but DXT1/3/5."""
    if b[:4] != b"DDS " or struct.unpack_from("<I", b, 4)[0] != 124:
        raise ValueError("not a DDS")
    h, w = struct.unpack_from("<II", b, 12)
    fourcc = b[84:88]
    if fourcc not in (b"DXT1", b"DXT3", b"DXT5"):
        raise ValueError(f"unsupported format {fourcc!r}")
    size = 8 if fourcc == b"DXT1" else 16
    rgb, alpha = bytearray(w * h * 3), bytearray(w * h)
    pos = 128
    for by in range(0, h, 4):
        for bx in range(0, w, 4):
            if fourcc == b"DXT1":
                px, al = color_block(b, pos, True), None
                al = [a for _, a in px]
            else:
                al = alpha3_block(b, pos) if fourcc == b"DXT3" else alpha5_block(b, pos)
                px = color_block(b, pos + 8, False)
            pos += size
            for i in range(16):
                x, y = bx + i % 4, by + i // 4
                if x < w and y < h:
                    o = y * w + x
                    rgb[3 * o:3 * o + 3] = bytes(px[i][0])
                    alpha[o] = al[i]
    return w, h, bytes(rgb), bytes(alpha)


def png(path, w, h, data, channels):
    """Write an 8-bit PNG (channels 1 = grey, 3 = RGB)."""
    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d))
    raw = b"".join(b"\0" + data[y * w * channels:(y + 1) * w * channels] for y in range(h))
    ct = {1: 0, 3: 2}[channels]
    Path(path).write_bytes(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, ct, 0, 0, 0))
                           + chunk(b"IDAT", zlib.compress(raw, 6)) + chunk(b"IEND", b""))


def tint(rgb, alpha, c):
    out = bytearray(len(rgb))
    for i, a in enumerate(alpha):
        for k in range(3):
            v = rgb[3 * i + k]
            out[3 * i + k] = int(v + (v * c[k] - v) * a / 255)
    return bytes(out)


def sub(w, h, data, ch, n):
    if n <= 1:
        return w, h, data
    rows = [b"".join(data[(y * w + x) * ch:(y * w + x + 1) * ch] for x in range(0, w, n)) for y in range(0, h, n)]
    return len(range(0, w, n)), len(rows), b"".join(rows)


def main(argv):
    if not argv or "--out" not in argv:
        print(__doc__)
        return 2
    src = Path(argv[0])
    if not src.exists():
        src = ROOT / "data" / argv[0]
    out = Path(argv[argv.index("--out") + 1])
    out.mkdir(parents=True, exist_ok=True)
    c = [float(x) for x in (argv[argv.index("--tint") + 1] if "--tint" in argv else "1,0,0").split(",")]
    c = [x / 255 if max(c) > 1 else x for x in c]
    n = int(argv[argv.index("--scale") + 1]) if "--scale" in argv else 1
    w, h, rgb, a = decode(src.read_bytes())
    stem = src.stem
    for name, data, ch in (("rgb", rgb, 3), ("alpha", a, 1), ("tint", tint(rgb, a, c), 3)):
        ww, hh, d = sub(w, h, data, ch, n)
        png(out / f"{stem}_{name}.png", ww, hh, d, ch)
    hist = [0] * 4   # alpha quartiles: how binary is the channel
    for v in a:
        hist[v >> 6] += 1
    print(f"{src.name}: {w}x{h}, alpha min {min(a)} max {max(a)}, quartile share "
          + " ".join(f"{x / len(a):.2f}" for x in hist))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
