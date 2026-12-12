#!/usr/bin/env python3
"""Read Cossacks 3 .map files (a tagged dump of the whole game state) and export PNG previews.

Usage (from tools/research):
    uv run map.py <file.map>                       # sections, terrain size, players, object counts
    uv run map.py <file.map> --png <dir>           # also write <name>_height.png and <name>_types.png (outside the repo)
    uv run map.py --scan [dir ...]                 # parse every .map (default: install data/maps + dlcs), report ok/failed

<file> / <dir> are plain paths; relative paths that don't exist are tried under COSSACKS3_PATH (or the
default Mac Steam path). Only reads the game files; PNGs go wherever you point --png (never into the repo).
Stdlib only. Layout and confidence levels: docs/formats/map.md.

World frame: 1 unit = 1 tile, origin at the map centre, x right, z down (script GetMapLeftTopPos = -W/2,-H/2).
"""

import math
import os
import re
import struct
import sys
import zlib
from array import array
from collections import Counter
from pathlib import Path

DEFAULT = Path(os.environ.get("COSSACKS3_PATH", "~/Library/Application Support/Steam/steamapps/common/Cossacks 3")).expanduser()


class MapError(ValueError):
    pass


def marker(name):
    n = name.encode("ascii")
    return struct.pack("<I", len(n)) + n


class Cur:
    """Bounds-checked little-endian cursor."""

    def __init__(self, b, p=0):
        self.b, self.p = b, p

    def need(self, n):
        if n < 0 or self.p + n > len(self.b):
            raise MapError(f"truncated at {self.p} (need {n})")

    def u32(self):
        self.need(4)
        v = struct.unpack_from("<I", self.b, self.p)[0]
        self.p += 4
        return v

    def u8(self):
        self.need(1)
        self.p += 1
        return self.b[self.p - 1]

    def raw(self, n):
        self.need(n)
        self.p += n
        return self.b[self.p - n:self.p]

    def string(self, limit=4096):
        n = self.u32()
        if n > limit:
            raise MapError(f"string length {n} at {self.p - 4}")
        return self.raw(n).decode("latin-1")


class Spans:
    """Records (name, start, end) leaf spans; check() proves they tile the file."""

    def __init__(self, size):
        self.size, self.items = size, []

    def add(self, name, a, b, decoded=False):
        if b < a:
            raise MapError(f"span {name} ends before it starts")
        self.items.append((name, a, b, decoded))

    def check(self):
        p = 0
        for name, a, b, _ in self.items:
            if a != p:
                raise MapError(f"gap/overlap before {name}: {p} -> {a}")
            p = b
        if p != self.size:
            raise MapError(f"spans end at {p}, file is {self.size}")


def find_marker(b, name, start, must=True):
    i = b.find(marker(name), start)
    if i < 0 and must:
        raise MapError(f"missing marker {name} after {start}")
    return i


def parse_schema(b, p):
    """Type table of the script-state dump: records (name, fields) and array specs. Returns (types, end)."""
    c = Cur(b, p)
    types = []
    for _ in range(c.u32()):
        name = c.string()
        x = c.u32()
        if x == 1 and c.b[c.p] == 0:
            c.u8()
            fields = [(c.string(), c.string(), c.u32()) for _ in range(c.u32())]
            types.append((name, fields))
        else:                                   # array spec "T[n]": x was the string length
            c.p -= 4
            types.append((name, (c.string(), c.u32())))
    return types, c.p


class Decoder:
    """Schema-driven decoder for global values: int/float 4 bytes, boolean 1, string u32+bytes, records and arrays in order."""

    def __init__(self, types):
        self.t = dict(types)

    def read(self, b, p, ty):
        m = re.match(r"^(.*?)((?:\[\d+\])+)$", ty)
        if m:
            dims = [int(x) for x in re.findall(r"\[(\d+)\]", m.group(2))]

            def rec(p, dims):
                out = []
                for _ in range(dims[0]):
                    v, p = rec(p, dims[1:]) if len(dims) > 1 else self.read(b, p, m.group(1))
                    out.append(v)
                return out, p
            return rec(p, dims)
        if ty == "integer":
            return struct.unpack_from("<i", b, p)[0], p + 4
        if ty == "float":
            return struct.unpack_from("<f", b, p)[0], p + 4
        if ty == "boolean":
            return b[p], p + 1
        if ty == "string":
            n = struct.unpack_from("<I", b, p)[0]
            return b[p + 4:p + 4 + n].decode("latin-1"), p + 4 + n
        d = {}
        for fn, ft, _ in self.t[ty]:
            d[fn], p = self.read(b, p, ft)
        return d, p


def next_global(b, p, known, limit):
    """Start of the next global value: u32 len + 'g<Name>' followed by a string naming a known type."""
    for m in re.finditer(rb"([\x03-\x40])\x00\x00\x00(g[A-Za-z_][A-Za-z_0-9]*)", b[p:limit]):
        if len(m.group(2)) != m.group(1)[0]:
            continue
        q = p + m.end()
        if q + 4 <= limit:
            n = struct.unpack_from("<I", b, q)[0]
            if n < 64 and b[q + 4:q + 4 + n].decode("latin-1") in known:
                return p + m.start()
    raise MapError(f"next global not found after {p}")


class Terrain:
    pass


def parse_terrain(b, p, spans, name_end):
    """TerrainMap payload starting right after the TerrainMapBegin marker. Returns (Terrain, end of cells)."""
    c = Cur(b, p)
    t = Terrain()
    t.w, t.h, t.collision_channels = c.u32(), c.u32(), c.u32()
    if not (0 < t.w <= 2048 and 0 < t.h <= 2048):
        raise MapError(f"implausible terrain size {t.w}x{t.h}")
    c.u8()                                       # always 0x40
    n = 2 * t.w * 2 * t.h
    t.types = array("I")
    t.types.frombytes(c.raw(n * 4))             # collision tags, row-major [z][x] on a half-tile grid
    # 11 words follow the types grid: 7, 1, then zeros; then the size repeats
    t.tail_words = struct.unpack("<11I", c.raw(44))
    if (c.u32(), c.u32()) != (t.w, t.h):
        raise MapError("height block does not repeat the size")
    t.heights = array("f")
    t.heights.frombytes(c.raw((t.w + 1) * (t.h + 1) * 4))   # [x][z reversed], at tile corners
    t.cells_at = c.p
    raw = c.raw(t.w * t.h * 37)                 # 37-byte cells, index = x * h + z_row
    t.cells = raw
    spans.add("terrain.header", p, p + 13, True)
    spans.add("terrain.types", p + 13, p + 13 + n * 4, True)
    spans.add("terrain.types_tail", p + 13 + n * 4, p + 13 + n * 4 + 44, True)
    h0 = p + 13 + n * 4 + 44
    spans.add("terrain.heights", h0, h0 + 8 + (t.w + 1) * (t.h + 1) * 4, True)
    spans.add("terrain.cells", t.cells_at, c.p, True)
    return t, c.p


def parse_chunks(b, p, end):
    """Patch table after MergeModulesEnd: 12 bytes, u32 1, u32 count, entries (name, 5 floats). Returns (list, p)."""
    c = Cur(b, p)
    head = struct.unpack("<3I", c.raw(12))
    if c.u32() != 1:
        raise MapError("chunk table version")
    out = []
    for _ in range(c.u32()):
        name = c.string(64)
        out.append((name,) + struct.unpack("<5f", c.raw(20)))
    if c.p != end:
        raise MapError(f"chunk table ends at {c.p}, expected {end}")
    return head, out


class Obj:
    __slots__ = ("head_end", "start", "end", "category", "type", "x", "y", "z", "name", "owner", "scale", "qy", "qw", "section")


def parse_object(b, s, e, section):
    c = Cur(b, s + len(marker("GameObjectBegin")))
    o = Obj()
    o.start, o.end, o.section = s, e, section
    o.category, o.type = c.string(), c.string()
    xyz = c.raw(12)
    o.x, o.y, o.z = struct.unpack("<3f", xyz)
    o.name = c.string()
    c.string()                                   # type again
    c.string()                                   # category again
    o.owner = c.string()
    o.head_end = c.p
    i = b.find(xyz + b"\x00\x00\x80\xbf", c.p, e)     # second copy of the position, followed by -1.0
    o.scale = o.qy = o.qw = None
    if i >= 0 and i + 45 <= e:
        o.scale = struct.unpack_from("<3f", b, i + 16)
        o.qy, o.qw = struct.unpack_from("<f", b, i + 33)[0], struct.unpack_from("<f", b, i + 41)[0]
    return o


def parse(b, spans=None):
    """Parse and validate a whole .map. Raises MapError unless every byte is accounted for."""
    spans = spans or Spans(len(b))
    m = Counter()
    c = Cur(b)
    magic = c.string()
    if not magic.startswith("OSWMap"):
        raise MapError("not an OSW map")
    blob = c.raw(c.u32())
    uid = blob[1:1 + blob[0]].decode("latin-1") if blob else ""
    spans.add("header", 0, c.p, True)
    info = {"magic": magic, "uid": uid}

    def section(name, p, gap=False):
        """marker(NameBegin) at p (or later when gap, the bytes in between become an opaque span); payload to marker(NameEnd).
        Returns (payload start, payload end, end of End marker)."""
        if gap:
            q = find_marker(b, name + "Begin", p)
            spans.add(name + ".lead_in", p, q)
            p = q
        if b[p:p + 4 + len(name) + 5] != marker(name + "Begin"):
            raise MapError(f"expected {name}Begin at {p}")
        a = p + 4 + len(name) + 5
        e = find_marker(b, name + "End", a)
        spans.add(name + "Begin", p, a, True)
        return a, e, e + 4 + len(name) + 3

    a, e, p = section("GameMapSnapShot", c.p)
    spans.add("snapshot.payload", a, e)
    spans.add("GameMapSnapShotEnd", e, p, True)
    info["snapshot_bytes"] = e - a
    a, e, p = section("GameMapRecord", p)
    spans.add("record.payload", a, e)
    spans.add("GameMapRecordEnd", e, p, True)
    info["record_bytes"] = e - a

    # GameMap: header, type schema, script-module table, globals
    if b[p:p + 16] != marker("GameMapBegin"):
        raise MapError("expected GameMapBegin")
    spans.add("GameMapBegin", p, p + 16, True)
    q = p + 16
    c = Cur(b, q)
    info["header_f64"] = struct.unpack("<d", c.raw(8))[0]
    names = [c.string() for _ in range(c.u32())]
    info["slot_names"] = names
    info["game"], info["project"] = c.string(), c.string()
    schema_at = b.find(marker("TEconomy"), c.p) - 4
    if schema_at < 0:
        raise MapError("type schema not found")
    spans.add("game.header", q, schema_at, True)
    types, send = parse_schema(b, schema_at)
    spans.add("game.schema", schema_at, send, True)
    info["types"] = len(types)
    gi = find_marker(b, "gEconomy", send) - 4
    spans.add("game.script_modules", send, gi)       # opaque table of script files
    ng = struct.unpack_from("<I", b, gi)[0]
    known = {t[0] for t in types} | {"integer", "float", "boolean", "string", "pointer"}
    res_at = find_marker(b, "ResourceBegin", gi)
    glob = []
    p = gi + 4
    for i in range(ng):
        c = Cur(b, p)
        name, ty = c.string(), c.string()
        idx, raw, _size = c.u32(), c.u32(), c.u32()   # the third word is a stream size for some types, garbage for others
        pay = c.p
        end = res_at if i == ng - 1 else next_global(b, pay, known, res_at)
        glob.append((name, ty, idx, raw, pay, end))
        p = end
    spans.add("game.globals_header", gi, gi + 4, True)
    pos = gi + 4
    for name, ty, idx, raw, pay, end in glob:
        spans.add("global.head", pos, pay, True)
        isl = name == "gIslands" and (end - pay - 4) % 6 == 0 and math.isqrt((end - pay - 4) // 6) ** 2 == (end - pay - 4) // 6
        if isl:
            info["islands"] = (struct.unpack_from("<I", b, pay)[0], math.isqrt((end - pay - 4) // 6), pay + 4)
        spans.add("global." + name, pay, end, name == "gMap" or isl)
        pos = end
    info["globals"] = [g[0] for g in glob]
    dec = Decoder(types)
    for name, ty, idx, raw, pay, end in glob:
        if name == "gMap":
            v, q2 = dec.read(b, pay, "TMap")
            if q2 != end:
                raise MapError("gMap decode did not consume its payload")
            info["gMap"] = v
    p = pos
    a, e, p2 = section("Resource", p)
    spans.add("resource.payload", a, e)
    spans.add("ResourceEnd", e, p2, True)

    # TerrainMap
    if b[p2:p2 + 19] != marker("TerrainMapBegin"):
        raise MapError("expected TerrainMapBegin")
    spans.add("TerrainMapBegin", p2, p2 + 19, True)
    terrain, p = parse_terrain(b, p2 + 19, spans, None)
    a, e, p = section("MergeCamera", p)
    spans.add("merge_camera.payload", a, e)
    spans.add("MergeCameraEnd", e, p, True)
    a, e, p = section("MergeModules", p, gap=True)
    spans.add("merge_modules.payload", a, e)
    spans.add("MergeModulesEnd", e, p, True)
    te = find_marker(b, "TerrainMapEnd", p)
    head, chunks = parse_chunks(b, p, te)
    spans.add("terrain.chunks", p, te, True)
    terrain.chunk_head, terrain.chunks = head, chunks
    spans.add("TerrainMapEnd", te, te + 4 + 13, True)
    a, e, p = section("Environment", te + 17)
    spans.add("environment.payload", a, e)
    spans.add("EnvironmentEnd", e, p, True)

    # Players
    if b[p:p + 16] != marker("PlayersBegin")[:16]:
        raise MapError("expected PlayersBegin")
    spans.add("PlayersBegin", p, p + 16, True)
    pe = find_marker(b, "PlayersEnd", p)
    objects = []
    q = p + 16
    section_no = -1
    GB, GE = marker("GameObjectBegin"), marker("GameObjectEnd")
    pb = marker("PlayerBegin")
    first = b.find(pb, q)
    if first < 0 or first > pe:
        raise MapError("no PlayerBegin")
    spans.add("players.header", q, first)
    q = first
    while q < pe:
        if b[q:q + len(pb)] != pb:
            raise MapError(f"expected PlayerBegin at {q}")
        section_no += 1
        spans.add("PlayerBegin", q, q + len(pb), True)
        q += len(pb)
        end = find_marker(b, "PlayerEnd", q)
        first_obj = b.find(GB, q, end)
        pos = q
        if first_obj >= 0:
            spans.add("player.prefix", pos, first_obj)
            pos = first_obj
            while pos < end and b[pos:pos + len(GB)] == GB:
                ge = b.find(GE, pos, end)
                if ge < 0:
                    raise MapError(f"unterminated GameObject at {pos}")
                obj = parse_object(b, pos, ge + len(GE), section_no)
                objects.append(obj)
                spans.add("object.marker", pos, pos + len(GB), True)
                spans.add("object.head", pos + len(GB), obj.head_end, True)
                spans.add("object.body", obj.head_end, ge)         # actor/animation state, opaque
                spans.add("GameObjectEnd", ge, ge + len(GE), True)
                pos = ge + len(GE)
        spans.add("player.suffix", pos, end)
        spans.add("PlayerEnd", end, end + 13, True)
        q = end + 13
        if q < pe and b[q:q + len(pb)] != pb:      # bytes between two PlayerEnd/PlayerBegin markers
            nxt = b.find(pb, q, pe)
            if nxt < 0:
                break
            spans.add("players.gap", q, nxt)
            q = nxt
    spans.add("players.trailer", q, pe)
    spans.add("PlayersEnd", pe, pe + 14, True)
    r = pe + 14
    ge = find_marker(b, "GameMapEnd", r)
    if ge + 4 + 10 != len(b):
        raise MapError("data after GameMapEnd")
    spans.add("ext", r, ge)
    spans.add("GameMapEnd", ge, len(b), True)
    spans.check()
    info["sections"] = spans.items
    return info, terrain, objects


# --- helpers for users of the arrays ---------------------------------------------------------------

def island_grid(b, info):
    """Island id per half-tile cell: (count, side, [side*side ints]). Records are int index, bool shore, bool checked."""
    count, side, at = info["islands"]
    return count, side, [struct.unpack_from("<i", b, at + 6 * i)[0] for i in range(side * side)]


def height_at(t, x, z):
    """Bilinear ground height at world (x, z) (tiles, origin at centre)."""
    fx, fz = x + t.w / 2, t.h / 2 - z
    x0, z0 = int(math.floor(fx)), int(math.floor(fz))
    x0, z0 = min(max(x0, 0), t.w - 1), min(max(z0, 0), t.h - 1)
    ax, az = fx - x0, fz - z0
    n = t.h + 1
    h = t.heights
    return (h[x0 * n + z0] * (1 - ax) * (1 - az) + h[(x0 + 1) * n + z0] * ax * (1 - az)
            + h[x0 * n + z0 + 1] * (1 - ax) * az + h[(x0 + 1) * n + z0 + 1] * ax * az)


def cell(t, tx, tz):
    """37-byte cell record for tile column tx, tile row tz (row = z + h/2)."""
    i = (tx * t.h + tz) * 37
    return t.cells[i:i + 37]


def png(path, w, h, rgb):
    raw = bytearray()
    for y in range(h):
        raw.append(0)
        raw += rgb[y * w * 3:(y + 1) * w * 3]

    def ch(t, d):
        c = struct.pack(">I", len(d)) + t + d
        return c + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    Path(path).write_bytes(b"\x89PNG\r\n\x1a\n" + ch(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0))
                           + ch(b"IDAT", zlib.compress(bytes(raw), 6)) + ch(b"IEND", b""))


TAG_RGB = {0: (24, 24, 24), 87: (50, 120, 220), 110: (230, 110, 60), 109: (150, 210, 80), 101: (210, 200, 70),
           10: (255, 0, 255), 95: (255, 255, 255), 100: (0, 220, 120), 80: (150, 150, 150), 85: (120, 60, 200)}


def export_png(t, prefix):
    n = t.w + 1
    hs = t.heights
    lo, hi = min(hs), max(hs)
    rgb = bytearray()
    for tz in range(t.h + 1):                      # rows = z ascending, columns = x ascending
        for tx in range(t.w + 1):
            v = hs[tx * n + (t.h - tz)]
            g = int(255 * (v - lo) / (hi - lo)) if hi > lo else 0
            rgb += bytes((g, g, g)) if v >= -0.25 else bytes((0, 0, 60 + g // 2))
    png(f"{prefix}_height.png", t.w + 1, t.h + 1, bytes(rgb))
    rgb = bytearray()
    for v in t.types:
        rgb += bytes(TAG_RGB.get(v, (255, 255, 0)))
    png(f"{prefix}_types.png", 2 * t.w, 2 * t.h, bytes(rgb))


def find_file(arg):
    p = Path(arg).expanduser()
    return p if p.exists() else DEFAULT / "data" / arg


def scan_files(dirs):
    files = []
    for d in dirs:
        d = find_file(d)
        files += sorted(d.rglob("*.map")) if d.is_dir() else [d]
    return files


def describe(path, png_dir=None):
    b = Path(path).read_bytes()
    info, t, objs = parse(b)
    print(f"{path.name}: {len(b):,} bytes, {info['magic']}, terrain {t.w}x{t.h}, {len(objs)} objects, {len(t.chunks)} chunks")
    opaque = sum(e - a for n, a, e, d in info["sections"] if not d)
    print(f"  decoded {len(b) - opaque:,} bytes structurally, {opaque:,} framed but opaque")
    for name, a, e, d in info["sections"]:
        if e - a > 100000:
            print(f"  {name:24s} {a:>10,} {e - a:>10,} {'decoded' if d else 'opaque'}")
    gm = info.get("gMap")
    if gm:
        print("  map name", gm["name"], "settings", gm["settings"]["gen"])
        for i, pl in enumerate(gm["players"]):
            if pl["bexists"]:
                print(f"   player {i}: team {pl['team']} colour {pl['color']} ai {pl['bai']} start ({pl['startx']}, {pl['starty']})")
    print("  objects:", dict(Counter(o.category for o in objs)))
    if png_dir:
        Path(png_dir).mkdir(parents=True, exist_ok=True)
        export_png(t, str(Path(png_dir) / path.stem))
        print("  wrote PNGs to", png_dir)


def scan(dirs):
    files = scan_files(dirs or ["maps", str(DEFAULT / "dlcs")])
    ok = bad = 0
    sizes = Counter()
    cats = Counter()
    for f in files:
        try:
            info, t, objs = parse(f.read_bytes())
            ok += 1
            sizes[(t.w, t.h)] += 1
            cats.update(o.category for o in objs)
            bad_obj = [o for o in objs if not all(math.isfinite(v) for v in (o.x, o.y, o.z))]
            if bad_obj:
                print("non-finite object positions in", f.name)
        except (MapError, struct.error, KeyError) as ex:
            bad += 1
            print("FAILED", f.name, ex)
    print(f"{ok} ok, {bad} failed; terrain sizes {dict(sizes)}; objects {dict(cats)}")
    return bad


def main(argv):
    if not argv or argv[0] in ("-h", "--help"):
        print(__doc__)
        return 0
    if argv[0] == "--scan":
        return 1 if scan(argv[1:]) else 0
    png_dir = argv[argv.index("--png") + 1] if "--png" in argv else None
    describe(find_file(argv[0]), png_dir)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
