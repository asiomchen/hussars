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

Each step uses the same reseeds as the script (`SetRandomKey(randkey1)`), but the engine's random number generator is not public, so the same seed does **not** give the original's map. Ours is SplitMix64: the same seed gives the same map on every machine and runtime.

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
