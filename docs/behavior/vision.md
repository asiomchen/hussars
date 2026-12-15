# Vision and fog of war

**Status:** vision radius formula and fog control are read from the shipped scripts and the vision callback values were measured in the original (`run-sight.ps1`); the engine fog grid, reveal shape/cadence, fade and defaults are derived from the binary `[exe]`. Live fade time unit, AI fog, minimap fog shading and some engine enemy/HUD rendering under fog remain `[open]`. Hussars now models the engine strength grid and fade in `FogGrid`/`FogOfWar` for the human skirmish player; the simulation, AI and targeting still do not use fog.

## Source

- `data/scripts/lib/unit.script`: `_unit_InitBase` / `SetObjBaseSearchBuildVisionScore` (sets `objprop.vision`, integer 0..8), `_unit_GetVision` (radius callback), `_unit_SearchVictimOnProgress` (target visibility check, a stub).
- `data/scripts/lib/player.script`: `_player_UpdateFOW` (which players share one fog, and when fog is on); upgrade effects `gc_upg_type_balloon`, `gc_upg_type_geology`.
- `data/scripts/lib/misc.script`: `_misc_GetOrCreateFogReveal`, `_misc_RemoveFogReveal`, `_misc_GetFogReveal`; `scripts/lib/scenario.script` `gc_trigger_action_map_revealZone` (`FOWBuildFull`); `scripts/common.inc/onloadfull.inc` (`AddFOWObjects`); `scripts/misc/projectile.inc/{ondestroy,dodeath,onstopevent,onterraincollide}.inc` (`DelFOWObjects`).
- Script calls into the engine FOW API: `ClearFOWPlayers`, `AddFOWPlayers`, `SetFOWDovFunc`, `SetFOWEnable`, `GetFOWEnable`, `GetFOWLOSData`, `FOWBuildFull`, `AddFOWObjects`, `DelFOWObjects`. Nothing else about the fog algorithm is exposed to scripts.
- Engine FOW implementation in `cossacks.exe` (binary analysis, `[exe]`): per-player FOW manager/strength grid plus a separate renderer fade grid; defaults are set in the engine constructors and no shipped script overrides them.
- Consumers of visibility: `scripts/lib/control.script` `_control_GetUnitUnderCursor`; `scripts/lib/gui.script` highlight/resource loop; `gui/menu.inc/doprogress.inc` building HUD markers; `scripts/lib/ai.script` `_ai_FillOreList`.
- Importer: `GameImporter` runs `_unit_InitBase` on a fresh `TObjProp` and stores it in `GameData.ObjectData.Prop`; `vision` (raw 0..8) is therefore imported and checked against the almanac by `Parity.cs` (`AlmanacShape`). `UnitType.FromScript` now reads it as `Vision`, exposing `VisionRadius = 20 + 4 * Vision`.

## Rules

### Sight radius source

Formula (`unit.script` `_unit_GetVision`) `[script]`:

```
if hnd is a fogreveal object:          res := floor(TProj.dx)          // scenario zone radius
else if object is script-visible, not bdead and bbuilt:
    res := floor(cBaseVal + cModVal * gObjProp[cid][id].vision)
    // cBaseVal = 20, cModVal = 4 (commented older values: 18, 3.6, 3.75)
else:                                   res := 0
```

So radius is `20 + 4 * vision` whole tiles; unbuilt (`bbuilt = false`), dead or script-hidden objects give 0. Raw `vision` defaults to 0 (most buildings never set it), giving a 20-tile radius. Nation overrides are chosen by the last three letters of the sid (e.g. `pikemansco`, `archerdip`), not by the owning country `[script]`.

| Raw `vision` | Radius (tiles) | Examples (`unit.script` `_unit_InitBase`) `[script]` |
|---:|---:|---|
| 0 | 20 | most buildings (town centre, house, barracks, mill, storehouse, academy, walls, mines; none sets vision); `unitbox` |
| 1 | 24 | pikeman default, roundshier/swordsman, most peasants, musketeerpol/highlander/jannisary, archertur, priest, reiter, cannon, howitzer, mortar, fishboat, ferry, officer rus |
| 2 | 28 | musketeer default, archer default, lightinfantry, officer default, pikeman18, grenadier, croat, wingedhussar, galley, misc yurt/command centre |
| 3 | 32 | hussar default, cuirassier, dragoon default, cossacksich, port, tower, blockhouse, peasant rus, officer tur |
| 4 | 36 | chasseur, jagerswi, peasant ukr, officer18, chaika, hussarswi, tatar |
| 5 | 40 | some drummers, hussarpru, dragoon18pie |
| 6 | 44 | drummer default (musicians span 5..8 by nation) |
| 7 | 48 | drummer tur, hetman |
| 8 | 52 | some drummers, frigate/xebec/battleship, misflagman |

Scenario `fogreveal` objects (`misc.script` `_misc_GetOrCreateFogReveal`) are hidden misc objects added with `AddFOWObjects`; their radius is the scenario trigger zone radius (`scenario.script` `map_revealZone`, stored in `TProj.dx`), removed with `DelFOWObjects` when the object dies and rebuilt by `FOWBuildFull`.

### Reveal shape and timing

- `_player_UpdateFOW(plInd)` (`player.script`) rebuilds the FOW player list: the interface player plus every player on the same team (`gPlayer[i].team = team`, with a player-0 neutral exception); then `SetFOWDovFunc('_unit_GetVision')` and `SetFOWEnable(bFOW)` `[script]`. The engine keeps a FOW grid per player/team, so team sharing comes from this list `[script]` + `[exe]`.
- FOW is forced **off** when the player has the balloon upgrade (`bballoon`; `gc_upg_type_balloon` disables FOW for the player and allies) or map setting `gc_mapsettings_balloon_with`, when `victorystate <> none` (game over), or when `gbool_editor_fogofwar` is false (editor/spectator) `[script]`.
- Scripts only re-run `_player_UpdateFOW` on player/interface switch (`_control_SetPlayer`), map load/init (`initmapgen.inc`), balloon upgrade and game end. There is no script-side per-tick vision pass or timer `[script]`; the engine calls the vision callback `_unit_GetVision` during its own FOW cycle `[script]` + `[exe]`.
- **Grid and coordinates `[exe]`:** one cell per full map tile, grid dimensions = map width x height in tiles (not the 0.5-tile collision grid). World-to-cell mapping is `cellX = Floor(W/2 + x)`, `cellZ = Floor(H/2 + z)` with world coordinates in tile units from the map centre; out-of-range lookups return 0 and out-of-map objects do not seed.
- **Strength model `[exe]`:** each cycle commits the previous cycle's strengths to the value `GetFOWLOSData` reads, zeroes the working cycle, and scans all objects of the FOW player list plus direct FOW objects. Each object calls the script callback (`_unit_GetVision`; default `DefDov = 1` if unset) at its tile cell and seeds `max(cellStrength, radius)`. The distance transform yields `cellStrength = max over sources of max(0, R - Round(Euclidean distance in cells))`; a cell is visible iff committed strength `> 0` (i.e. `Round(distance) < R`). Sight shape is therefore a **tile-quantized Euclidean circle** centred on the object's cell, symmetric, with **no cone/direction and no terrain, tree, building, wall or elevation line-of-sight occlusion** found.
- **Cadence `[exe]`:** the engine cycles through 3 phases per update call (seed, X sweep, Y sweep), so a full cycle takes 3 renderer updates (plus extra calls if the object scan hits the `FillMaxNum` budget, default 1000 objects per update call, resumed on the next call). Because the commit happens at the start of the next cycle, `GetFOWLOSData` lags about one cycle (~3 frames). `FOWBuildFull` runs seed and sweeps immediately, commits, and snaps the fade cells to clear/fog.
- **No memory `[exe]`:** the grid has no persistent explored state; every cell is reset and recomputed each cycle. Dead, script-hidden or unbuilt objects return radius 0 from `_unit_GetVision` and never seed. When a source is removed or dies, its ground fades back to fog once its cycle has been replaced (one-cycle commit lag). Scenario `fogreveal` objects are scanned each cycle only while their handle stays in the `AddFOWObjects` list.
- **Fade and render defaults `[exe]`:** per-cell target fog is `0` (clear) when committed strength `> 0`, else `1` (fogged). On target change, `start = current` and the cell timestamp is set to now; `frac = clamp((now - startTime) * rate, 0, 1)`, `current = lerp(frac, target, start)` clamped between start and target. Default `LerpFactor = 1.0`; if the DateTime flag is false (default) `rate = LerpFactor`, otherwise `rate = timerRatio * LerpFactor`. Default colour is opaque black RGBA `(0,0,0,1)`, Elevation `0.0`, PCF smoothing off (factor 0.75), AA smoothing off (factor 1.0), textured false; `SetFOWEnable` leaves fog off until enabled. The fade time unit is inferred (likely game seconds), not measured live `[open]`.

### Fog states

- Scripts distinguish only "fog enabled" and point visibility `GetFOWLOSData(x, z) > 0` `[script]`.
- The engine grid has only visible (> 0) versus fogged (0) strength, rendered as an opaque black overlay that fades between clear and fog `[exe]`. There is **no third explored/remembered state** and no permanent explored shading.
- Remembered buildings/terrain: the FOW grid keeps no memory of previously seen cells or objects `[exe]`. When an enemy building leaves sight its cells turn fogged; whether the engine renderer draws a ghost/dim last-seen building, hides the mesh, or keeps a minimap marker is untraced engine rendering `[open]`.
- What scripts do with the states:
  - Cursor picking: `_control_GetUnitUnderCursor` returns 0 for an object whose position fails `GetFOWLOSData(...) > 0` when FOW is on, so an object in fog cannot be hovered or clicked on the map `[script]`.
  - Resource markers on screen HUD: `gui.script` and `doprogress.inc` show a resource HUD marker only when its position is in LOS, except the geology upgrade (`bgeology`), which shows all markers and dims those not in LOS to blend 0.5 `[script]`.
  - Own vs enemy visibility, health bars, projectiles and selection rings under fog: engine `[open]`.
- Fog is shared across the whole team by `_player_UpdateFOW` `[script]`.
- `_unit_GetVision` also gates on `GetGameObjectVisibleByHandle` and `bbuilt`, so units hidden by script visibility (inside a transport/building, editor trigger) and unbuilt buildings contribute 0 radius and never seed `[script]` + `[exe]`.
- The geology upgrade also marks env mines on the minimap (`misc.script` `_misc_UpdateMiniMapPrimitives`), and the balloon upgrade disables fog entirely `[script]`.
- Scenario reveal: `fogreveal` radius is `floor(TProj.dx)`, seeded as a grid radius in cells/tiles; the object is rescanned every cycle while it remains in `AddFOWObjects`, and `DelFOWObjects` stops it `[script]` + `[exe]`. The exact trigger-zone-to-`dx` conversion is script-side.

### Interaction with targeting/AI

- **Unit target search:** `_unit_SearchVictimOnProgress` (`unit.script`) has `bvisible := True; // CheckVisibility function in C1` — frozen on, no FOW test. The enemy scan grid (`_unit_SearchEnemyScanCells*`) contains units of all players and never calls `GetFOW*` `[script]`. Whether hidden units are still in the scan grid is engine-side but the script does not filter them `[open]`.
- **AI:** `ai.script` has no `GetFOW*` call; `_ai_FillOreList` checks only `GetGameObjectVisibleByHandle` for env ore objects `[script]`. Whether the AI sees through fog or is given only visible objects by the engine is not in script `[open]`.
- **Human selection and HUD:** blocked by `GetFOWLOSData` as above (cursor, resource markers) `[script]`.
- **Minimap:** units/buildings become primitives through `_misc_UnitCreateMiniMapPrimitive` / `_misc_UnitUpdateMiniMapPrimitive`, gated on `GetGameObjectVisibleByHandle` (script visibility); there is no `GetFOW*` call in that path, and no link from the engine FOW grid to the minimap code has been found, so whether fog hides enemy minimap dots or shades minimap terrain is engine rendering `[open]`.
- **Movement/orders/ballistics:** no script checks FOW; fog does not change pathing, damage, projectiles or capture `[script]`.

## Measured checks

- **Sight radius measured in the original** (`tools/parity_mod/run-sight.ps1`, editor build 3154226, 2026-12-14): `_unit_GetVision` called on living built units returns `20 + 4 * raw vision`: `peaeng` raw 1 -> 24, `pikeman` raw 1 -> 24, `musketeer` raw 2 -> 28, `drummer` raw 6 -> 44, `hussar` raw 3 -> 32, `priest` raw 1 -> 24 `[measured]`. The same probe logged `_misc_GetUnitNameBySID` returning non-sid text for `engcen`, `eurmil`, `rustem`, `pikeman`, `eng`, `peaeng` (editor language was Russian, so it confirms the lookup chain, not the English strings).
- `tests/Hussars.Tests/FogGridTests.cs` covers our grid (9 tests): exact rounded Euclidean strengths and circle boundary, radius 1 only reveals its cell, centred mapping/out-of-range 0, out-of-map sources never seed, multi-source max, radius-0 sources never seed, one-cycle commit lag and no memory after removal, timestamp fade lerp/clamping/LerpFactor, per-player grid isolation.
- **Engine-derived** `[exe]`: reveal shape and no LOS, 3-phase cadence and commit lag, FillMaxNum 1000, no explored state, fade formula/defaults, opaque black colour, smoothing off.
- Still unmeasured (needs a running game session): exact fade time unit, live fade/cover timing, engine rendering of hidden enemies/projectiles/health bars, remembered building visuals, minimap fog shading, AI fog knowledge, balloon/geology runtime behaviour.

## Open questions

- **o_sight_radius: confirmed** by `run-sight.ps1`: `_unit_GetVision` returns `20 + 4 * raw vision` for living built units (six samples); the radius is in grid cells/tiles and the grid uses the map-centered tile mapping `[exe]`. `[measured]`
- **o_sight_shape: confirmed `[exe]`:** tile-quantized Euclidean circle, symmetric around the object's cell, strength `max(0, R - Round(cell distance))`, visible iff `> 0`; no cone/direction and no terrain/tree/building/wall/elevation LOS occlusion found. Live visual edge appearance (smoothing off) is not screenshot-measured.
- **o_reveal_timing: confirmed `[exe]` except time unit:** engine recomputes every cycle (3-phase seed/X/Y, one phase per update call, ~3 frames; FillMaxNum 1000 objects per call) with one-cycle commit lag; cells reset every cycle; dead/hidden radius 0 stops seeding; visibility fades toward clear/fog with `frac = clamp(elapsed * LerpFactor, 0, 1)`, default LerpFactor 1.0. Whether the timestamp unit is game seconds or real time and the observed cover duration are still `[open]`.
- **o_fog_states: confirmed `[exe]`:** only visible (> 0) vs fogged intensity; opaque black RGBA `(0,0,0,1)` fade, no explored/dim remembered state, PCF/AA smoothing off by default. Exact per-material engine rendering (terrain/water/buildings/units) is not live-measured.
- **o_remembered_buildings: grid memory confirmed none `[exe]`;** renderer behaviour when an enemy building leaves sight (hidden, ghost, dimmed, minimap marker) and destroyed-unseen handling remain `[open]`.
- **o_unbuilt_vision: confirmed:** `bbuilt = false` gives radius 0 `[script]` and radius 0 never seeds the engine grid `[exe]`.
- **o_scenario_reveal: confirmed `[script]` + `[exe]`:** `fogreveal` radius `floor(TProj.dx)` seeds while the object handle stays in `AddFOWObjects`; scanned each cycle, removed with `DelFOWObjects`; `FOWBuildFull` rebuilds immediately. Exact trigger-zone-size to `dx` conversion is script-side.
- `[open]` **o_enemy_hiding:** are hidden enemy units unselectable/unhoverable (script cursor check says yes), hidden from rendering, health bars, projectiles and targeting; does artillery still auto-acquire hidden targets; do hidden enemies still occlude/collide.
- `[open]` **o_ai_fog:** AI knowledge of enemy units/resources under fog and whether team fog applies to AI players.
- `[open]` **o_balloon_geology:** balloon upgrade turns fog off; geology shows mines on minimap and dimmed resource markers through fog; measure exact dimming and scope (self/ally).
- `[open]` **o_minimap_fog:** no FOW-grid link was found in the minimap script path (`_misc_*MiniMapPrimitive` only checks `GetGameObjectVisibleByHandle`); how the engine shades the minimap terrain with fog and whether it hides enemy dots beyond script visibility remain untraced.
- `[open]` **fade time unit:** default LerpFactor 1.0 is binary-derived, but whether one time unit is a game second (speed-scaled) or real time was not runtime-measured.

## Implementation impact

What exists (read from code):

| Place | What it does |
|---|---|
| `src/Hussars.Sim/FogGrid.cs` | One player's engine-style strength grid: one cell per full tile, centred mapping `Floor(mapDim/2 + worldCoord)` (out of range = 0), `Committed`/`Current` int strength arrays with one-cycle commit lag (`Advance`) and immediate `BuildFull`, exact `max(0, R - Round(Euclidean cell distance))` strength from `FogSource`s (radius floor; <= 0 never seeds), no explored memory. `IsVisibleAt`/`IsVisible` test committed strength > 0. Also holds per-cell fade (`Fog` 0 clear..1 fogged, target clear when visible else fogged, timestamp lerp with `LerpFactor`, clamped; `SnapFade` for FOWBuildFull). Per-player isolation comes from one `FogGrid` per player/team, no shared state. |
| `tests/Hussars.Tests/FogGridTests.cs` | 9 tests covering exact Euclidean strength/rounding, radius-1 cell, centred mapping/out-of-range, out-of-map source, multi-source max, zero-radius sources, commit lag/no memory, fade lerp/clamp/LerpFactor, per-player isolation. |
| `unity/Assets/Hussars/Scripts/Rendering/FogOfWar.cs` | One global `FogGrid` for the viewed player; `Sources` is a list of `(world position, radius)`. First `Refresh` uses `BuildFull` (immediate visible, fade snapped); later refreshes run `Advance` (one refresh commit lag). Per frame updates fade and re-uploads when changed; texture R8 now stores visibility fade (`1 - Fog`, 255 clear .. 0 fog) through `_FogTex`, `_FogRect`; `Alt+F` toggles (disables via zero rect). Tracks `VisibleTiles` (committed visible cells). `IsVisibleAt` checks committed strength. `shortcut: refresh cycles run on the 0.1 s source timer with one-refresh commit lag instead of the engine's 3-phase (~3 update calls) sweep and FillMaxNum 1000 scan budget`. |
| `unity/Assets/Hussars/Shaders/HussarsFog.hlsl` | Samples `_FogTex` R visibility fade (1 clear .. 0 fog); no explored/cloud state, no PCF/AA smoothing; blends surfaces toward opaque black (RGBA 0,0,0,1) by fog amount; minimap view linearly darkens by visibility. Actor shader still clips below 0.30 visibility. Used by terrain, water, actor and sprite shaders. |
| `unity/Assets/Hussars/Scripts/Rendering/LandscapeDemo.cs` | Still the only demo that adds fog sources with placeholder radii (`UnitSight = 18`, `BuildingSight = 28`); enemy units are drawn normally; first `Refresh` builds full immediately. |
| `unity/Assets/Hussars/Scripts/Game/SkirmishGame.cs` | Attaches `FogOfWar` and `Minimap`. `UpdateFog` fills human-player living, built units/buildings with `VisionRadius = 20 + 4 * vision` every 0.1 s (engine cadence shortcut as above); enemy visuals are destroyed/filtered while `IsVisibleAt` is false; minimap enemy dots are shown only while `IsVisibleAt` is true (port rule; script minimap only checks script visibility). |

Missing / places that do not use fog:

- `src/Hussars.Sim` (`World`, targeting, AI bot, `SkirmishSession`) never references `FogGrid`; vision has no effect on simulation, targeting, AI knowledge, orders or minimap data. `UnitType.Vision`/`VisionRadius` exist and `SkirmishGame` uses them; the sim AI does not.
- Only the human player's fog is built in skirmish (`FogGrid` supports one grid per player/team, but no per-player manager or AI/other-player visibility is wired). No team-fog sharing, balloon/geology upgrades, scenario reveals, per-type building vision nuance, or script-hidden sources; `LandscapeDemo` still uses 18/28 constants; no selection/HUD gating, no line-of-sight blocking (matching the engine's no-LOS grid); no FillMaxNum 1000 budget or 3-phase cadence; fade uses Unity `Time.time` real/scaled seconds (engine time unit unmeasured).
- To match further: expose/feed per-player or team grids where AI or multiplayer visibility matters, decide measured/open rules for AI fog, enemy HUD/minimap hiding, remembered building rendering and balloon/geology, and keep targeting/AI aligned with whatever `o_*` rows show (scripts do not filter targeting).
