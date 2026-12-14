# Parity run sheet (PLAN P6)

Numbers measured in the original Cossacks 3 on Windows, next to the same scenarios played by Hussars. Only numbers and notes go in this folder: no game files and no screenshots.

Game: Steam build **3154226**, same as the Mac. Before measuring, `hussars-headless info` must show the same import fingerprint on both machines (`dda4fdce9aac8e14…`).

## The files

One CSV per area: `timing.csv`, `combat.csv`, `naval.csv`, `economy.csv`, `maps.csv`.

| Column | Meaning |
|---|---|
| `scenario` | id, the same on every row of a scenario |
| `kind` | how our side plays it (`upgrade` (an academy upgrade: per_min is the value it changes, seconds the research time), `battle`, `walk`, `hits`, `turn`, `volley`, `shipturn`, `shipchannel`, `gather`, `mine`, `build`, `train`, `price`, `upkeep`, `famine`, `map`). `manual` rows are measured by hand and never simulated |
| `settings` | `key=value;key=value`: what to set up. The headless runner reads it, so change it only when the original's setup differs |
| `run` | 1, 2, 3 … one row per run of the original |
| `notes` | free text (first row of a scenario holds how to measure it) |
| the rest | one column per measured value. **Empty = not measured.** A row with at least one number counts as a run |

The files start as templates: each scenario has its rows ready (10 for fights, 3 to 5 for slow or deterministic ones, 1 for single units and maps). Fill the cells; add rows if you do more runs. Dot as decimal point. Lines starting with `#` are comments.

## Running ours

```
hussars-headless parity-run [--area combat] [--scenario c_pike_musk] [--seeds 10] [--ours]
```

Plays our side with seeds 1..10 and prints, per measure, ours (mean, sd, range) against the original (mean, sd, range, n) and the accepted interval. `--ours` also prints our numbers for scenarios with no original run yet (the baseline). The exit code is 1 when anything is outside tolerance. `hussars-headless map-stats file.map` prints the `maps.csv` columns for a map the original saved.

The test `ParityAgainstOriginalTests` (in `Hussars.Tests`) does the same comparison with 3 seeds on the committed numbers. It is skipped for an area while that area's CSV has no run, and when there is no game install (CI).

### Visual comparison in Unity

Export the same battle runs with the optional replay flag.

```text
dotnet run -c Release --project src/Hussars.Headless -- parity-run --area combat --scenario c_pike_musk --seeds 5 --replay-dir .artifacts/parity-replays
```

In the Unity Editor, choose **Hussars → Parity Battle Replay**, open a JSON replay, and use **Play**, **Zoom**, or the time slider. To compare with the original on the same clock, open the matching single-battle `cos_*.log` from the measuring runner. The colored lines mark the original armies' mean x positions. The original log provides counts, HP and army centers at its sample times. Logs written since `ParityLog` records `PARITY pos` lines also hold every unit's position: the viewer then floats a pale-blue (A) or orange (B) ball above each living unit of the original, next to our models.

Frames without opening the editor (the camera follows the fight; give the original log of the same seed):

```text
Unity.exe -batchmode -projectPath unity -executeMethod Hussars.EditorTools.ParityReplayWindow.RenderBatch -replay .artifacts/parity-replays/combat-c_pike_musk-1.json -log cos_xxxxxx.log -out .artifacts/parity-frames -times 6,10,14,18,22,26,30 -width 700 -height 350
```

For numbers instead of pictures, `tools/parity_mod/compare-replay.ps1` (counts, HP and army centers over time, plus milestones such as "B down to 50 men") and `tools/parity_mod/compare-geometry.ps1` (army depth, width, front and back, from the `PARITY pos` lines) line our replays up with the original's logs second by second.

The replay contains Hussars' unit positions, headings and HP, sampled eight times per game second. The viewer builds models from the local game install and uses walk and idle poses for inspection. Exporting replays preserves the parity comparison and its exit code, including failed comparisons.

## Tolerances

| Area | Rule |
|---|---|
| timing | our mean within 5% of the original's mean, or inside the range of its runs (the original varies between runs too: its first hits spread 10%) |
| combat, naval fights | our mean falls inside the original's `[min, max]` widened by 10% (counts get 1 more, hit points 50, kills per shot 0.5) |
| naval speed and turning | within 5% |
| economy | within 5% (0.5 absolute near zero) |
| maps | within 15% (0.01 absolute near zero), one original map against our mean over 10 seeds |

## Game settings for every scenario

- Game speed **normal**, **no peace time**, no fog or victory conditions getting in the way.
- Nation England (`eng`) unless `settings` says otherwise (the Scottish swordsman is `sco`).
- Fights use flat, open ground and enough resources to pay for every shot. The front ranks start at `x=-gap/2` and `x=+gap/2`, facing each other in blocks 10 wide with 0.6 tiles between men. At time zero, side A attack-moves to `(+gap, 0)` and side B to `(-gap, 0)`.
- Economy: scenario by scenario, start with plenty of the other resources. Peasants on the order named. Game speed normal, so game-seconds are real seconds.
- Recordings at 60 fps if a stopwatch is needed; count frames, not wall-clock.

## How to measure each area

**timing.csv** (single units, 1 to 3 runs)
- `walk_*`: one unit, order to a point 20 tiles away on flat ground. `seconds` = stop to stop.
- `hit_*`: one unit attacks a unit that does not fight back. `first_hit_s` = attack order to the first damage; `interval_s` = mean time between the following hits. The musketeer's `interval_s` is its reload.
- `turn_musketeer_NNN`: the target stands NNN degrees off the musketeer's facing, 12 tiles away. `first_hit_s` as above. The row where it equals `turn_musketeer_000` is the largest angle it fires without turning (ours: 5°).
- `noattackclip_unit`: manual. Find a fighting unit that has no attack clip, if any (ours show `cycle 0.5s` in `hussars-headless battle`).

**combat.csv**
- `c_*` fights: `duration_s` = attack order to the last death (or 5 minutes), `alive_a` / `alive_b` = survivors, `hp_a` / `hp_b` = total hit points of the survivors. Side A is the left one.
- `c_pike_mirror`: note which side wins each run (ours: always B).
- `c_pike_line`, `c_pike_hold`: side B is a LINE120 squad with officer and drummer; in `hold` it stands until hold mode shows. Note which side of the formation faces the enemy and how long hold mode takes after it stops.
- `v_cannon_*`: one cannon, 5 shots at the middle of 100 pikemen that do not move, at the distance in `settings`. Count the dead and the hit points lost; divide by 5.
- `v_mortar_building`: manual. The mortar cannot target men; fire it at a barracks with men packed around it.

**naval.csv** uses open water for fights, the 40-tile frigate speed run, and the frigate turn. Use `tools/parity_mod/run-pilot.ps1 -OpenWater` with the battle row's settings. For the turn, send the frigate to a point 20 tiles behind it and record the time until its heading is within 10 degrees of the ordered bearing. For `n_frigate_channel`, cut a 1-tile-wide opening through a 3-tile land strip that spans the map. Start the frigate facing the opening, 8 tiles from the center of the strip, and order it to a point 8 tiles past the center. Record `passes` as 1 if it reaches the other side within 120 game seconds, or 0 if it stays blocked. `tools/parity_mod/run-timing.ps1` captures both timing rows and the channel.

**economy.csv**
- `e_gather_*`: 10 peasants, the resource 6 tiles from the storehouse (food: from a mill's fields), 5 minutes. `per_min` = total / 5. Wood and stone are measured (2 runs, `run-gather.ps1`); food waits for mills and fields (P7).
- `e_mine_gold_N`: gold mine with N peasants inside, 3 minutes (the rate is fixed, so 5 is not needed), `per_min` = total / 3, 2 runs (`run-mine.ps1`). Steps: 2 or 3 gold about every 0.46 s with 3 inside.
- `e_build_*`: `seconds` from the first hammer hit to the finished building, N peasants (3 runs each; the third came from the builder-count probe).
- `e_train_*`: `seconds` from ordering to the unit standing, with living places free.
- `e_price_*`: the price shown when ordering the 1st, 10th and 50th unit (`have` = how many you own). Fill the resource columns that are not zero.
- `e_upkeep_musketeer`: food used by 100 musketeers over 1.5 minutes with no peasants working (a fixed rate, one run). `e_famine_musketeer`: food 0, `deaths` of 300 musketeers in 1 minute (3 runs).
- Not in the CSV: how long a field lasts and how sowing works (P7). Note what you see.

**maps.csv** (one run a setting)
1. Settings in the lobby (or the editor's generator): 4 players, size normal, relief and mine density at the middle values (2 and 1), terrain and season as in `settings`.
2. Save the map (`ParitySaveMap` of the measuring mod, or the editor's Save As) and take a top-down screenshot (keep it out of the repo).
3. `hussars-headless map-stats saved.map` prints the seven columns; paste them in.
4. In the desert row, also note whether big forests stand and whether lakes hold water at about -0.83. Look for the straight ridges at pattern edges.

Start points are read as the centre of each owner's units, so the saved map must contain each player's starting units.

**Rendering** (while there): reference frames from fixed camera positions on a saved map and a desert map, into the gitignored `build/references/`.

## Measuring mod

The [measuring mod](../../tools/parity_mod/README.md) includes unattended runners for `c_pike_musk` and single-unit timings. The combat runner samples about once a game second. The timing runner records native movement endpoint and HP-loss events. For other scenarios, use the scenario editor and a stopwatch or a frame-by-frame recording where needed, and record the method in `notes`.

## After the visit

Run `hussars-headless parity-run`, work down the list largest difference first, and name the CSV row in each fix commit. Update `docs/formats/acl.md`, `docs/sim.md` and `docs/formats/mapgen.md`: "likely" becomes "confirmed" or is corrected.

## Wave 2 measurement backlog (from `docs/ui/` and `docs/behavior/`)

Open questions the Wave 1 script reading could not settle, grouped for one Windows visit. Row ids follow the prefixes already planned above (`o_*`, `v_*`, `g_*`, ...); script-only findings and their sources are in the linked docs.

**Vision and minimap (`o_*`, `m_*`; `docs/behavior/vision.md`, `docs/ui/minimap.md`)**
- `o_sight_radius`: **confirmed** by `tools/parity_mod/run-sight.ps1`: `_unit_GetVision` = `20 + 4 * vision` (peaeng 1->24, pikeman 1->24, musketeer 2->28, drummer 6->44, hussar 3->32, priest 1->24). Still open: origin/distance check and a building (raw 0 -> 20).
- `o_sight_shape`: circle vs tile scan cells, line of sight blocked by trees/buildings/walls/ridges, cone or symmetric.
- `o_reveal_timing`: instant vs fade, update rate, how fast explored ground darkens, dead/unbuilt objects give 0.
- `o_fog_states`: colours/alphas of unexplored, explored and visible terrain/water/units/buildings; remembered enemy buildings when out of sight.
- `o_enemy_hiding`: hidden enemies unselectable/unhoverable (script says yes), hidden from rendering/health bars/projectiles/auto-acquire; `o_ai_fog`: AI knowledge under fog.
- `o_balloon_geology`, `o_minimap_fog`, `o_scenario_reveal`.
- `m_mapping`, `m_render`, `m_fog`, `m_frame_art`, `m_right_click`, `m_alarm`, `m_toggle`: minimap coordinate mapping, terrain/fog rendering and update rate, dots under fog, 240 px box/border art, right-click orders, alarm blink, game-time text.

**HUD, screens and text (screenshots + one running session; `docs/ui/hud.md`, `screens.md`, `lobby.md`, `endgame.md`, `text.md`)**
- Screenshots of: resource bar with values/income, population and idle indicators, in-match clock/speed overlay (engine-drawn; position/format), pause overlay, end-game dialog and the three statistics pages, lobby at each settings state, settings pages.
- `lotofresources` threshold (`showresourcepanel.inc` line 102 literal `not` condition): what the original displays at >= 99,999,999.
- Tooltip rendering: wrapping width, fonts, colour tags, `%value%` on a build-time upgrade, `hint.time` rounding.
- Locale: `style` table/`%include(style;upgradevalue)%` resolution; `misc`/`new`/`editor` tables for English; rich-text and font bitmap mapping.
- Lobby runtime: `resourcestart` Random value actually applied; offline host slot editing; game-speed factors 7/10/14 in game-seconds per real second; full effects of `limit`, `peacetime`, `century18`, `balloon`, `capture`, `marketdip`.
- Endgame: whether `stat.killed` counts units inside a destroyed transport once or per unit; score/stat updates on elimination, ally transfers and market purchases.
- Input/feel: drag threshold in pixels, double-click window, box-selection criterion, stretch-brush solver, cursor art/hotspots, profile defaults, Shift right-click add-order semantics, key repeat rate, placement validity beyond footprint, `C` attach camera dead branch.

**Buildings and orders (`docs/behavior/buildings.md`, `orders.md`)**
- Footprint of even-width masks (`engcen` 14 cells, `enghou` 10) against the original: `_misc_CanPlaceBuilding` vs tree-removal mapping formula; how/when the engine stamps building masks into the collision grid (tag 80); `GetMapCollisionTagInRadius` semantics.
- `gc_BuilderShift = 0.5` measured builder stand distance (sim's `BuilderOutline` unshifted); cache-per-type collision nudge; exit points/`exitMaxDelay` values, entry animations, units released when a mine dies; repair cost (script deducts none) and speed per peasant; death-stage delay time unit (`gc_building_deathtime_0/1 = 30`, mine doubling).
- Peace-time placement restriction (script has only a commented-out mine check); building-on-trees visual/grid rule.
- Orders: what sets `TOrder.bremove`; `locktrg` on right-click; whether building capture or scenario triggers bypass player order entry points; research/training interleaving when an upgrade is pushed first.
