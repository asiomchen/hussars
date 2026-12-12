#!/usr/bin/env python3
"""Read Cossacks 3 mesh files (`data/actors/**/*.oss`) and export a frame to OBJ.

Usage (from tools/research):
    uv run oss.py <file.oss>                      # print a summary
    uv run oss.py <file.oss> --obj out.obj --frame 12
    uv run oss.py --scan [actors dir]             # parse every .oss, report failures

Layout (see docs/formats/oss.md): 6-u32 header, positions, position triangles,
UVs, UV triangles, per-vertex bone binding (1+ weighted bones), then per-bone per-frame rigid
transforms (translation + quaternion). Every byte of the file is accounted for;
the parser raises if there are leftover or missing bytes.

Without an argument the root is COSSACKS3_PATH or the default Mac Steam path.
Only reads. Write --obj output outside the repo (the models are the game's data).
"""

import os
import struct
import sys
from pathlib import Path

DEFAULT = Path("~/Library/Application Support/Steam/steamapps/common/Cossacks 3").expanduser()


class Oss:
    """Parsed mesh. Tuples/lists of plain Python numbers."""

    def __init__(self, b: bytes):
        if len(b) < 24:
            raise ValueError("too short")
        self.n_frames, self.rate, self.n_bones, self.n_verts, self.n_tris, self.n_uvs = struct.unpack_from("<6I", b, 0)
        nv, nt, nu, nf, nb = self.n_verts, self.n_tris, self.n_uvs, self.n_frames, self.n_bones
        fixed = 24 + nv * 12 + nt * 12 + nu * 8 + nt * 12
        if fixed + nv * 4 + nb * nf * 28 > len(b):
            raise ValueError(f"truncated: header implies >= {fixed + nv * 4 + nb * nf * 28} bytes, file is {len(b)}")
        o = 24
        self.positions = list(struct.iter_unpack("<3f", b[o:o + nv * 12])); o += nv * 12
        self.tri_pos = list(struct.iter_unpack("<3I", b[o:o + nt * 12])); o += nt * 12
        self.uvs = list(struct.iter_unpack("<2f", b[o:o + nu * 8])); o += nu * 8
        self.tri_uv = list(struct.iter_unpack("<3I", b[o:o + nt * 12])); o += nt * 12
        self.skin = []  # per vertex: [(bone, weight), ...]
        for _ in range(nv):
            (n,) = struct.unpack_from("<I", b, o)
            if n == 0 or o + 4 + n * 8 > len(b):
                raise ValueError("bad skin influence count")
            self.skin.append(list(struct.iter_unpack("<If", b[o + 4:o + 4 + n * 8])))
            o += 4 + n * 8
        if len(b) - o != nb * nf * 28:
            raise ValueError(f"size mismatch: {len(b) - o} bytes left for {nb}x{nf} transforms (need {nb * nf * 28})")
        # bone-major: xf[bone][frame] = (tx, ty, tz, qx, qy, qz, qw)
        t = list(struct.iter_unpack("<7f", b[o:o + nb * nf * 28]))
        self.xf = [t[i * nf:(i + 1) * nf] for i in range(nb)]
        self._check()

    def _check(self):
        nv, nu, nb = self.n_verts, self.n_uvs, self.n_bones
        if any(max(t) >= nv for t in self.tri_pos):
            raise ValueError("position index out of range")
        if any(max(t) >= nu for t in self.tri_uv):
            raise ValueError("uv index out of range")
        if any(bone >= nb for infl in self.skin for bone, _ in infl):
            raise ValueError("bone index out of range")

    def posed(self, frame: int):
        """Vertex positions at `frame`: sum over influences of weight * (rotate(q, v) + t)."""
        out = []
        for (x, y, z), infl in zip(self.positions, self.skin):
            px = py = pz = 0.0
            for bone, w in infl:
                tx, ty, tz, qx, qy, qz, qw = self.xf[bone][frame]
                qx, qy, qz = -qx, -qy, -qz  # stored quaternion rotates the other way (confirmed on joints)
                # v + 2*q.xyz x (q.xyz x v + w*v)
                ax, ay, az = qy * z - qz * y + qw * x, qz * x - qx * z + qw * y, qx * y - qy * x + qw * z
                px += w * (x + 2 * (qy * az - qz * ay) + tx)
                py += w * (y + 2 * (qz * ax - qx * az) + ty)
                pz += w * (z + 2 * (qx * ay - qy * ax) + tz)
            out.append((px, py, pz))
        return out

    def obj(self, frame: int) -> str:
        lines = [f"# frame {frame}"]
        lines += [f"v {x:.6f} {y:.6f} {z:.6f}" for x, y, z in self.posed(frame)]
        lines += [f"vt {u:.6f} {v:.6f}" for u, v in self.uvs]
        lines += [f"f {a + 1}/{ua + 1} {b + 1}/{ub + 1} {c + 1}/{uc + 1}"
                  for (a, b, c), (ua, ub, uc) in zip(self.tri_pos, self.tri_uv)]
        return "\n".join(lines) + "\n"


def default_actors() -> Path:
    return Path(os.environ.get("COSSACKS3_PATH", DEFAULT)).expanduser() / "data" / "actors"


def scan(root: Path) -> int:
    files = sorted(root.rglob("*.oss"))
    bad = []
    for f in files:
        try:
            Oss(f.read_bytes())
        except Exception as e:  # report every failure, keep going
            bad.append((f, e))
    print(f"{len(files) - len(bad)} / {len(files)} .oss files parsed cleanly under {root}")
    for f, e in bad:
        print(f"  FAIL {f.relative_to(root)}: {e}")
    return 1 if bad else 0


def main(argv: list[str]) -> int:
    if not argv or argv[0] in ("-h", "--help"):
        print(__doc__)
        return 0
    if argv[0] == "--scan":
        return scan(Path(argv[1]).expanduser() if len(argv) > 1 else default_actors())
    m = Oss(Path(argv[0]).expanduser().read_bytes())
    print(f"frames={m.n_frames} rate={m.rate} bones={m.n_bones} verts={m.n_verts} tris={m.n_tris} uvs={m.n_uvs}")
    if "--obj" in argv:
        frame = int(argv[argv.index("--frame") + 1]) if "--frame" in argv else 0
        Path(argv[argv.index("--obj") + 1]).write_text(m.obj(frame))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
