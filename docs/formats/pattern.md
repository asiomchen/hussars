# Placement patterns (`data/pattern`)

**Status:** binary layout decoded and checked on all 710 `.pattern` files of the local install (0 size mismatches). Settings and objects come from `pattern.lib`. The runtime reader is `src/Hussars.Formats/PatternReader.cs`. How the engine applies a pattern to the map is reconstructed, not known; see [mapgen.md](mapgen.md).

A pattern is a stamp the map generator (and the editor) puts on the map: a height relief, terrain tiles, an occupancy mask and objects (trees, stones, mines). The random map generator picks patterns by group from `generator.cfg` (`mng`, `forests_pine_big`, `hills_dark`…).

## `NAME.pattern` (binary, little-endian)

`W` and `H` count map **corners**; the pattern covers `(W-1) × (H-1)` tiles. Every grid is row-major with x fastest.

| Field | Size | Meaning |
|---|---:|---|
| W, H | 2 × u32 | corner counts (`Width`, `Height` in `pattern.lib`) |
| mask | `(W-1)(H-1)` bytes | 0/1 per tile; which value occupies the map depends on `PatternMaskStand` / `PatternMaskReverceStand` |
| heights | `W·H` × f32 | relative height per corner; usually near 0 at the edges (some patterns have ridges or fragments at an edge) |
| cells | `(W-1)(H-1)` × 24 bytes | the first 24 bytes of a saved map cell: four corner tile IDs (0 = leave the map's tile), a seed byte, 3 bytes, four floats of 1 |
| collision | `2(W-1) × 2(H-1)` × u32 | half-tile collision tags, like the saved map's collision block |
| cell tails | `(W-1)(H-1)` × 13 bytes | the last 13 bytes of a saved map cell |

So the size is `8 + T + 4·W·H + 24·T + 16·T + 13·T` with `T = (W-1)(H-1)`.

The orientation was checked on asymmetric patterns: with `W-1` columns per row, the mask of `k_ravine_big_1` (86 × 106) is one clean shape, and the heights of `f_plt_big_3` form a clean plateau with `W` per row.

Tile IDs index the seasonal tile set in `terrain/tiles/terrain.presets` (see [terrain.md](terrain.md)).

## `pattern.lib` (struct text)

One section per pattern (680 in the base game), keyed by `Name`. Two names in `generator.cfg` (`k_plain_mid_12a`, `k_plain_mid_12b`) have neither a section nor a file; the generator skips them.

| Key | Use |
|---|---|
| `PatternMaskStand`, `PatternMaskReverceStand` | a tile is occupied if `(mask and Stand) or (not mask and ReverceStand)`. Every generator pattern uses the inverse: 0-tiles are occupied |
| `HeightFieldStand`, `HeightFieldScale`, `HeightFieldOffset`, `HeightFieldReplace` | heights are added (or replace, if `Replace`) as `h · Scale + Offset`; `HeightFieldMin`/`Max` are the stored range |
| `HeightFieldSmooth`, `…Radius`, `…Factor`, `…Offset` | smoothing after standing; exact engine behaviour unknown |
| `TilesStand`, `GameObjectsStand`, `CollisionStand` | which parts are applied |
| `OffsetX`, `OffsetZ` | shift of the stand point (0 for every generator pattern) |
| `ObjectsScale` | multiplies each object's scale |
| `Objects[i]` | `RaceName` (`env`), `BaseName` (object type, e.g. `minegold`, `pine1`, `chamomile.1`), `Position` (relative to the stand point), `Up` (facing on the ground plane), `Scaling` |
| `Waters[i]` | 37 lake patterns carry 2 × 2 water fields (`Position` relative, with a water height); unused by the generator outside the desert |

Flags like `ObjectsOffset`, `IgnoreMatrix`, `ObjAutoOffset` and `HeightFieldUseRndScale` are `False` for every pattern the generator uses.
