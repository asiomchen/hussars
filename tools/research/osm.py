#!/usr/bin/env python3
"""Read Cossacks 3 .osm meshes (a modified Quake II MD2) and export Wavefront OBJ.

Usage (from tools/research):
    uv run osm.py <file.osm>                  # print header + stats
    uv run osm.py <file.osm> --obj out.obj    # also write frame 0 as OBJ (write it outside the repo)
    uv run osm.py --scan <dir>                # parse every .osm under <dir>, report ok/failed + header variations

<dir> / <file> are plain paths; relative paths that don't exist are tried under
COSSACKS3_PATH (or the default Mac Steam path)/data. Only reads the game files.
See docs/formats/osm.md for the layout.
"""

import os
import struct
import sys
from collections import Counter
from pathlib import Path

DEFAULT = Path("~/Library/Application Support/Steam/steamapps/common/Cossacks 3").expanduser()
HDR = struct.Struct("<4s16i")
NAMES = "version skin_w skin_h frame_size n_skins n_verts n_uvs n_tris n_glcmds n_frames " \
        "ofs_skins ofs_uvs ofs_tris ofs_frames ofs_glcmds ofs_end".split()


class OsmError(ValueError):
    pass


def parse(b: bytes) -> dict:
    """Parse and validate. Raises OsmError unless every byte of the file is accounted for."""
    if len(b) < HDR.size or b[:4] != b"IDP2":
        raise OsmError("bad magic")
    h = dict(zip(NAMES, HDR.unpack_from(b)[1:]))
    nv, nu, nt, nf, ns = h["n_verts"], h["n_uvs"], h["n_tris"], h["n_frames"], h["n_skins"]
    if h["frame_size"] != 16 + 16 * nv:
        raise OsmError("frame_size != 16 + 16*n_verts")
    # Sections must be contiguous, in header order, and end exactly at EOF.
    if h["ofs_skins"] != HDR.size: raise OsmError("skins not right after header")
    if h["ofs_uvs"] != h["ofs_skins"] + 64 * ns: raise OsmError("uv offset")
    if h["ofs_tris"] != h["ofs_uvs"] + 8 * nu: raise OsmError("tri offset")
    if h["ofs_frames"] != h["ofs_tris"] + 24 * nt: raise OsmError("frame offset")
    if h["ofs_glcmds"] != h["ofs_frames"] + h["frame_size"] * nf: raise OsmError("glcmd offset")
    if h["ofs_glcmds"] + 4 * h["n_glcmds"] != h["ofs_end"]: raise OsmError("glcmd size")
    # Cossacks 3 extension: after ofs_end, optionally one RGBA float32 colour per vertex (16*n_verts bytes).
    tail = len(b) - h["ofs_end"]
    if tail not in (0, 16 * nv): raise OsmError(f"{tail} unexplained trailing bytes")
    colors = list(struct.iter_unpack("<4f", b[h["ofs_end"]:])) if tail else []
    skins = [b[h["ofs_skins"] + 64 * i: h["ofs_skins"] + 64 * i + 64].split(b"\0")[0].decode("latin-1")
             for i in range(ns)]
    uvs = list(struct.iter_unpack("<2f", b[h["ofs_uvs"]: h["ofs_uvs"] + 8 * nu]))
    tris = list(struct.iter_unpack("<6I", b[h["ofs_tris"]: h["ofs_tris"] + 24 * nt]))
    for t in tris:
        if max(t[:3]) >= nv or max(t[3:]) >= nu:
            raise OsmError("triangle index out of range")
    frames = []
    for i in range(nf):
        o = h["ofs_frames"] + h["frame_size"] * i
        name = b[o:o + 16].split(b"\0")[0].decode("latin-1")
        verts = list(struct.iter_unpack("<3fI", b[o + 16: o + 16 + 16 * nv]))
        frames.append((name, verts))
    return {"header": h, "skins": skins, "uvs": uvs, "tris": tris, "frames": frames, "colors": colors}


def write_obj(m: dict, path: str, frame: int = 0) -> None:
    """Frame `frame` as OBJ. UVs are flipped in V (OBJ origin is bottom-left; shortcut: assumes image-space V, unverified)."""
    verts = m["frames"][frame][1]
    with open(path, "w") as f:
        f.write(f"# frame {m['frames'][frame][0]!r}, skin {m['skins']}\n")
        for x, y, z, _ in verts:
            f.write(f"v {x:.6f} {y:.6f} {z:.6f}\n")
        for u, v in m["uvs"]:
            f.write(f"vt {u:.6f} {1 - v:.6f}\n")
        for t in m["tris"]:
            f.write("f " + " ".join(f"{t[i] + 1}/{t[3 + i] + 1}" for i in range(3)) + "\n")


def resolve(p: str) -> Path:
    path = Path(p).expanduser()
    if path.exists():
        return path
    return Path(os.environ.get("COSSACKS3_PATH", DEFAULT)).expanduser() / "data" / p


def scan(root: Path) -> int:
    ok, bad = 0, []
    with_colors = 0
    var = {k: Counter() for k in ("version", "skin_w", "skin_h", "n_skins", "n_frames", "n_glcmds")}
    extra = Counter()   # 4th vertex word values
    skinnames, framenames = Counter(), Counter()
    for p in sorted(root.rglob("*.osm")):
        try:
            m = parse(p.read_bytes())
        except (OsmError, struct.error) as e:
            bad.append((p, str(e)))
            continue
        ok += 1
        with_colors += bool(m["colors"])
        for k, c in var.items():
            c[m["header"][k]] += 1
        skinnames.update(m["skins"])
        framenames.update(n for n, _ in m["frames"])
        extra.update({v[3] for _, vs in m["frames"] for v in vs})
    print(f"{ok} ok, {len(bad)} failed (of {ok + len(bad)})")
    for k, c in var.items():
        print(f"  {k}: {dict(c.most_common(8))}")
    print(f"  with trailing vertex-colour block: {with_colors}")
    print(f"  vertex 4th-word values: {dict(extra.most_common(10))}")
    print(f"  skin names: {dict(skinnames.most_common(5))}")
    print(f"  frame names: {dict(framenames.most_common(5))}")
    for p, e in bad[:20]:
        print("  FAIL", p, e)
    return 1 if bad else 0


def main(argv: list[str]) -> int:
    if len(argv) >= 2 and argv[0] == "--scan":
        return scan(resolve(argv[1]))
    if not argv:
        print(__doc__)
        return 2
    m = parse(resolve(argv[0]).read_bytes())
    h = m["header"]
    print({k: h[k] for k in NAMES}, "skins:", m["skins"], "frames:", [n for n, _ in m["frames"]][:4])
    xs = [v[:3] for v in m["frames"][0][1]]
    print("bbox min", [min(c) for c in zip(*xs)], "max", [max(c) for c in zip(*xs)])
    if "--obj" in argv:
        write_obj(m, argv[argv.index("--obj") + 1])
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
