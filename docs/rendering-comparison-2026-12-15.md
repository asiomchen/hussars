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
