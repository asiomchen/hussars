# World-look parity pass: ground, foliage, lighting (2026-12-16)

Second look pass after the smooth-edges pass (`rendering-comparison-2026-12-15.md`, "Look pass").
It targets the visible gaps in the 2026-12-16 scripted shots (`build/references/hussars-wave1-2026-12-16/01_hud_panel.png`,
`build/references/hussars-play-2026-12-16/shots/shot_003.png`) against the original frames
(`build/references/c3-poland-2026-12-16/03-start-...jpg`, `06`, `07`). No gameplay code changed.

## Ground: macro variation, dry streaks, cooler green (`HussarsTerrainBlend.shader`)

- The 4-corner tile blend and URP includes/keywords are unchanged. Added a lightweight world-space value-noise pass in
  the fragment shader (no new textures or per-frame allocations):
  - two-octave large-scale brightness variation (about +-12% at `_GroundVar` 1) to break the flat repeating carpet;
  - soft elongated pale dry-grass patches (`_GroundDry` 1) across the ground, matching the original's tan dry streaks
    instead of our remaining brown crack blobs;
  - slope darkening and a grey-brown rock tint on hills (`smoothstep` on `normal.y`); flat land maps are unaffected.
- Ground albedo gets a slight cool/green correction (`(0.93, 0.97, 1.10)`). Measured on the existing shots:
  ours was `(92, 94, 31)` in open ground, the original `03-start` is `(84, 90, 35)`; the correction targets the original's
  smoother mid-green without changing building/unit light (that is still in `GameLook`).
- `_DirtSoft` default raised 0.65 -> 0.82. The lower value left the dark crack networks visibly blotchy in the 2026-12-16
  scripted shots; `HUSSARS_DIRTSOFT` still overrides it.

## Foliage: fuller crowns, less neon, less pitch-black shade (`HussarsActor.shader`, `ModelBuilder.cs`)

- Alpha-test foliage only (trees, bushes, grass tufts; `_ALPHATEST_ON` branch; buildings, units, ghosts and selection
  rings are untouched):
  - cut-off lowered to 0.44 in `ModelBuilder` and mip coverage boost raised from `1 + 0.3*lod` to `1 + 0.5*lod`, so
    distant crowns keep their mass instead of thinning into spikes;
  - foliage albedo is graded: 18% desaturation, gamma 0.88 (lifts dark conifer needles, compresses bright neon leaves
    and grass tufts);
  - per-object tint variation from a hash of the object's world position (value +-13%, warmth +-5%, `_FoliageTintVar` 1),
    giving the forest varied olive/green/yellow-green trees without per-instance data;
  - shadow attenuation on foliage has a floor `_FoliageShadowMin` 0.55 so self-shadowed conifers and crown interiors stay
    muted green instead of near black.
- Not changed: mesh scale from map objects, which is already data-driven (`ScaleX` in `DrawScenery`); forest kind mix
  (the generator data forces conifers) and undergrowth layout. Those are map-generator/data questions, not shader ones.

## Lighting and post (`GameLook.cs`)

- Sun direction/colour, ambient, HDR, Neutral tone-mapper, SMAA High, bloom 0.35, contrast 5, exposure 0.9, saturation 0,
  vignette 0.12 and shadow strength 0.7 are unchanged from the smooth-edges pass. The ground colour correction lives in
  the terrain shader so building and unit lighting is not shifted.
- New global knobs set in `GameLook.AddSun` (defaults in parentheses; existing knobs keep their meaning):
  `HUSSARS_DIRTSOFT` (now 0.82), `HUSSARS_GROUNDVAR` (1, 0 disables macro patches),
  `HUSSARS_GROUNDDRY` (1, 0 disables dry streaks), `HUSSARS_FOLIAGESHADOW` (0.55, 0 disables foliage shadow lift),
  `HUSSARS_FOLIAGEVAR` (1, 0 disables per-object tree tint).
- Not done: SSAO, colour-grading LUT, and a wider soft-shadow blur radius (URP's High filter is already the widest
  pipeline option without editing the renderer asset). Shadow softness remains limited by the packed URP settings.

## Screenshot recipe

Build/player window is 1600x900 (`SkirmishGame` sets it). From PowerShell in the repo root:

```powershell
Remove-Item Env:HUSSARS_* -ErrorAction SilentlyContinue
$env:HUSSARS_MENU = 'start'
$env:HUSSARS_NATION = 'pol'
$env:HUSSARS_AUTO = '8:shot=C:/Users/anton/Documents/GitHub/hussars/build/references/hussars-look-2026-12-16/01_start.png;10:build=cen;32:shot=C:/Users/anton/Documents/GitHub/hussars/build/references/hussars-look-2026-12-16/02_hall.png;33:select=peaeng;34:shot=C:/Users/anton/Documents/GitHub/hussars/build/references/hussars-look-2026-12-16/03_selected.png;35:exit'
New-Item -ItemType Directory -Force build/references/hussars-look-2026-12-16 | Out-Null
& build/win/Hussars/Hussars.exe
```

`shot=` runs at real seconds after the game becomes ready; the build completes by 32 s. The lobby rolls a fresh seed on
every start, so compare composition loosely. For a closer hall/tree/ground frame, use `HUSSARS_MENU=start` with a lobby
encoding (or the existing `HUSSARS_LOBBY` option) or the `build=cen` step above.

Compare against `c3-poland-2026-12-16/03-start-0m14-hall-under-construction-ore-plates.jpg`,
`06-12m26-mixed-forest-mountains-army-blue-rings.jpg` and `07-12m50-pikemen-selected-yellow-rings-forest-undergrowth.jpg`:
- ground should read as smooth mid-green with soft large-scale variation and pale dry patches, no dark brown crack blobs
  and no visible tile lattice; sample open ground RGB (expected near the original's `(84, 90, 35)`);
- trees and grass tufts should look fuller at distance, conifers less dark, grass tufts less neon yellow-green, with gentle
  tree-to-tree colour variation;
- hall, units, selection rings, bloom/SMAA and soft shadows should look unchanged from `01_hud_panel.png`;
- check the 10k-unit benchmark (terrain and foliage shader cost is a few ALU noise ops and one vertex hash, no new
  texture reads or managed allocations).

## Limits

- Not built or run in Unity by the author of this pass: shader compile, screenshot comparison and frame cost still need
  the player run above.
- `MapLandscape` still logs `CopyTexture called with mismatching data size` for the 256 px tile upscale (`Upscale` copies
  RGBA32 into the DXT1 array); untouched here, unrelated to the look change.
