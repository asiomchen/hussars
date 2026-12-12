#!/usr/bin/env python3
"""Inspect and validate the Cossacks 3 terrain library (data/terrain: tile blocks, seasons, decals).

Usage (from tools/research):
    uv run terrain.py                       # summary: seasons, tile sets, materials, decals
    uv run terrain.py --block 78 [--set Summer|Winter]   # one tile block by map tile id (index into the set's Blocks list)
    uv run terrain.py --scan                # check every reference resolves (blocks, materials, textures, decals), report ok/failed

Reads the install under COSSACKS3_PATH (or the default Mac Steam path) with structtext.py. Only reads the game files.
Layout and confidence levels: docs/formats/terrain.md.
"""

import os
import struct
import sys
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import structtext as S  # noqa: E402


def base(path):
    return path.replace("\\", "/").rsplit("/", 1)[-1]


class Terrain:
    def __init__(self, game=None):
        self.g = game or S.Game()
        self.dir = self.g.root / "data" / "terrain"
        sec = lambda rel: self.g.sections(self.dir / rel)
        self.library = sec("tiles/terrain.lib")[0][1]
        self.sets = {}
        for _, f in sec("tiles/terrain.presets"):
            n = max((int(k[7:k.index("]")]) for k in f if k.startswith("Blocks[")), default=-1) + 1
            self.sets[f["SetName"]] = {"water": f.get("WaterSet"), "default": int(f.get("DefaultIndex", 0)),
                                       "blocks": [f[f"Blocks[{i}].TileBlock"] for i in range(n)]}
        self.blocks = {f["TileBlockName"]: f for _, f in sec("tiles/tiles.lib")}
        self.materials = {f["Material.Name"]: f for _, f in sec("tiles/tiles.mat")}
        self.season = sec("tiles/tiles.season")[0][1]
        self.decals = {f["name"]: f for _, f in sec("decals/decals.lib")[1:]}
        self.decal_materials = {f["Material.Name"]: f for _, f in sec("decals/decals.mat")}

    def texture(self, material):
        m = self.materials.get(material)
        return base(m["Material.Texture.image"]) if m else None

    def block(self, set_name, tile_id):
        """The tile block a map's tile id refers to: sets[set_name].blocks[tile_id] -> (name, lib entry, material, texture)."""
        name = self.sets[set_name]["blocks"][tile_id]
        return name, self.blocks[name], self.materials[name], self.texture(name)


def dds_ok(path):
    try:
        h = open(path, "rb").read(128)
    except OSError:
        return None
    return h[:4] == b"DDS " and struct.unpack_from("<2I", h, 12) or None   # (height, width)


def scan(t):
    ok = bad = warn = 0

    def check(cond, msg, soft=False):
        nonlocal ok, bad, warn
        if cond:
            ok += 1
        elif soft:
            warn += 1
            print("warning (shipped data defect)", msg)
        else:
            bad += 1
            print("FAILED", msg)
    for sname, s in t.sets.items():
        for i, b in enumerate(s["blocks"]):
            check(b in t.blocks, f"{sname}[{i}] {b}: no tiles.lib entry")
            check(b in t.materials, f"{sname}[{i}] {b}: no tiles.mat material")
            tex = t.texture(b)
            check(tex and dds_ok(t.dir / "tiles" / "textures" / tex), f"{sname}[{i}] {b}: texture {tex}")
    for n, d in t.decals.items():
        for k in ("Decal.SummerLibMaterialName", "Decal.WinterLibMaterialName"):
            m = d.get(k)
            if m:
                img = t.decal_materials.get(m, {}).get("Material.Texture.image")
                check(img and (t.g.root / img.replace("\\", "/")).exists(), f"decal {n}: {k}={m} has no material/texture", soft=True)
    for rel in ("cliffs/cliffs.lib", "cliffs/cliffs.mat", "covers/covers.lib", "covers/covers.mat"):
        check((t.dir / rel).stat().st_size == 0, f"{rel} is not empty")
    print(f"{ok} ok, {bad} failed, {warn} warnings")
    return bad


def summary(t):
    print("terrain.lib:", {k: v for k, v in t.library.items()})
    print("tiles.season:", t.season)
    for n, s in t.sets.items():
        tex = Counter(t.texture(b) for b in s["blocks"])
        print(f"set {n}: {len(s['blocks'])} blocks, water set {s['water']}, {len(tex)} distinct textures")
    print(f"tiles.lib: {len(t.blocks)} blocks; tiles.mat: {len(t.materials)} materials")
    eye = [n for n, m in t.materials.items() if m.get("Material.Texture.mappingmode") == "tmmEyeLinear"]
    print(f"  {len(eye)} materials map by eye-space projection (steep faces)")
    print(f"decals: {len(t.decals)} entries, {len(t.decal_materials)} materials; sizes", Counter((d.get("Decal.width"), d.get("Decal.height")) for d in t.decals.values()).most_common(4))


def main(argv):
    if argv and argv[0] in ("-h", "--help"):
        print(__doc__)
        return 0
    t = Terrain()
    if "--scan" in argv:
        return 1 if scan(t) else 0
    if "--block" in argv:
        tid = int(argv[argv.index("--block") + 1])
        sname = argv[argv.index("--set") + 1] if "--set" in argv else "Summer"
        name, lib, mat, tex = t.block(sname, tid)
        print(f"{sname}[{tid}] = {name}, texture {tex}")
        print("  tiles.lib:", {k: v for k, v in lib.items() if k != "TileBlockName"})
        print("  tiles.mat:", {k.replace("Material.", ""): v for k, v in mat.items()
                               if k.startswith(("Material.Texture2Name", "Material.TextureScale.X", "Material.BlendingMode", "Material.Texture.mappingmode"))})
        return 0
    summary(t)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
