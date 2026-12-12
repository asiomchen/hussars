# Meshes (`data/actors/**/*.osm`)

**Status:** reverse-engineered (P2). Reader and OBJ exporter: `tools/research/osm.py`. All 3,897 files in `data/actors` parse with every byte accounted for (0 failures).

An `.osm` is a Quake II MD2 file (`IDP2`, version 8) with three changes: the vertices and triangles are wider, the frames carry no scale/translate, and some files have an extra colour block at the end. All integers are little-endian 32-bit, all floats IEEE-754 binary32.

## Layout

| Part | Offset | Size | Confidence |
|---|---|---|---|
| Magic `IDP2` | 0 | 4 | confirmed |
| 16 x int32: `version`(=8), `skin_w`, `skin_h`, `frame_size`, `n_skins`, `n_verts`, `n_uvs`, `n_tris`, `n_glcmds`, `n_frames`, `ofs_skins`, `ofs_uvs`, `ofs_tris`, `ofs_frames`, `ofs_glcmds`, `ofs_end` | 4 | 64 | confirmed (same order as MD2) |
| Skin names | `ofs_skins` (=68) | 64 x `n_skins` | confirmed |
| UVs | `ofs_uvs` | 8 x `n_uvs`: float32 `u`, `v` | confirmed |
| Triangles | `ofs_tris` | 24 x `n_tris`: uint32 `v0 v1 v2`, uint32 `uv0 uv1 uv2` | confirmed |
| Frames | `ofs_frames` | `frame_size` x `n_frames` | confirmed |
| GL commands | `ofs_glcmds` | 4 x `n_glcmds` | confirmed empty (`n_glcmds` = 0 in every file, `ofs_glcmds` = `ofs_end`) |
| Vertex colours (optional) | `ofs_end` | 16 x `n_verts`: float32 `r g b a` | confirmed present/absent; meaning likely |

Sections are contiguous in the order above, and `ofs_end` + the optional colour block equals the file size. Vertices and UVs are indexed separately (as in MD2), so an exporter has to pair them per triangle corner.

**Frame:** `frame_size` = 16 + 16 x `n_verts`. A 16-byte name, then `n_verts` vertices of float32 `x y z` plus a uint32. No scale/translate (positions are plain floats, unlike MD2's packed bytes), no normal.

## Observations (all 3,897 files)

- `version` = 8, skin 256x256, `n_skins` = 1 everywhere. The skin name is the literal 64-byte placeholder `SkinBitMap:::...`; it carries no information. The real texture comes from the material chain (see `actor.md`). The 256x256 value does not match the real textures (up to 2048x2048): unused.
- The vertex's 4th word is 1 in every vertex of every file. Meaning unknown (not a normal index; maybe a bone/weight count or flag).
- Frame names are all the literal `FRAME 000......`, even for frame > 0. Frame index, not name, is what matters.
- `n_frames` = 1 in 3,868 files. 29 files are animated (81 to 307 frames): sails of ships (`units/attach/*_sail.osm`), building banner/flag animations (`buildings/*/attach/*blaanim.osm`) and `misc/balloon*.osm`. These are vertex-morph animations; clip names and ranges are in the actor's `.aaf`, see `aaf.md`.
- 101 files, all in `data/actors/env/` (trees, bushes, e.g. `spruce2.osm`, `burch1.osm`) have a trailing block of one RGBA float4 per vertex (alpha always 1). Values are grey shades (0.20 to 0.96), so it looks like baked per-vertex shading or ambient occlusion. Confidence: likely. The tree actors inherit `ref/reftree.actor`, whose shader id (6) differs from units and buildings; how the shader uses the colours is unknown.
- UVs are not clamped: 98.4% of the 22.3 million UV pairs lie in 0..1; the rest (830 files, mostly trees and rocks, some with large values) probably tile or wrap. Wrap mode unverified.
- Axes: raw coordinates look Z-up with the long axis of ships on Y (a battleship spans x -3.4..3.4, y -7.9..7.4, z -1.3..11.3; the Austrian town centre spans x +-6.8, y -5.3..5.5, z 0..19.5). Handedness and triangle winding are unverified; `osm.py` writes them unchanged.
- Largest file: `units/battleship.osm`, 17,072 vertices, 15,671 triangles, 822,604 bytes.

## Mesh variants

An actor lists several `.osm` per object, e.g. `auscen.osm`, `auscen1.osm` to `auscen4.osm`, `auscen_death1/2.osm`. By name these look like build stages (1 to 4) and destruction states; the game's rule for choosing is not documented here (unknown). Each file is a separate mesh with its own UVs onto the same texture.

## Tool

```
uv run osm.py <file.osm> [--obj out.obj]
uv run osm.py --scan <dir>
```

`--scan` result on `data/actors`: 3,897 ok, 0 failed; 3,796 plain, 101 with the colour block. The OBJ export writes frame 0 only, with `vt` V flipped (OBJ origin is bottom-left; whether the game's V is top-down is unverified, which only matters for how the texture is sampled).

## In Unity

Same axis mapping as `.oss` (game `(x, y, z)` → Unity `(x, z, y)`). Keep the triangle order: `.osm` winds clockwise seen from outside in game axes, which the mirror turns into Unity's front-face order. Use UVs as stored. Verified by rendering the Austrian town centre (`tools/preview_models.sh`).
