# Rendering comparison: ours vs the original and the fan remake (2026-12-15)

Sources: ours = `build/references/hussars-2026-12-15/shot_005.png` (player build, `HUSSARS_MENU=start HUSSARS_SHOTS=<dir>`, 2:27 game time, English, 1600x900); original = `build/references/c3-poland-2026-12-15/01-start-18-peasants.jpg`; fan remake "C3 - Unofficial Cossacks 3 Remake" (Unity DOTS, YouTube Zk_JkI5oWGg, Turkey vs Venice on Islands) = `build/references/other-remake-Zk_JkI5oWGg/` (stills, local only). One run each; video is compressed, so the remake's numbers are indicative.

## Measured (terrain area of each frame, black fog excluded)

| | mean luma | p10 | p90 | stddev | saturation |
|---|---|---|---|---|---|
| ours | 86 | 53 | 101 | 20.6 | 0.55 |
| original | 77 | 51 | 89 | 17.7 | 0.60 |
| fan remake | 87 | 56 | 114 | 31.0 | 0.53 |

Ours is not darker than the original. What it lacks against the remake is contrast (p90 101 vs 114, stddev 21 vs 31): the ground looks flat. [seen]

## Differences seen

- Scenery density [seen]: the remake has dense bushes and broadleaf trees right to the building edge; ours has sparse dark conifers on an open lawn. The original has leafy summer trees and bushes too. Check the tree/bush prototypes picked for Summer and the density from the map generator (`MapGenerator`), not the renderer.
- Ground [seen]: ours shows dark brown blotches and pale scratch decals scattered over flat green; the original is a smoother mid-green with fine variation; the remake adds grass tufts. Check decal opacity/scale in `MapLandscape` terrain blend.
- Ore deposits [seen]: ours draws glowing yellow rings with no mine object; the original shows a dark mine mound with a round resource marker above it (red = iron, grey = coal, gold = gold, see reference-play-2026-12-14.md). Remake: icons with counts above workers.
- Fog edge [seen]: ours has a hard staircase edge (tile-sized steps); the original is a soft ragged edge; the remake uses white cloud fog on islands. Needs a blurred fog texture (bilinear, one or two tile feather).
- Shadows [seen]: ours hard, fairly long and dark under every tree; the original softer. Shadow softness/strength in `GameLook.AddSun`.
- Water and shore [seen in remake only]: foam line along coasts, depth tint. Not compared in ours (land map).
- Loading screen: now has a progress bar, but it drew over the HUD (resource bar and minimap visible behind it) [seen]. The remake shows a map preview and percent on the loading screen.
- HUD: ours reads "0 out of 450" in English and a different style; the remake and original use a themed parchment/bronze HUD [seen].
- Start resources show 1000 in a scripted run vs 5000 in the original lobby default (menu option, not a bug).

## Likely order of fixes

1. Hide the HUD while loading (small).
2. Fog edge feathering (small, big visual effect).
3. Scenery density and kinds for Summer; mine objects instead of yellow rings.
4. Terrain decals: lower the dark blotch opacity, raise local contrast (a slight sharpening or a stronger sun/ambient ratio: sun 0.81 over ambient 0.40 now).
5. Soft shadows or shadow strength.

## Building lighting and unit size (2026-12-15)

- **Unit scale** `[script]`: a `.prop` without its own `scaleproperty` inherits `DefaultScale` from the file in its first line `{refurl=...}`: `refunit.prop` 0.5 (peasants and most units), `refbuilding.prop` 0.375, `refenv.prop`/`refmisc.prop`/`refmountain.prop` 0.5. We read only the unit's own file and drew those units at 1, twice the original size. Fixed in `SkirmishGame.ScaleAndYaw`; [seen] peasants now match the original's size against the town hall.
- **Material lighting values** `[script]` (`materials/ref/*.mat`, FrontProperties): buildings (`refbuilding`) Ambient 0.157, Diffuse 0.643; units and base (`refunit`, `refbase`) Ambient 0.25, Diffuse 0.78; no building material uses a normal map or cube map. The importer reads them (`MaterialRef.Ambient/Diffuse`).
- **Measured** [seen], luma of the Poland town hall (percentiles 5/25/50/95): original 30/46/64/185; ours with flat full light (sun 0.81 + ambient 0.40) 56/92/99/197, i.e. our shaded faces are about twice as bright and the building looks flat. Applying Ambient and Diffuse from the data gave 14/50/92/107 (too dark, no highlights); Ambient only gave 15/71/96/142, flat grey walls, and trees went nearly black. Not applied. Open: the original's lit walls are near white (185) with dark shade, so the sun is stronger or differently aimed than ours; try sun direction (`GameLook.TowardSun`), a higher sun/ambient ratio for buildings only, and soft shadows.
- **Sun and shadows, fixed 2026-12-15** [seen]: the original's shadows fall to the LEFT and are about twice the building's width long (Poland hall, `05-town-hall-built.jpg`; the big building in `c3-skirmish-2026-12-14/18-fields-yellow-2m39.jpg`); the right-facing walls are the white ones. Ours cast short shadows to the right (`TowardSun` (-0.6, 0.8, -0.3)) and lit the wrong walls, which is why buildings looked flat. Sun direction toward the sun is now (1, 0.55, 0.12) (about 29 degrees up, from the right and slightly behind); (1, 0.7, 0.12), (1, 1, 0.12) and (1, 0.5, 0.12) were tried, lower reads closest. Lowering ambient (0.7) darkened the ground too, so ambient stays 0.40. Soft shadows on (`LightShadows.Soft`, URP `m_SoftShadowsSupported`, `_SHADOWS_SOFT*` keywords in the actor and terrain shaders). Scripted tuning knobs in `GameLook.AddSun`: `HUSSARS_SUN=x,y,z`, `HUSSARS_SUNI`, `HUSSARS_AMBI`, `HUSSARS_SHADOWSTR`; `HUSSARS_NATION=tur` picks the human's nation in scripted runs.
- Open: the original's light.cfg gives a parallel light at (-0.345, 0.939, 0) in engine coordinates, which does not match the measured shadow direction (the engine may set it in view space); trees came out smaller after the inherited 0.5 scale and need a check against the original's tree sizes.

## Quality pass (2026-12-15, same day, after the sun fix)

Measured on the Poland start, original `05-town-hall-built.jpg` vs ours (patch of open ground; sd = luma standard deviation):

| | ground RGB | luma | sd |
|---|---|---|---|
| original | (83, 91, 35) | 85 | 3.7 (smooth) |
| ours after the sun change, before this pass | (67, 68, 32) | 65 | 17.6 |
| ours now | (92, 92, 32) | 88 | 9.6 |

- The lower sun halved the ground's N.L (0.8 to about 0.5), so the ground went dark and olive. Sun colour x 1.5 and ambient x 0.85 bring it back (`GameLook`, defaults of `HUSSARS_SUNI` / `HUSSARS_AMBI`).
- Post effects in the original, `[script]` `posteffects/posteffects.lib` item `default`: HDR bloom (`TMHDRIntencity` 1.5, 5 passes), `ContrastContrast` 0.95, `ContrastSaturate` 1, vignette inner 0.9 / outer 1.9 (corners only), SSAO and depth of field both off. So the original's extra contrast is lighting, not post-processing. Saturation is now 0 (was -9, a fit to video frames) and the vignette 0.12 (was 0.25).
- Ground texture: the original ground is far smoother than ours. A texture mip bias of +1 on the terrain tiles (`HUSSARS_TERRAINBIAS`, default 1) brings the scratch marks down; 2 is visibly blurry.
- Also done: anisotropic filtering forced on (terrain textures 16x), main-light shadow map 4096 over 100 units (was 2048 over 150).
- Scenery sizes come from the map objects' own scale, so the unit-scale fix did not change trees.
- Not done, by expected gain: (1) tree and bush kinds: the original start shows leafy broadleaf trees and varied autumn colours, ours mostly dark conifers (map generator content, not the renderer); (2) dark-brown scratch and blotch tiles are too frequent on open ground (map generator tile mix); (3) screen-space ambient occlusion (a URP renderer feature, which the original has but leaves off, so a modern extra); (4) alpha-to-coverage on foliage so alpha-tested leaves antialias with MSAA; (5) a colour-grading LUT.

## For later (noted 2026-12-15, not started)

Modern extras the original does not have or leaves off; do after the ground and tree mix is fixed:
- **SSAO:** add URP's Screen Space Ambient Occlusion renderer feature to `Settings/HussarsURP_Renderer.asset`; the original has an SSAO pass but `SSAOEnable = False`, so keep it subtle (contact shadows under buildings and trees). Check the cost with the 8000-entity scenery.
- **Foliage antialiasing:** MSAA 4x does not smooth alpha-tested leaves. Output the sharpened alpha and turn on `AlphaToMask` for `_ALPHATEST_ON` in `HussarsActor.shader`.
- **Colour-grading LUT** instead of the contrast/saturation/exposure numbers, once the lighting is final.

## Ground and tree mix: findings (2026-12-15)

Checked whether our map content differs from the original's scripts; it does not, so these are not generator bugs.
- **Trees:** `dogenerate.inc` line 5-6 draws `foreststype := floor(RandomExt*3)` and then forces `foreststype := 0`, so Summer/Land maps only get the pine/fir/spruce groups for big, medium and small forests (leaf and mixed groups are dead code). Our 8085-object Poland seed-1 map: pinesmall1 1497, pine1 1201, firsmall1 611, spruce1 611, fir 313, oak only 59. The leafy trees near a start come from the start-point rings (`SetupStartingResources`, 7 forest kinds) and plain/decor patterns.
- **Ground:** the data is the original's. 78 of 124 summer tiles are used; the base bitmaps give `test7/8/9` (ids 78-80, smooth green) and the patterns stamp `grass2`, `grass5` (id 4, 9793 corners on our map), `grass9`, and for hills/plateaus/ravines `rock9` (id 25, 5510) and `grass_ground1-3` (ids 14-16). Decoded textures: ids 4, 25, 14, 15 and 16 carry dark brown cracks and dirt, the rest are smooth. About 20% of our tile corners use one of them.
- **Open difference:** in the original frames those places show only pale tan dry-grass streaks, not dark brown cracks (`18-fields-yellow-2m39.jpg`, lower right and left middle). Not explained by the data we read: the tile material (`reftile.mat`) has `Texture2Name = alpha` (a second alpha texture per tile, not used by our shader), `texturemode = tmModulate`, and no UV scale entry. Next step: find what the original does with that alpha texture, or lighten ids 4/25/14-16 and compare.

## Dirt tiles lightened (2026-12-15)

`HussarsTerrainBlend.shader` pulls the layers of `grass5`, `rock9` and `grass_ground1-3` toward plain grass (`_DirtSoft`, default 0.65, env `HUSSARS_DIRTSOFT`; layer flags set in `MapLandscape.TileTextures`). It is a look fit to the original frames, not a rule from the game's data (see the findings above). Checked on Poland seed 1: the dark crack networks are gone, soft brown tint remains.

## Scene recreated: original English frame vs ours (2026-12-15)

Reference: `build/references/c3-skirmish-2026-12-14/18-fields-yellow-2m39.jpg` (original, English, hall + mill + field + selected peasants). Ours: `HUSSARS_NATION=eng`, `build=cen`, `build=mill`, shot at 40 s (the recipe is in the session notes: `HUSSARS_AUTO="3:build=cen;14:build=mill;40:shot=...;41:exit"`).

What differs, measured by eye on the side-by-side:
1. **Camera:** the original is about 1.8x closer (hall 330 px wide in a 1456 px frame, ours 150 px in 1600) and the view is the same tilt. Ours also shows a black fog ring around the start; the original's black only sits at the far edges.
2. **Player colour:** the original's local player (AntonSiomchen) is red (tower ribbons, unit coats, minimap frame); ours is blue.
3. **Unit highlights:** selected units in the original stand on open yellow arcs (about 300 degrees, thick, flat on the ground, one per unit); unselected own units show an open blue arc in their team colour; there is no ring on units that are neither. Ours draws a full thin ring only when selected.
4. **Hall plate:** dark grey cobbles with a thin light edge line on the outer border; ours is smaller, lighter and has no edge line.
5. **Field:** ripe field in the original is a duller yellow-green with dark row lines; ours is saturated orange-yellow (measured earlier: (136,122,55) against (109,107,18)).
6. **Foliage:** grass tufts in the original are muted green with darker undergrowth; ours are neon yellow-green rings. Trees there are brighter and more varied.
7. **Mine ruins** (dark burned shapes with red marks, the "Rich minerals" start deposits) are missing in ours at the same distance.
8. **HUD:** the original has the bottom-left command panel, the player list under the minimap and a red frame on the minimap; ours has none of the three in the shot.

Plan, in order of how much each moves the picture:
1. Selection and team arcs under units (item 3) and the hall plate edge (item 4): small and data-driven (`rings` art under `data/`, to check).
2. Player colour (item 2): confirm slot colour order in `startingsettings`/`players.cfg` and make slot 0 red.
3. Camera default zoom and fog radius (item 1).
4. Field ripe colour and foliage tint (items 5, 6): one shader parameter each, compare with `Env` knobs first.
5. Mine deposits (item 7), then the HUD pieces (item 8).

## Plan step 1 done: selection rings (2026-12-15)

- `refunit.prop` / `refbuilding.prop` `selectionproperty`: `SelectionOption = stoCircle`, `SelectionWidth = 0.1`, `SelectionTerrainCollide = True`, size 0.5 (units) / 1 (buildings) with `SelectionAutoScale`. In play the ring is yellow (not the white of the data) and shows as an open arc: the unit hides the far part of its own ring.
- Ours now: `SkirmishInput.DrawWorldRings` builds one terrain-following band mesh (0.14 wide) for all selected, drawn depth-tested after the opaque pass, so units and buildings hide the far side as in the original. The rally cross still uses GL lines. Checked with the English hall and 18 peasants selected at 1600x900.
- Not done, unknown rule: the blue arcs under some unselected units in the original frame. Not seen in any rule file yet (`gui`, `hud`, scripts); the guess "own unselected units get a team-colour arc" is unconfirmed. Hall plate edge line (item 4) also not done: the plate size in ours follows `objcustom.cfg`, the white edge line has no known source yet.

## Plan step 2 done: player colour

- Original rule (`lobby.md`, `materials.md`): a player's colour index defaults to the slot index, so the human slot 0 gets colour 0, which is red (206, 8, 7). The table is the `gKeyColor` swatch table in `materials.md` (index 1 blue, 2 mint, 3 purple, 4 orange, 5 green, 6 cyan, 7 pink, 8 yellow, 9 teal, 10 olive, 11 brown).
- Our renderer and lobby used an invented palette with blue first. `SkirmishGame.PlayerColours` and `MainMenu.Slot` now both use the original table, so the local player is red in game and in the lobby.
- The minimap dots use `ColourOf`, so they follow. Not changed: the `LandscapeDemo` and editor preview colours (demo code, own palettes).

## Plan step 3 done: default camera zoom, fog radius checked

- Start camera distance 60 -> 37 (`SkirmishGame`, `_rig.StartDistance`). Measured on the original English frame (`18-fields-yellow-2m39.jpg`, 1456 x 819): the town hall plate is 23% of the frame width and hall tower plus plate 35% of the frame height. Ours at 60 gave 12% and 21%, so the original was 1.7 to 1.9x closer; 32 was 15 to 20% too close, 37 matches by eye (hall 15% of the width against the original's 14%). The pitch curve gives about 31 degrees at 37 (the original's `camera.cfg` pins -32), so the tilt matches. The zoom range (15 to 280) is unchanged: the original's own limits 20/58 are not used by the skirmish.
- Fog radius is not wrong: radius is `20 + 4 * vision` tiles (hall 20, peasant 24, measured in the original, `docs/behavior/vision.md`). At distance 37 the screen is only about 41 world units wide, so a 24-tile radius puts the fog edge near the top of the screen. The original frame has black only in the far corners because its player had been exploring for 2:39 with more units and buildings than our freshly built start; the radius itself is the same.
- Not done: the original centres the hall in the upper middle of the frame (focus is south of the hall), ours focuses the start point and the hall lands right of centre. Not checked: other map sizes and nations at the new distance.

## Plan steps 4 and 5: field and foliage colour, mine deposits

- **Field colour was not wrong, the stage was.** Measured lit field in the original frame (2:39 after sowing): about (105, 103, 19) to (108, 107, 17). Ours at the second growth stage (22 s at speed 10) is (134, 130, 18) and at the first (94, 100, 15); the ripe stage is (190, 159, 58). The earlier "ripe" comparison put a ripe field against a growing one. No shader change.
- **Foliage:** the dark clumps in grass tufts and the neon blades were leaf cards lit only on the sun side (back faces got N.L = 0). `HussarsActor.shader` now blends cut-out materials towards `|N.L|` (0.7), so both faces are lit. Trees come out brighter and more even. The unpremultiply floor for cut-outs went from 0.1 to 0.45 so soft alpha edges do not glow. Still different: our start rings of tufts (the original frame has scattered clumps, no ring; ring layout comes from the pattern data we ported) and conifer-only forests (see "Ground and tree mix").
- **Mine deposits** (`minegold`, `mineiron`, `minecoal`, 43 on a default map, 13 to 20 tiles from the start; pattern scale 0.3152, absolute). The mesh (`actors/env/minegold.osm`, z-up) is a flat plate with a pit: the rock pile and cracks lie about 1.0 mesh units below the plate (z -1.5 to 0.4), so on our flat terrain the pile was hidden under the ground and only the plate fringe showed (the "glowing yellow ring"). `SkirmishGame.DrawScenery` now lifts mine objects by 1.0 x their scale (`HUSSARS_MINELIFT` knob). The textures (`minegold/mineiron/minecoal.dds`, atlas of a ground plate, cracks, ember-veined rock pile and slabs; `...s` variants have a tan plate) are gold-orange, red and grey veins for gold, iron and coal. Result: the pit and rocks are visible. Not matching the original: it shows a dark charred patch with red embers and no visible turf plate, so the engine most likely dents the terrain under the deposit (or hides the plate); ours shows a slightly raised turf slab. The round resource marker above each deposit (red iron, grey coal, gold) is not implemented.
  - **2026-12-17 fix:** the meshes are now reshaped in `ModelBuilder` (`.osm` static and GPU paths): negative pit depth is folded into a low ground-hugging rubble/cracked patch (`z' = -z * 0.45`), `MineLift` defaults to 0 (`HUSSARS_MINELIFT` still debug), and mine materials (`mine*`) use the shader's plain alpha cut-out path (`_Foliage = 0`, raw lit texture cut at 0.5, no foliage mip boost/grade/tint) with full shadow. The coloured resource markers are in `SkirmishGame.DrawOreMarkers` (hidden by fog / built mine). Verified with `HUSSARS_FOCUSMINE=1` against `c3-poland-2026-12-16/03-start-0m14-hall-under-construction-ore-plates.jpg`: flat dark charred/ember patch with grass tufts, no floating plate.
- **HUD:** player colour in the top-left swatch and the red minimap frame are done (step 2). Not done: the per-player score list above the minimap ("name : 14.60") needs score counters in the sim (`docs/ui/endgame.md` has the formula).
- Debug knobs added: `HUSSARS_FOCUSMINE=1` (camera starts over the nearest ore deposit), `HUSSARS_MINELIFT` (lift factor, default 1). The start log prints the six deposits nearest the start.

## Look pass: smooth edges (2026-12-16)

Against the original frames in `reference-play-2026-12-16.md`: our picture had hard edges where the original is soft. Changed:
- Foliage: alpha to coverage. `HussarsActor.shader` sharpens the cut-out alpha to about one pixel (`fwidth`) and outputs it; `AlphaToMask [_AlphaToMask]` is on for alpha-test materials only (`ModelBuilder`), off for placement ghosts (blended). Leaf and grass edges now take MSAA instead of stair-stepping. The shadow pass still clips at the cut-off.
- HDR on in `HussarsURP.asset`, so bloom and the Neutral tone-mapper work on unclipped colour; SMAA High on the game camera for thin edges MSAA misses (pike shafts, branches); soft shadows at High quality.
- Shadow strength 1 to 0.7: the original's shadows leave grass and walls readable. `HUSSARS_SHADOWSTR` still overrides it.
- Selection rings: radius from the unit's own radius + 0.12 (pikeman 0.31, was 0.5 for all), a 0.04 core with a 0.03 fade on both sides, so a selected block's rings no longer overlap and have soft edges. Buildings get a wide soft band (0.05 core, 0.35 fade), nearer the original's yellow glow.
Checked in scripted Poland shots (a different seed, the lobby rolls one): smooth tree edges, small rings, lighter shadows. Not measured: frame time with HDR and SMAA on the slow MacBook Air target; whether the 0.7 matches the original's shadow luma.
Still open from this list: the grass tufts' neon tint, tree scale, forest undergrowth, SSAO tuning, and a colour-grading LUT.
