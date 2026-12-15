# Random map generator

**Status:** ported from the game's scripts to `src/Hussars.Sim/MapGen/` for the non-desert seasons. All nine terrain types and four map sizes generate (`hussars-headless mapgen`, `HUSSARS_LANDSCAPE_MAP=random:…`). Not yet compared side by side with maps the original generates; see "Open" below.

## Where the original lives

| Step | Script (in `data/scripts/common.inc`) | Our code |
|---|---|---|
| player setup, `randkey1` | `initmapgen.inc` | `MapGenSettings` |
| whole run | `dogenerate.inc` (`DoGenerate`) | `MapGenerator.Run` |
| mask → heights, water | `generatemap.inc` (`GenerateMap`, random branch) | `GenerateTerrain`, `PlaceWater` |
| collision, shore and cliff tiles | `texturemap.inc` (`TextureMap`) | `TextureMap` |
| base ground tiles | `loadtextureterrainfrombitmap.inc` | `LoadTextureTerrainFromBitmap` |
| pattern placement | `lib/misc.script` (`_misc_SetupPatternsByType`, `_misc_CheckStandPattern`, `_misc_GetFreePatternMaskModifier`…) | same names, PascalCase |
| map sizes | `lib/miscext2.script`: 0 → 320, 1 → 480, 2 → 640, 3 → 256 | `MapGenSettings.MapWidth` |

Data: `data/game/var/generator.cfg` (terrain type folders and pattern groups with weights), `data/gen/terrainmasks.dlc5/<type>/Npl_*_gauss.tga` (the masks), `data/gen/bitmap/ext/tile_{low,high}ground.bmp`, `data/pattern/` ([pattern.md](pattern.md)). Data version 92 uses the `TerrainTypesDLC5` list (9 types).

## Terrain masks

320 × 320 RLE TGA, 24-bit. The `_gauss` files are the post-processed versions of `terrainmasks.src` (see `moddersread.txt` in the install).

- **White** pixels (255,255,255) are start points; `Npl` in the name is how many. The generator takes a random file from the first `Npl` set with N ≥ players.
- **Blue** is water depth: height = −1.1 · b. Every water field is 2 × 2 tiles; a field exists where its block of the mask has any blue.
- **Red** (relief) and **green** (forest) are 0 in every shipped random mask. Hills, plateaus, ravines and forests all come from patterns.

Two shipped masks (`8pl_mask_continents_8/9`) mark only 7 start points; the original would leave the 8th player without one. We take the next mask in that case. A few masks have a doubled start pixel; like the original, we treat it as an extra start point.

## Pipeline (in order)

1. Stand the `tiles` group on a 25-tile grid (their heights are overwritten in step 2, their tiles stay).
2. Mask → heights; smooth: one pass on land, three over-relaxed passes near water (`_misc_SmoothTerrainCustom`).
3. Water fields; collision (water, and slopes over 0.5 between corners) on the half-tile grid, plus filling gaps closed on three sides.
4. Shore tiles (`sandsea1/5/6` by slope direction), cliff tiles (`rock1/3/4/7/8`), then the base ground from the two bitmaps (tile ID = red / 2, chosen by height) wherever no tile was set.
5. Occupancy mask = collision ∪ water/shore ∪ a 3-tile map border.
6. Start points: each player draws a free point; around it an ellipse is reserved and the first mine round, a stone/forest pattern, stones and forests are placed in rings (`SetupStartingResources`).
7. Free-space modifiers: how many 12/16/24/29-tile squares fit, relative to the original's tuning (340/182/74/55), scaled by 640/size. Pattern counts are proportional to these.
8. Relief (0–4: mountain, plateau and hill frequencies), remaining mine rounds (density 0–2), then forests, stones, plains, swamps in the script's order. Each group picks patterns by weight; a placed pattern's weight drops to a fifth.
9. 18 peasants per player at the start point, when the caller names the nation's peasant type.

Each step uses the same reseeds as the script (`SetRandomKey(randkey1)`, `SetRandomExtKey64(randkey0, randkey1)`), now using the exact engine `RandomExt` and Delphi `System.Random` formulas below. Mapgen seeds `RandomExt` with `randkey0 = 0`, `randkey1 = MapGenSettings.Seed`; `Reset()` restores that key at each script reseed.

## Random numbers and seed flow

**RandomExt** (gameplay and map generation; `SimRandom`). 64-bit signed state; default standalone game state `0xab2a51` (high dword 0). `SetRandomKey(int key)` sign-extends the key to 64 bits; `SetRandomExtKey64(key0, key1)` stores `key0` as the high dword and `key1` as the low dword (`GetRandomExtKey64` returns them in the same order; `GetRandomKey` is the low dword). One draw:

```
ulong p = unchecked((ulong)state * 64525UL + 1013904223UL); // 0xFC0D, 0x3C6EF35F
state = unchecked((long)p) % 4294967296L;                   // signed remainder, sign follows the dividend
return (float)((double)state / 4294967296.0);               // float32, promoted to double in Sim
```

The float32 quantization is preserved: low bits are rounded, states `0xFFFFFF80..0xFFFFFFFF` return `1.0f`, and `0x7FFFFFFF`/`0x80000000` return `0.5f`. Negative keys/high dwords can make the signed state negative, giving outputs in `(-1,0]`; `SetRandomKey(-100000)` first returns `-0.26627177f`. Key `10` first draws: states `0x3C78CBE1`, `0x3742C9CC`, `0xC97802BB`; floats `0.236218214`, `0.215862855`, `0.7869875`.

**Delphi `System.Random`** (DWScript builtin `random`; `DelphiRandom`). `uint32 RandSeed`; every draw first updates `seed = seed * 0x08088405 + 1` mod 2^32, then:

- `NextDouble() = (double)seed * 2^-32`;
- `NextFloat() = (float)NextDouble()`;
- `Next(range) = (int)(((ulong)(uint)range * seed) >> 32)` (the engine uses this for `Random(0x7fffffff)`);
- `GenerateMapRandKey` returns `key0 = 0`, `key1 = Random(0x7fffffff)` in `0..0x7ffffffe`.

The engine's global `RandSeed` (at `0x8f2008`) is initialized by runtime `Randomize` (QueryPerformanceCounter/tick count), **not** from `randkey1`. The map scripts use the builtin `random` in a few branches: `dogenerate.inc:185-187` (starting-unit scatter), `dogenerate.inc:2006,2018` and `generatemap.inc:986,997` and `texturemap.inc:393,404` (random object scale fix-ups). Those draws cannot be matched from `randkey1` alone. The port pins a mapgen-local `DelphiRandom` to `MapGenSettings.Seed` so fixed settings always give the same map; the currently ported random-map path does not execute those branches (starting units other than peasants and random scale fix-ups are skipped), so its golden output depends only on `RandomExt`.

## Reconstructed engine behaviour (unverified)

The scripts call engine built-ins for these; we implemented the plainest reading:

- **Standing a pattern:** its corner (row, col) lands on world corner `(floor(x − (W−1) div 2) + col, floor(z − (H−1) div 2) + row)`, the grid the script's mask test uses. Heights are added over the whole rectangle; non-zero corner tile IDs overwrite; objects go to stand point + `Position`, facing from `Up`, scale `Scaling · ObjectsScale`.
- **Smoothing** (`HeightFieldSmooth`): one relaxation pass over the stamped area. The engine's radius/offset meaning is unknown.
- `HeightFieldReplaceForWater` is ignored (patterns never stand on masked water).
- `MapDrawCollision` with radius 1 sets one half tile; radius 0 tests the half tile at the point.
- **Lake water fields** (`Waters` in `pattern.lib`): each field is centred on stand point + `Position`. Its tiles draw water, and a tile whose mean corner height is below the field's surface (`Position.Y`, about −0.83) blocks as water on the collision grid.

## Desert (season 3)

`MapGenSettings.Desert`, `mapgen --desert`, `game --desert`. As `DoGenerate` with `bDesert`:

- `desert_tiles` instead of `tiles`;
- `_misc_SetDesert(False, False)` after the terrain: a fixed table from summer tile names to desert ones (`grass1` → `sandsea5`, `rock3` → `sandrock6`, …), with `rock8` → `desert2` at heights between 0.1 and 1 or 1.8 and 2.9;
- `desert_mng/mni/mnc` mines, `desert_mountains` and the plateaus (no ravines or hills), forest densities halved, the `desert_*` forest, stone and plain groups and `desert_lake` (frequency `plain · 35`). The start-point rings use `desert_forests_big`, `desert_stones` and a random `desert_forests_medium/big` (generator version 77 and later).

The shipped `generator.cfg` names patterns that don't exist. `desert_forests_big` lists `n_desert_frt_big1`–`10`, but the files are `n_desert_frt_big_1`–`17` and `pattern.lib` only has `desert_frt_big1`–`17`. Some plateaus are listed as `desert_plt9` where the file is `desert_plt_9`. We skip them like any missing pattern, so `desert_forests_big` stands nothing. Whether the original's engine resolves these names is a P6 question.

## Skipped

- Tile smoothing (`SmoothTiles`, `tilesmooth_scripts.cfg`): our terrain shader already blends the four corner textures.
- Forest-ground repainting (`SaveEnvironmentToBitmap` and the two states after it): the tiles placed by then carry no trees, so it is a no-op for random maps.
- Pattern collision grids, peace-time border markers, starting units other than peasants (`startingsettings.cfg`), allied-nearby start points.

## Open

- **Side-by-side check against the original** (PLAN P6). Needs maps generated by the game (Windows) for the same settings: screenshots or saved `.map` files. Then compare terrain-type shapes, relief density, forest density and mine distances.
- **Edge ridges.** Some patterns have heights that don't fall to 0 at the rectangle edge (`hil3`, `f_plt_big_3`, `k_ravine_big_stone_*`), which leaves straight ridges or steps. Either the original has them too, or the engine crops or blends at the edges.
- Water surface height: the script adds water fields at −0.5, while `TextureMap` calls heights below −0.25 water. The renderer uses −0.25.
- **Startup Delphi `RandSeed`** `[open]`: seeded by `Randomize` (QueryPerformanceCounter/tick count), so the builtin `random` draws in the starting-unit scatter and random object scale branches cannot be reproduced from `randkey1` alone; the mapgen-local `DelphiRandom` is pinned to `settings.Seed` instead.
