# Saved maps (`data/maps/**/*.map`)

**Status:** terrain heights, terrain tile IDs, and saved object headers are decoded. The research parser in `tools/research/map.py` structurally parsed all 64 base-game and DLC maps found in the local install (0 failures). The runtime reader in `src/Hussars.Formats/MapTerrainReader.cs` reads the subset needed for a rendering test. No map data is shipped in this repo.

## TerrainMap section

The file is a tagged `OSWMap` game-state dump. `TerrainMapBegin` is a little-endian `u32` string length followed by ASCII. After that marker:

| Field | Size | Meaning |
|---|---:|---|
| width, height, collision channels | 3 × u32 | map size in tiles |
| tag | 1 byte | `0x40` in inspected maps |
| collision types | `(2w × 2h) × u32` | half-tile grid; semantics still under study |
| tail | 11 × u32 | starts `7, 1`; remaining words zero in inspected maps |
| repeated width, height | 2 × u32 | must match the first pair |
| corner heights | `(w+1) × (h+1) × f32` | x-major, z reversed |
| tile cells | `w × h × 37` bytes | x-major, then z row |

World coordinates are tile units with origin at the map centre. For a corner `(x,z)` counted from the lower-left of our Unity mesh, height is at `heights[x × (h+1) + (h-z)]`. Saved unit `x,y,z` positions use the same frame; their `y` values match bilinear terrain heights on `battle1.map` (median difference zero in the research sample).

The first four bytes of a 37-byte cell are tile IDs at `(x,z)`, `(x,z+1)`, `(x+1,z)`, `(x+1,z+1)`. Across five maps, shared corner IDs matched between neighboring cells. IDs are indices into a seasonal terrain preset. Byte 4 varies and may be a texture variation seed; its meaning is open. Bytes 5–36 had constant values in sampled cells, including four float values of 1 in bytes 8–23.

## Objects

The `PlayersBegin` section contains `GameObjectBegin` records. The decoded header provides category, actor type, position, instance name, and owner. A repeated position block also provides saved scale and facing. `battle1.map` has 10,118 objects, including 5,821 units under `player0` and `player4`. The remaining actor and animation state is opaque. The landscape demo uses the actor type, saved position, scale and facing, with idle animation; it does not reproduce the mission rules.

## Rendering test

`bash tools/landscape_demo.sh` builds a Unity player that reads the user's `bonmis1.map`, generates a chunked height mesh, blends the four game textures at each cell, and draws saved units, trees, resource props and buildings at their map positions. Screenshots and frame times go to `build/landscape/shots/`. Set `HUSSARS_LANDSCAPE_MAP` to try another installed `.map` file, including `battle1.map` for large desert armies. The game files stay in the user's install and are read at runtime.

In `bonmis1.map`, this draws all 7,306 saved scenery objects, including numbered grass and tree variants. The object catalog resolves the `.prop` file's `CustomName` because saved maps use that name rather than the file stem. Three building types (four instances) have no renderable mesh in this pass.

The `battle1.map` visual run drew 5,821 saved units and 4,295 scenery objects on its 384×384 terrain. The five-second fixed-view sample measured 4.87 ms average frame time on an Apple M4 at 1920×1080; this is a scene check, not the 10,000-unit benchmark exit test.

Open: exact terrain UV variation, overlays and decals, morph animation on scenery, water presets, and random-map generation. Sea level is a fixed plane at y = -0.25 (the real level source is unknown), shaded by depth over the terrain.
