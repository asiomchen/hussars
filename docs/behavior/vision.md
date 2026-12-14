# Vision and fog of war

**Status:** vision radius formula and fog control are read from the shipped scripts; the radius formula and fog control are read from the shipped scripts and the vision callback values were measured in the original (`run-sight.ps1`); the fog integration itself (shape, line of sight, reveal/cover timing, shading, remembered objects, enemy hiding) is engine-only and `[open]`. Hussars has a tile fog grid used only by the Unity `LandscapeDemo`; the simulation, AI and skirmish do not use fog at all.

## Source

- `data/scripts/lib/unit.script`: `_unit_InitBase` / `SetObjBaseSearchBuildVisionScore` (sets `objprop.vision`, integer 0..8), `_unit_GetVision` (radius callback), `_unit_SearchVictimOnProgress` (target visibility check, a stub).
- `data/scripts/lib/player.script`: `_player_UpdateFOW` (which players share one fog, and when fog is on); upgrade effects `gc_upg_type_balloon`, `gc_upg_type_geology`.
- `data/scripts/lib/misc.script`: `_misc_GetOrCreateFogReveal`, `_misc_RemoveFogReveal`, `_misc_GetFogReveal`; `scripts/lib/scenario.script` `gc_trigger_action_map_revealZone` (`FOWBuildFull`); `scripts/common.inc/onloadfull.inc` (`AddFOWObjects`); `scripts/misc/projectile.inc/{ondestroy,dodeath,onstopevent,onterraincollide}.inc` (`DelFOWObjects`).
- Script calls into the engine FOW API: `ClearFOWPlayers`, `AddFOWPlayers`, `SetFOWDovFunc`, `SetFOWEnable`, `GetFOWEnable`, `GetFOWLOSData`, `FOWBuildFull`, `AddFOWObjects`, `DelFOWObjects`. Nothing else about the fog algorithm is exposed to scripts.
- Consumers of visibility: `scripts/lib/control.script` `_control_GetUnitUnderCursor`; `scripts/lib/gui.script` highlight/resource loop; `gui/menu.inc/doprogress.inc` building HUD markers; `scripts/lib/ai.script` `_ai_FillOreList`.
- Importer: `GameImporter` runs `_unit_InitBase` on a fresh `TObjProp` and stores it in `GameData.ObjectData.Prop`; `vision` (raw 0..8) is therefore imported and checked against the almanac by `Parity.cs` (`AlmanacShape`). `UnitType.FromScript` does not read it yet.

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

- `_player_UpdateFOW(plInd)` (`player.script`) rebuilds the FOW player list: the interface player plus every player on the same team (`gPlayer[i].team = team`, with a player-0 neutral exception); then `SetFOWDovFunc('_unit_GetVision')` and `SetFOWEnable(bFOW)` `[script]`.
- FOW is forced **off** when the player has the balloon upgrade (`bballoon`; `gc_upg_type_balloon` disables FOW for the player and allies) or map setting `gc_mapsettings_balloon_with`, when `victorystate <> none` (game over), or when `gbool_editor_fogofwar` is false (editor/spectator) `[script]`.
- Scripts only re-run `_player_UpdateFOW` on player/interface switch (`_control_SetPlayer`), map load/init (`initmapgen.inc`), balloon upgrade and game end. There is no script-side per-tick vision pass or timer `[script]`; the engine calls the vision callback continuously `[open]`.
- Shape of a reveal (circle, tile cells, throttled scan), line-of-sight blocking by terrain/height/trees/buildings, whether reveal is instant or fades in, and how long explored ground takes to darken after a scout leaves are all engine-side `[open]`. The API name `GetFOWLOSData` suggests line-of-sight data, but the scripts only test `> 0` `[script]`.

### Fog states

- Scripts distinguish only "fog enabled" and point visibility `GetFOWLOSData(x, z) > 0` `[script]`. Unexplored vs explored-but-hidden shading, alpha values, and whether a remembered enemy building stays visible (ghost/dim) or disappears are engine-side `[open]`.
- What scripts do with the states:
  - Cursor picking: `_control_GetUnitUnderCursor` returns 0 for an object whose position fails `GetFOWLOSData(...) > 0` when FOW is on, so an object in fog cannot be hovered or clicked on the map `[script]`.
  - Resource markers on screen HUD: `gui.script` and `doprogress.inc` show a resource HUD marker only when its position is in LOS, except the geology upgrade (`bgeology`), which shows all markers and dims those not in LOS to blend 0.5 `[script]`.
  - Own vs enemy visibility, health bars, projectiles and selection rings under fog: engine `[open]`.
- Fog is shared across the whole team by `_player_UpdateFOW` `[script]`.
- `_unit_GetVision` also gates on `GetGameObjectVisibleByHandle` and `bbuilt`, so units hidden by script visibility (inside a transport/building, editor trigger) and unbuilt buildings contribute 0 radius `[script]`.
- The geology upgrade also marks env mines on the minimap (`misc.script` `_misc_UpdateMiniMapPrimitives`), and the balloon upgrade disables fog entirely `[script]`.

### Interaction with targeting/AI

- **Unit target search:** `_unit_SearchVictimOnProgress` (`unit.script`) has `bvisible := True; // CheckVisibility function in C1` — frozen on, no FOW test. The enemy scan grid (`_unit_SearchEnemyScanCells*`) contains units of all players and never calls `GetFOW*` `[script]`. Whether hidden units are still in the scan grid is engine-side but the script does not filter them `[open]`.
- **AI:** `ai.script` has no `GetFOW*` call; `_ai_FillOreList` checks only `GetGameObjectVisibleByHandle` for env ore objects `[script]`. Whether the AI sees through fog or is given only visible objects by the engine is not in script `[open]`.
- **Human selection and HUD:** blocked by `GetFOWLOSData` as above (cursor, resource markers) `[script]`.
- **Minimap:** units/buildings become primitives through `_misc_UnitCreateMiniMapPrimitive` / `_misc_UnitUpdateMiniMapPrimitive`, gated on `GetGameObjectVisibleByHandle` (script visibility); there is no `GetFOW*` call in that path, so whether fog hides enemy minimap dots is engine behaviour `[open]`.
- **Movement/orders/ballistics:** no script checks FOW; fog does not change pathing, damage, projectiles or capture `[script]`.

## Measured checks

- **Sight radius measured in the original** (`tools/parity_mod/run-sight.ps1`, editor build 3154226, 2026-12-14): `_unit_GetVision` called on living built units returns `20 + 4 * raw vision`: `peaeng` raw 1 -> 24, `pikeman` raw 1 -> 24, `musketeer` raw 2 -> 28, `drummer` raw 6 -> 44, `hussar` raw 3 -> 32, `priest` raw 1 -> 24 `[measured]`. The same probe logged `_misc_GetUnitNameBySID` returning non-sid text for `engcen`, `eurmil`, `rustem`, `pikeman`, `eng`, `peaeng` (editor language was Russian, so it confirms the lookup chain, not the English strings).
- `tests/Hussars.Tests/FogGridTests.cs` covers only our own grid: circle reveal marks tile centres, `BeginFrame` keeps `Explored`, off-map reveal clamps (3 tests).
- Still unmeasured (engine-side, needs a running game session): reveal shape/LOS, reveal and cover timing, fog colours and remembered objects, enemy hiding, minimap fog, AI fog knowledge, balloon/geology behaviour.

## Open questions

- **o_sight_radius: confirmed** by `run-sight.ps1`: `_unit_GetVision` returns `20 + 4 * raw vision` for living built units (six samples); the unit (tiles) and centre origin are still assumed - no distance test has been run yet. `[measured]`
- `[open]` **o_sight_shape:** circle, tile-aligned scan cells, or LOS ray blocked by trees, buildings, walls, elevation? Does fog reveal behind a mountain ridge? Is the shape symmetric or a cone facing the unit?
- `[open]` **o_reveal_timing:** instant on entering radius or gradual/fade; engine update rate; does a dead unit stop revealing the same tick (`bdead` → radius 0) and how fast does the area darken again?
- `[open]` **o_fog_states:** three states (unexplored black, explored dim, visible clear) and their colours/alpha on terrain, water, buildings and units; is enemy terrain colour remembered; are trees/fields remembered.
- `[open]` **o_remembered_buildings:** when an enemy building leaves sight, is it hidden completely, dimmed, drawn as last-seen ghost, or kept on the minimap? Same for a building destroyed while unseen.
- `[open]` **o_enemy_hiding:** are hidden enemy units unselectable/unhoverable (script cursor check says yes), hidden from rendering, health bars, projectiles and targeting; does artillery still auto-acquire hidden targets.
- `[open]` **o_unbuilt_vision:** confirm a construction site gives 0 vision (`bbuilt` condition) until finished.
- `[open]` **o_ai_fog:** AI knowledge of enemy units/resources under fog and whether team fog applies to AI players.
- `[open]` **o_balloon_geology:** balloon upgrade turns fog off; geology shows mines on minimap and dimmed resource markers through fog; measure exact dimming and scope (self/ally).
- `[open]` **o_minimap_fog:** how fog shades the minimap texture and whether enemy dots use FOW or only script visibility.
- `[open]` **o_scenario_reveal:** whether `fogreveal` radius is in tiles and whether it reveals permanently (currently `DelFOWObjects` only on object death).

## Implementation impact

What exists (read from code):

| Place | What it does |
|---|---|
| `src/Hussars.Sim/FogGrid.cs` | One grid of 1-tile squares, row-major by z (`Cells[tz * Width + tx]`). States `Unexplored=0`, `Explored=1`, `Visible=2`. `BeginFrame` demotes `Visible` to `Explored`. `Reveal(x, z, radius)` marks tile **centres** within a Euclidean circle (3x3-style cell test), clamped to map bounds. No LOS, no per-player ownership, no timing. |
| `tests/Hussars.Tests/FogGridTests.cs` | 3 tests: circle reveal, remembered tiles, edge clamping. |
| `unity/Assets/Hussars/Scripts/Rendering/FogOfWar.cs` | One global `FogGrid` per map; `Sources` is a list of `(world position, radius)`. Every 0.1 s: `BeginFrame`, reveal each source, upload R8 texture (0/127/255) through global `_FogTex`, `_FogRect`. `F` toggles fog (disables via zero rect). Tracks `VisibleTiles`. |
| `unity/Assets/Hussars/Shaders/HussarsFog.hlsl` | Samples `_FogTex` bilinearly and returns a brightness multiplier (unexplored 0, explored ~0.4, visible 1); used by terrain, water and actor shaders. It only darkens, it does not hide or desaturate enemy objects. |
| `unity/Assets/Hussars/Scripts/Rendering/LandscapeDemo.cs` | The only place that adds fog sources: player0 units radius `UnitSight = 18`, player0 buildings radius `BuildingSight = 28` (both placeholder constants, not from unit data). Enemy units are spawned and drawn normally; no enemy hiding. |

Missing / places that do not use fog:

- `src/Hussars.Sim` (`World`, targeting, AI bot, `SkirmishSession`) never references `FogGrid`; vision has no effect on simulation, targeting, AI knowledge, orders or minimap data. `UnitType.FromScript` drops `Prop["vision"]`, so the per-type sight radius is not available to the sim or view.
- `FogOfWar` is not attached in `SkirmishGame`; skirmish has no fog at all. `LandscapeDemo` uses constant 18/28 radii instead of `floor(20 + 4 * vision)`, ignores built/dead state, teams, balloon/geology upgrades and scenario reveals, has one grid (no per-player/team fog), no explored-memory of buildings, no selection/HUD gating, and no line-of-sight blocking.
- To match: expose vision from `Prop["vision"]` (raw 0..8, `VisionRadius = 20 + 4 * v` when built/alive), attach `FogOfWar` in skirmish and feed sources from living units/buildings per player/team, decide per measured results about LOS/remembered buildings/enemy hiding/minimap shading, and keep targeting/AI rule aligned with whatever `o_*` rows show (the script currently does not filter targeting).
