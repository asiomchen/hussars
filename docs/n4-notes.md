# N4 Windows visit notes and checklist (2026-12-17)

Copy-paste checklist for the next Windows visit (PLAN.md N4). Empty results tables are filled here during the visit; only numbers and notes go into `tests/parity/*.csv` and this file. No game files, `.map` saves, logs or screenshots are committed.

## Before the visit

- Steam build **3154226**; `hussars-headless info` must print the same import fingerprint on both machines (`dda4fdce9aac8e14...`; `tests/parity/README.md`).
- Run sheet and tolerances: `tests/parity/README.md`. Measuring mod install/restore, editor launch (`steam_appid.txt` with `333420` next to `editor.exe`, maximize the window), log folder and notes: `tools/parity_mod/README.md`. Close Cossacks 3 and the editor before any runner; runners restore the game files they edit. Logs are in `Documents\cossacks\log\cos_*.log`; filter with `Select-String PARITY`.
- Evidence, local only: `build/references/c3-n4-<yyyy-mm-dd>/<item>/` (`build/` is gitignored). Subfolders used below: `maps/`, `pike-line/`, `mortar/`, `walk/`, `ai-timeline/`, `movement/`, `difficulty/`, `logs/`. Matching frames from our build: `build/references/hussars-n4-<yyyy-mm-dd>/<item>/` with the same numbers.
- Recordings at 60 fps when a stopwatch is needed; count frames, not wall-clock. Game speed normal unless a run says otherwise.

## Open questions at a glance

| Item | State before the visit | Where |
|---|---|---|
| 1. 14 `maps.csv` rows | Open: all 14 rows empty | `tests/parity/maps.csv`; PLAN P4/P6 |
| 2. `c_pike_line`, `c_pike_hold` | Open: both marked manual, 10 runs each empty | `tests/parity/combat.csv`; `p6-notes.md` line 10 |
| 3. `v_mortar_building` | Open: manual row, never simulated | `tests/parity/combat.csv`; `p6-notes.md` line 36 |
| 4. Walk speeds | Plan's five rows **answered** in `tests/parity/timing.csv`; remaining distinct-step families listed optionally | `timing.csv` lines 3-7; section 4 |
| 5. Original AI timeline (5/10/20 min) | Open | PLAN N2 line 205; `docs/ai.md` Open lines 449-453 |
| 6. Movement start delay and arrival block | Observed only (about 1 s for 18 peasants; about 0.3 s in `c_hussar_pike`; ours waits 0) | `reference-play-2026-12-15.md`; `sim.md` line 79; PLAN N1 line 198 |
| 7. Difficulty gates, famine/rebellion odds, AI log checks | Lobby label mapping and `_ai_TryUnitUpgradeEx` open; easy famine answered (`e_famine_musketeer`: 21/16/19 deaths, `economy.csv`); other difficulties unmeasured | `docs/ai.md` Open; `behavior/economy.md` lines 106, 209, 224 |

---

## 1. The 14 `maps.csv` map rows

**Why:** P4/P6 exit: compare our generator's terrain, relief, forest and mine statistics with maps saved by the original. Our stats are seed-independent: `MapStats.Compute` measures `water_share`, `height_sd`, `trees_per_100`, `stones_per_100`, `mines`, `mine_dist`, `start_spacing`; acceptance is within 15% per terrain type (0.01 absolute near zero). Also answers the desert questions in `docs/formats/mapgen.md` Open (missing `desert_forests_big` patterns, lake water near -0.83, straight pattern-edge ridges).

**Steps:**

- [ ] For each row of `tests/parity/maps.csv` set the lobby (or editor's generator) to that row's `settings`: **4 players**, size `0` (Normal), relief `2`, mines `1`, season as in the row (`summer`, `winter`, `desert`), terrain type as in the row. In lobby labels: relief 2 = High Mountains, mines 1 = Medium. Islands rows also use sizes 1, 2 and 3.
- [ ] Keep every player's **starting units** on the saved map: `MapStats.StartsFromUnits` reads each owner's start point as the centre of that owner's units, so the save must have all four players' units (the map-stats output should say `4 start points`).
- [ ] Save the map as `<scenario>.map` with the editor command **Script > ParitySaveMap** (form `scenario`, e.g. `m_land`; it calls `UserProfileSaveMap(name + '.map')`), or with the editor's **Save As**. PLAN line 333 still lists `ParitySaveMap` validation as pending coverage; if it gives nothing usable, use Save As and note that in `notes`.
- [ ] Take a top-down screenshot of each map. For `m_land_desert` also look and note in `notes`: do big forests stand? do lakes hold water at about -0.83? do straight ridges appear at pattern edges (`docs/formats/mapgen.md` Open).
- [ ] Copy the `.map` and screenshot to `build/references/c3-n4-<date>/maps/` as `<scenario>.map` and `<scenario>-top.png`. From the repo root run:
  ```powershell
  hussars-headless map-stats build\references\c3-n4-<date>\maps\m_land.map
  ```
  Check the first output line (`320x320` etc., object count, `4 start points`), then paste the seven numbers printed in the `MapStats.Measures` order into the `maps.csv` row (`run` stays 1): `water_share,height_sd,trees_per_100,stones_per_100,mines,mine_dist,start_spacing`. Add the desert/ridge observations to `notes`.
- [ ] After filling: `hussars-headless parity-run --area maps` (10 seeds of ours) prints ours against the original; `hussars-headless parity-run --area maps --ours` shows our baseline first if wanted. Fixes go to `src/Hussars.Sim/MapGen/`; update `docs/formats/mapgen.md` "likely"/"Open".

**Evidence:** `build/references/c3-n4-<date>/maps/<scenario>.map` + `<scenario>-top.png`.
**Consumes:** `tests/parity/maps.csv`, `MapStats.cs`, `MapGenerator`, `docs/formats/mapgen.md` Open, PLAN P4/P6.

**Results (paste into `tests/parity/maps.csv`):**

| scenario | terrain / size / season | run | water_share | height_sd | trees_per_100 | stones_per_100 | mines | mine_dist | start_spacing | notes (desert / ridges) |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| m_land | Land / 0 / summer | 1 | | | | | | | | |
| m_mediterranean | Mediterranean / 0 / summer | 1 | | | | | | | | |
| m_peninsulas | Peninsulas / 0 / summer | 1 | | | | | | | | |
| m_islands | Islands / 0 / summer | 1 | | | | | | | | |
| m_continents | Continents / 0 / summer | 1 | | | | | | | | |
| m_continent | Continent / 0 / summer | 1 | | | | | | | | |
| m_coastal | Coastal / 0 / summer | 1 | | | | | | | | |
| m_lakes | Lakes / 0 / summer | 1 | | | | | | | | |
| m_rivers | Rivers / 0 / summer | 1 | | | | | | | | |
| m_islands_size1 | Islands / 1 / summer | 1 | | | | | | | | |
| m_islands_size2 | Islands / 2 / summer | 1 | | | | | | | | |
| m_islands_size3 | Islands / 3 / summer | 1 | | | | | | | | |
| m_land_winter | Land / 0 / winter | 1 | | | | | | | | |
| m_land_desert | Land / 0 / desert | 1 | | | | | | | | |

---

## 2. `c_pike_line` and `c_pike_hold`

**Why:** P6 land-combat rows still unmeasured. Settles squad bonuses (+2/+2 for LINE, +7/+7 in hold mode), which side of the formation faces the enemy (our front-rank row guess is `Squads.cs` row 0), and the hold-mode delay (`gc_squad_holdmode_time = 37.5 s` in script, `orders.md` line 113). Our numbers (`sim.md` line 19): B as LINE120 + officer/drummer leaves 97-102 men; B in hold mode loses 0-2 men. `c_pike_mirror` already fails on side-B HP (2693 against 502 over 10 seeds); these two rows test the same scan-order bias with a formation.

**Setup (both rows, 10 runs each = runs 1-10 in `combat.csv`):**

- Flat open ground, nation `eng`; side A 120 loose pikemen in a 10-wide block, 0.6 tiles apart, at x = -10 facing +x; side B 120 pikemen at x = +10 facing -x, in the **LINE120** squad (`formation.LINE120` mask in `data/game/var/formations.cfg`) with an English **officer and drummer**. 5-minute limit. Same setup as `docs/sim.md` line 16 `--fb LINE120` and `BattleRunner.cs`.
- `c_pike_line` settings: `a=120 pikeman;b=120 pikeman;nation=eng;gap=20;minutes=5;fb=LINE120`. After both sides form up, side A attack-moves to (+20, 0) and side B attack-moves to (-20, 0).
- `c_pike_hold` settings: the same plus `;stand=b`. Side B stands ground and does not move; wait until hold mode shows (measure from its stop, script says 37.5 s; check what the UI/frames show, and whether the first hit on B is reduced to the minimum of 1), then order side A to attack-move. B is never given a move/attack order after standing.
- **These are manual today**: `run-pilot.ps1` and `paritysetup.inc` parse only `a`, `b`, `nation`, `gap`, `mode=volley`, `minutes` (no `fb`/`stand`), and `p6-notes.md` line 10 lists both as manual. Either capture in the scenario editor by hand at 60 fps (record the method in `notes`), or extend `paritysetup.inc`/`run-pilot.ps1` for `fb` and `stand` before the visit; then the unattended command is:
  ```powershell
  & .\tools\parity_mod\run-pilot.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Runs 10 -FirstSeed 1 `
    -Settings 'a=120 pikeman;b=120 pikeman;nation=eng;gap=20;minutes=5;fb=LINE120'
  ```
  and the same with `;stand=b` for `c_pike_hold`.
- Measure `duration_s` from the attack order to the last death (or 5-minute limit), `alive_a`/`alive_b`, and `hp_a`/`hp_b` = total hit points of surviving units (pikeman 90 each, officer 125, drummer as imported). In `notes` record: which side of B's formation faces A (front rank or flank; formation rows x columns from frames), how long hold mode took after B stopped, and the capture method/seed.

**Evidence:** `build/references/c3-n4-<date>/pike-line/` (frames, notes; recordings local), logs under `logs/`.
**Consumes:** `tests/parity/combat.csv`, `src/Hussars.Sim/Core/Squads.cs`, `BattleRunner.cs`, `docs/sim.md` squads/squad bonuses/Open, PLAN P6 line 354.

**Results (`combat.csv` columns + notes):**

| scenario | run | duration_s | alive_a | alive_b | hp_a | hp_b | front faces A | hold_mode_s | notes |
|---|---:|---:|---:|---:|---:|---:|---|---:|---|
| c_pike_line | 1 | | | | | | | | |
| c_pike_line | 2 | | | | | | | | |
| c_pike_line | 3 | | | | | | | | |
| c_pike_line | 4 | | | | | | | | |
| c_pike_line | 5 | | | | | | | | |
| c_pike_line | 6 | | | | | | | | |
| c_pike_line | 7 | | | | | | | | |
| c_pike_line | 8 | | | | | | | | |
| c_pike_line | 9 | | | | | | | | |
| c_pike_line | 10 | | | | | | | | |
| c_pike_hold | 1 | | | | | | | | |
| c_pike_hold | 2 | | | | | | | | |
| c_pike_hold | 3 | | | | | | | | |
| c_pike_hold | 4 | | | | | | | | |
| c_pike_hold | 5 | | | | | | | | |
| c_pike_hold | 6 | | | | | | | | |
| c_pike_hold | 7 | | | | | | | | |
| c_pike_hold | 8 | | | | | | | | |
| c_pike_hold | 9 | | | | | | | | |
| c_pike_hold | 10 | | | | | | | | |

---

## 3. `v_mortar_building`

**Why:** `tests/parity/combat.csv` row `v_mortar_building` is `manual` and not simulated. `docs/behavior/combat.md` Siege has two open points this row settles: the ~5x gap between the slot damage (mortar slot 200, other slots 1800/4000) and the registry direct-hit damage (mortar `NUCL3MONONEWDMG` 500, cannon 340, howitzer 800), and splash/falloff (script says `_misc_DoRoundDamage` has no falloff: full damage to every unit within `radius + explradius`, capped count; buildings skipped by round damage, only the targeted building takes direct damage). It also checks the mortar's own numbers: range 23.44-48.75 tiles, pause 7.81 s, dispersion 10%, `cankill` buildings + woodwall only (cannot target men), 200 hp.

**Setup:** manual capture, 60 fps recording and/or a temporary log hook (same style as `ParityLog` / runner scripts). On flat open ground place one English mortar, one completed English barracks (`engbar`, 40000 hp; or record the building sid/max hp you use) at a fixed distance inside 23.44-48.75 tiles, e.g. **25 tiles** (record the exact distance in `notes`; keep it the same across runs), and **100 English pikemen packed around the barracks** (stationary, passive; record their layout/ring distance from the walls). Fire **5 shots** at the barracks, aimed at the building, not the men. Do 2-3 runs if time (PLAN "other mechanics" allows at most 3 runs, 2 where the value is fixed; the existing row is run 1 manual). To read the building's HP, use the owning player's building panel in a 2-player scenario/editor, or a one-line log hook of target building HP and the 100 pikemen's HP at shot fire/landing; if neither is available, record the collapse shot/frame and count kills from frames.

**Record per shot:** whether it was a direct hit or a miss; building HP before/after (and damage per hit); pikemen alive before/after and hit points lost; the measured landing distance(s), any splash radius/falloff seen (offsets of men hit/killed), shot timing (interval around 7.81 s), and the distance mortar->barracks. Put men losses per shot in `combat.csv` `kills_per_shot` / `hp_per_shot` and put building damage, distance and method in `notes` (keep the row `manual`; a simulated row is added later when `Projectiles.cs` gets the rule).

**Evidence:** `build/references/c3-n4-<date>/mortar/` (frames, screenshots of the HP panel/log excerpt if any), logs under `logs/`.
**Consumes:** `tests/parity/combat.csv`, `src/Hussars.Sim/Core/Projectiles.cs`, `docs/behavior/combat.md` Siege/Open, PLAN P6 Siege (`v_*`).

**Results:**

| run | distance_tiles | building sid / hp start | shot # | direct hit? | building hp after | building dmg | men before | men killed | men hp lost | splash/hit notes |
|---:|---:|---|---:|---|---:|---:|---:|---:|---:|---|
| 1 | | | 1 | | | | | | | |
| 1 | | | 2 | | | | | | | |
| 1 | | | 3 | | | | | | | |
| 1 | | | 4 | | | | | | | |
| 1 | | | 5 | | | | | | | |

Summary row for `combat.csv`: `kills_per_shot` = _____, `hp_per_shot` = _____, distance/building notes = _____.

---

## 4. Walk speeds for the remaining unit families

**Why:** `docs/formats/acl.md` derives real-time speed = walk step x 40 tiles/s (assuming `MoveStepInterval` = 25 ms and 1 world unit = 1 tile), rated "likely"; PLAN P6 asks for a 20-tile walk to settle it. Tolerance 5%.

**Already answered (do not re-measure):** all five plan families are filled in `tests/parity/timing.csv` lines 3-7 (commit `55138e7`). `p6-notes.md` line 35 ("recorded for the pikeman only") is stale; PLAN line 344 and the `acl.md` confirmation can be updated from these rows.

| scenario | unit / nation | settings | measured s (20 tiles) | note in timing.csv | expected 20/(40*step) | status |
|---|---|---|---:|---|---:|---|
| walk_pikeman | pikeman / eng | `unit=pikeman;nation=eng;tiles=20` | 16.726 | native endpoint callback; stopped at 19.759 tiles within 0.25 radius | 16.667 (step 0.03) | answered |
| walk_peasant | peaeng / eng | `unit=peaeng;nation=eng;tiles=20` | 13.419 | stopwatch or log, stop to stop | 13.333 (step 0.0375) | answered |
| walk_cuirassier | cuirassier / eng | `unit=cuirassier;nation=eng;tiles=20` | 9.604 | hard horse; stopwatch or log | 9.524 (step 0.0525) | answered |
| walk_hussar | hussar / eng | `unit=hussar;nation=eng;tiles=20` | 5.658 | native endpoint callback | 5.556 (step 0.09) | answered |
| walk_cannon | cannon / eng | `unit=cannon;nation=eng;tiles=20` | 24.274 | gun; stopwatch or log | 24.242 (step 0.020625) | answered |

Ours for reference (`docs/sim.md` line 101): pikeman 16.688 s against 16.726 s, hussar 5.563 s against 5.658 s; the rows pass.

**Still unmeasured families (optional, only if a wider sweep is wanted):** the plan's list is covered by the five rows above; these are the other distinct `.acl` files/steps. Same-step units are covered by their family representative.

| family / acl | step | predicted tiles/s | units (examples) | measured | action |
|---|---:|---:|---|---|---|
| infantry.acl | 0.03 | 1.2 | musketeer, officer, drummer, lightinfantry, grenadier (infantrygrenadier 0.03) | covered by pikeman | none |
| infantryarcher.acl | 0.03 | 1.2 | archer, archerdip | covered by pikeman step | optional single walk if checking archer clip |
| peasant.acl | 0.0375 | 1.5 | peaeng, other peasants | answered (13.419) | none |
| hardhorse.acl / hardhorsetatar.acl | 0.0525 | 2.1 | reiter, cuirassier, dragoons | answered (cuirassier 9.604) | none |
| fasthorse.acl | 0.09 | 3.6 | hussar, croat, cossacksich | answered (hussar 5.658) | none |
| infantryswordsmansco.acl | 0.04 | 1.6 | swordsmansco (`sco`) | **unmeasured** (only `hit_swordsman`) | optional `walk_swordsmansco` |
| cannon / howitzer / framegun | 0.020625 | 0.825 | cannon, howitzer, framegun | answered (cannon 24.274); same step for the other two | none |
| mortar.acl | 0.0225 | 0.9 | mortar | **unmeasured** | optional `walk_mortar` |
| multicannon.acl | 0.018 | 0.72 | multicannon | **unmeasured** | optional `walk_multicannon` |
| frigate | 0.028125 | 1.125 | frigate | answered in `naval.csv` (`n_frigate_speed` 35.537/35.554/35.531 s over 40 tiles; upgraded 24.2 s) | none |
| other ships | 0.015-0.065625 | 0.6-2.625 | yacht, galley, xebec, battleship, ferry, fishboat, yachttur, chaika | unmeasured | P9 optional, not N4 |

**How to measure an optional row:** add a row to `tests/parity/timing.csv` (`walk_<sid>,walk,unit=<sid>;nation=<nat>;tiles=20,1,...`), then run:
```powershell
& .\tools\parity_mod\run-timing.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Scenario walk_swordsmansco
```
`run-timing.ps1` times the 20-tile move to the native endpoint event and checks the stop is within 0.25 tiles of the endpoint; it accepts only scenarios already in `timing.csv`/`naval.csv` and restores the edited scripts. One run per fixed value; repeat runs 2-3 if desired. Record `seconds` (and stop distance/epsilon from the log in `notes`).

**Evidence:** `build/references/c3-n4-<date>/walk/` (log excerpts/recordings local).
**Consumes:** `tests/parity/timing.csv`, `src/Hussars.Importer/GameImporter.cs` (`WalkUnitsPerSecond`), `docs/formats/acl.md` real-time conversion, `docs/sim.md` speed row, `p6-notes.md` line 35.

**Results (optional rows only):**

| scenario | unit / nation | run | seconds | stop distance / epsilon | notes |
|---|---|---:|---:|---|---|
| walk_swordsmansco | swordsmansco / sco | 1 | | | |
| walk_mortar | mortar / eng | 1 | | | |
| walk_multicannon | multicannon / eng | 1 | | | |

---

## 5. Original AI's timeline at 5, 10 and 20 minutes

**Why:** N2 "Food overproduction" question (PLAN N2 line 205; `docs/ai.md` Open "Food overproduction in the port", "Wood/stone balance", "Build order edge cases", "Officer/drummer/squad behaviour"). Our headless baseline (`--ai 2 --minutes 20`, seed 1) gathers about 180k food a bot by 20 minutes and has 12-17 buildings and 40-113 soldiers; the field yield itself is close (ours 1102, original 966 food/min; `p6-notes.md`), so the visit must show whether the original AI's peasant/field target, sowing/field count, or build/upgrade order differs. Also gives original numbers for `docs/ai.md` row 4 (peasant split/resource balance), row 5 (build order), row 10 (officers/drummers/squads) and PLAN N2.

**Fixed game settings:** 1v1 skirmish, human **England** (slot 0; do nothing all game: no build, train, move, trades or research; keep the 18 peasants idle), AI **England** in slot 1. Use these lobby settings and copy them into the results header: Season Summer, Land, map size Normal, Starting Resources Normal (1000 each), Minerals Medium (1), Terrain Type High Mountains (2), Start Options Default (18 peasants), no peace time, game speed Fast or Normal (record which; read the in-game clock, not wall time), and record the AI lobby label. For comparison with the port's headless default (which creates `ProgressAi` with its default internal difficulty `VeryHard` = internal 3), pick lobby label **Impossible** as the primary run (label->internal mapping is checked in section 7a); optionally do one extra run at lobby **Normal**. Note our headless `game` rolls random relief/mines, so compare counts/ratios, not identical maps.

**Capture recipe:**

- **A. Log hook (preferred; exact counts, no fog problem).** With the measuring-mod install/restore steps from `tools/parity_mod/README.md`, add one temporary `Log('N4 ai t=...')` line to the game's progress state (`data/scripts/progress/progress.inc/nothing.inc`) that fires at game times 300, 600 and 1200 s for player 1 and logs the counters named in the docs: `gPlayer[1].counter.farmused`, `gPlayer[1].farm`, real stocks `not gPlayer[1].res[r]` for r=1..6, `gPlayer[1].stat.restotal[r]`, `gPlayer[1].counter.workersonres[r]`, and per-type alive/built counts from `counter.all[englishCid][id]` / `counter.built[sid]` for the English sids (peasant `peaeng`; buildings `engcen, eurmil, eursto, engbar, engba2, engaca, engsta, engart, engdip, eurmar, engbla, enghou, eurgol, euriro, eurcoa, eurtow, eurpor`; soldiers `pikeman, musketeer, officer, drummer, reiter, cuirassier, hussar, cannon, mortar`). Also log the field count around each mill if easy (scan env objects with sid/type `field` near mills), or count fields from the paused screenshots. Launch the normal skirmish, not the editor (the editor skips game-mode player progress such as upkeep and famine, and AI behaviour should be observed in a real skirmish), play to 20:00, then close the game and copy the newest `cos_*.log` into `build/references/c3-n4-<date>/ai-timeline/logs/`. Restore the edited script immediately after (backups in `build/parity_backup/` or the original bytes).
- **B. Frames and end-game statistics (cross-check; no script edit).** At clock **5:00, 10:00 and 20:00** open the Game Menu (F10) to pause; take full-screen screenshots of the AI base and army with the HUD/clock visible (a scout may be needed because of fog; do not fight or build with the human), including each mill's fields (yellow ripe vs green growing plots) and the score/clock readout. Name them `t05m00s-base.png`, `t05m00s-fields.png`, etc. At 20:00 use **Surrender** from the Game Menu, then on the DEFEAT dialog press Esc to open the **Statistics** screen (`docs/ui/endgame.md`; pages: 0 Population and upgrades, 1 Score Dynamics, 2 Statistics tables). Capture full screenshots of pages 0 and 1 (`stats-page0-population.png`, `stats-page1-scores.png`) and of page 2 (`stats-page2-tables.png`) with the AI player's row selected on the left; scroll the produced and lost lists and capture every page of each (`stats-produced-1.png`, ...). The population graph samples `stat.population` (= `counter.farmused`, all living non-building units) every 5 game seconds; the tables' "Total amount of resources produced" is `stat.restotal[res]`, produced counts are `stat.produced[cid][id]`, lost counts are the losses list (not kills). Record the AI row's numbers.
- Keep the two methods consistent: if the log hook is used, the screenshots still document base layout, fields and build order.

**Columns to fill at each mark (AI player 1):** game time; units total (`farmused`); peasants total (and food/wood/stone worker counts from `workersonres`); fields total (ripe/total; per mill if visible); soldiers = units - peasants; soldier breakdown (pikemen, musketeers, officers, drummers, cavalry, artillery); buildings built total and breakdown by type (centre, mill, storehouse, barracks17/18, academy, stable, artillery depot, diplomatic centre, market, smith, houses, gold/iron/coal mines, towers, port); foundations in progress; resource stock (wood, food, stone, gold, iron, coal); gathered (`stat.restotal`: food, wood, stone, gold, iron, coal); farm used/cap; completed upgrades; famine flag; notes (first centre/mill/barracks times, build order observed, any human interference = none).

**Evidence:** `build/references/c3-n4-<date>/ai-timeline/` (`logs/`, `frames/` with `t05m00s-*` etc., `endstats/`).
**Consumes:** `src/Hussars.AI/EconomyAi.cs` (FoodShare, field sowing, peasant split, build order), `ProgressAi`, `docs/ai.md` rows 4/5/10 and Open, `docs/PLAN.md` N2 and Health baseline, `GameCommand` 5-minute report.

**Results - timeline:**

| time | units (farmused) | peasants | food/wood/stone workers | fields (ripe/total) | soldiers | soldier breakdown | buildings built | building breakdown | foundations | farm used/cap | upgrades done | notes |
|---|---:|---:|---|---|---|---|---:|---|---|---:|---|---|
| 5:00 | | | | | | | | | | | | |
| 10:00 | | | | | | | | | | | | |
| 20:00 | | | | | | | | | | | | |

**Results - economy:**

| time | wood stock | food stock | stone stock | gold stock | iron stock | coal stock | food gathered | wood gathered | stone gathered | gold/iron/coal gathered | famine |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|---|
| 5:00 | | | | | | | | | | | |
| 10:00 | | | | | | | | | | | |
| 20:00 | | | | | | | | | | | |

**Results - end-game statistics at 20:00 surrender (AI row):**

| table row | wood | food | stone | gold | iron | coal |
|---|---:|---:|---:|---:|---:|---:|
| Total amount of resources produced | | | | | | |
| spent on upgrades | | | | | | |
| spent on upgrading mines | | | | | | |
| spent on unit production | | | | | | |
| spent on buildings | | | | | | |
| spent on upkeep | | | | | | |
| market bought / sold | | | | | | |

Produced list (scroll all pages): units ______; buildings ______. Lost list: ______. Population graph notes (5/10/20 min values if readable from the plot): ______.

---

## 6. Movement start delay and arrival block

**Why:** N1 visual check found our arrival after a move is a loose staggered cluster, not the original's even 3x6 block with rows across the walk direction; the original also starts late (not instant). Existing notes: `reference-play-2026-12-15.md` "Unit movement" (18 peasants ordered ~8 tiles: stand about 1 s then all walk together; loose curved crowd while walking; arrival tight 3 rows x 6 columns, rows perpendicular to the walk direction, facing the way walked, even spacing, no overlap/jitter/nobody walks again; guess that the ~1 s is the order-acknowledge tick and the block is the engine's group formation; shots 09-12 = move at 0 s, 2 s, 5 s, arrival block in `build/references/c3-poland-2026-12-15/`). `docs/sim.md` line 79 notes the original `c_hussar_pike` starts moving about 0.3 s after orders while ours does not wait. PLAN N1 line 198 says the arrival block difference and selection-ring size/overlap difference (ours rings ~2x the original's and overlap; original rings sit under the feet; hall ring a soft ground glow vs thin yellow circle) are already recorded; the **selection rings are a known N1/N3 HUD difference, not re-asked here**. The start delay was not measurable from the 2 s shots and is the open number.

**Setup (original, 60 fps recording):** flat open ground (Land, no enemies/peace so no fighting), fixed camera looking down/along the walk direction, game speed normal, HUD hidden or visible consistently. Record at 60 fps:
- single English pikeman ordered to move ~8 and ~20 tiles straight ahead (isolates the single-unit start delay from group acknowledgement);
- 18 English peasants as a loose group selected and right-clicked ~8 tiles away (matches the existing reference and the 3x6 arrival block);
- 10 English pikemen selected and right-clicked ~10 tiles away (checks group row/column layout and spacing in tiles);
- optional: 10 hussars (cavalry spacing) and one group walking past a building corner (path/arc only, not blocking the main numbers).

For each clip count frames: **order frame** (the click/order marker frame), **first-move frame** (first frame any unit position changes; delay = first-move - order in 1/60 s), first-arrival frame, settled frame (last unit stops; any sliding/turning after), and measure the arrival block from the settled frame: rows x columns, whether rows run perpendicular or parallel to the walk direction, spacing in tiles (use one tile vs unit spacing ~0.6, or a grid/known distance), facing (same as walk direction?), and single-unit stop error from the click point (the engine endpoint tolerance is 0.25 tiles, `tests/parity/README.md`). Record whether units start one by one, all together, or after a turn.

**Ours:** run the same move in a scripted Unity player/batch (`HUSSARS_AUTO move=<dx>,<dz>` or `SkirmishRun.Batch`) at the same fixed camera and take shots with the same numbers into `build/references/hussars-n4-<date>/movement/`; or record our side's order-to-first-move and arrival slots from a scripted headless/test log. Ours currently waits 0 s in `World.Order` and `SkirmishSession.Move` spreads a ring (0.8 tiles) rather than the original block (`sim.md` line 79; `orders.md` WriteMove line 107 expands group slots with `minx/miny` = `unitRadius * 4` and a random offset; `MoveSquad` uses fixed 0.6 tiles).

**Evidence:** `build/references/c3-n4-<date>/movement/` (frames `single-pike-*.png`, `18-peasants-*.png`, `10-pike-*.png`, recordings local) and matching `build/references/hussars-n4-<date>/movement/`.
**Consumes:** `src/Hussars.Sim/Core/World.cs` (movement/start delay/step), `SkirmishSession.Move`, `Squads.cs` (`MoveSquad` slots), `docs/sim.md` movement/Open and line 79, `docs/behavior/orders.md` WriteMove/formation orders, PLAN N1 line 198, `reference-play-2026-12-15.md`.

**Results:**

| case | count | distance_tiles | speed | order->first_move_s | first_arrival_s | all_arrived_s | block rows x cols | rows orientation | spacing_tiles | facing | post-arrival motion | notes |
|---|---:|---:|---|---:|---:|---:|---|---|---|---|---|---|---|
| prior obs: 18 peasants (reference-play-2026-12-15) | 18 | ~8 | normal | ~1 (not frame-counted) | | | 3 x 6 | across walk direction | even | walk direction | none | from 2 s shots; re-capture at 60 fps |
| prior obs: `c_hussar_pike` (sim.md line 79) | 100 hussars | 20 | normal | ~0.3 | | | | | | | | attack-move; ours does not wait |
| single pikeman, 8 tiles | 1 | 8 | normal | | | | | | | | | |
| single pikeman, 20 tiles | 1 | 20 | normal | | | | | | | | | |
| 18 peasants, 8 tiles | 18 | 8 | normal | | | | | | | | | |
| 10 pikemen, 10 tiles | 10 | 10 | normal | | | | | | | | | |
| 10 hussars, 10 tiles (optional) | 10 | 10 | normal | | | | | | | | | |
| ours: same scripted cases | | | normal | 0 (code) | | | loose cluster | | ring 0.8 | | | fill from matched shots |

---

## 7. Difficulty gates, famine/rebellion odds and AI log checks

### 7a. Lobby label -> internal difficulty mapping and production multiplier

**Why:** `docs/ai.md` lines 75-87, 441 and PLAN line 231: lobby tags 1..4 are stored as `aidifficulty = tag-1` (Normal/Hard/Very Hard/Impossible = internal 0/1/2/3), internal 4 is script-only, and the "Impossible" button may land on internal 3 (production x1.0 instead of x1.25). The port's `AiDifficulty`/`ProgressAi`/`EconomyAi` rely on this mapping. Also check the script table (`doprogressorders.inc` 222-230): production progress factor 0.30 / 0.50 / 0.75 / 1.00 / 1.25 for internal 0..4 = effective train time x3.333 / x2 / x1.333 / x1 / x0.8; and whether building construction (hammer hits) is difficulty-neutral. `behavior/economy.md` line 228 asks to verify measured AI train times on each difficulty, and human difficulty inheritance (`initmapgen.inc` 131-140: human slots get the strongest AI difficulty).

**How to measure:** lobby 1v1 with human England and an English AI; for each AI lobby label **Normal, Hard, Very Hard, Impossible** (plus None/empty if checking the slot), log at game start with a temporary one-line hook in the progress state or `initmapgen.inc` (restore after): `gMap.players[1].aidifficulty`, `gPlayer[1].difficulty`, `gPlayer[0].difficulty` (human). Then verify the production factor on the running game: give the AI a completed barracks and queue one musketeer (buildtime 6.0 s; or time the first AI unit/build from the game clock with frames), read the effective train time; expected = buildtime / factor. Check human difficulty inheritance (human in a game vs Impossible AI) and whether a building foundation's hammer-hit time changes across difficulties. Capture screenshot of the lobby combo and the logged line into `difficulty/`.

**Evidence:** `build/references/c3-n4-<date>/difficulty/`; logs `logs/`.
**Consumes:** `src/Hussars.AI/AiDifficulty.cs`, `ProgressAi.cs`, `EconomyAi.cs`, `docs/ui/lobby.md`, `docs/ai.md` Difficulty levels/Open line 441, `docs/behavior/economy.md` line 228.

| lobby AI label | `aidifficulty` | `gPlayer[1].difficulty` | `gPlayer[0].difficulty` (human) | measured AI train time s | inferred production factor | notes |
|---|---:|---:|---:|---:|---:|---|
| Normal | | | | | | |
| Hard | | | | | | |
| Very Hard | | | | | | |
| Impossible | | | | | | |

### 7b. Famine deaths per difficulty

**Why:** `docs/ai.md` row 2 and Open; `docs/behavior/economy.md` lines 106, 209, 224; PLAN N2 line 231. Script rule (`unit.inc/nothing.inc:482`): per unit-state tick a hungry non-building non-`bnohungry` unit dies with chance `<5/32768` easy (internal 0), `<12/32768` normal (1), `<50/32768` hard+ (2/3/4); only easy is measured (`e_famine_musketeer`: 300 musketeers, food 0, 1 minute: 21, 16, 19 deaths, `tests/parity/economy.csv`); the sim's `FamineCheckInterval` 0.14 s is fitted from those. Human players inherit the strongest AI difficulty, so the human in a Hard game uses internal 1, in Very Hard/Impossible internal 2/3.

**How to measure:** reuse the `run-economy.ps1` famine setup (300 musketeers, food 0, 1 minute, `_player_ProcessResourceConsume` called every progress tick, famine rule patched to run in the editor) and set `gPlayer[0].difficulty` (or the AI difficulty in the lobby) to internal 1, 2 and 3 (and optionally 4 via script); 3 runs each. Record deaths in 1 minute; if all 300 die quickly, repeat with fewer units or 30 s and record the raw counts. Also check human inheritance in a lobby game as in 7a. Record in the table below (not in `economy.csv` unless new difficulty rows are added later). Note: the tick interval is unknown; these counts calibrate `FamineCheckInterval` per difficulty.

**Evidence:** `build/references/c3-n4-<date>/difficulty/` (famine runs/log excerpts), `logs/`.
**Consumes:** `src/Hussars.Sim/Core/World.cs` (`FamineChance` currently hardcoded 5), `Economy.cs`, `docs/behavior/economy.md` lines 106/224, `docs/ai.md` row 2, `docs/sim.md` line 90.

| internal difficulty | lobby label showing it | run 1 deaths | run 2 deaths | run 3 deaths | notes (count/minutes/interval) |
|---:|---|---:|---:|---:|---|
| 0 easy | Normal | 21 | 16 | 19 | already answered in `economy.csv` `e_famine_musketeer`; do not redo |
| 1 normal | Hard | | | | |
| 2 hard | Very Hard | | | | |
| 3 veryhard | Impossible | | | | |
| 4 impossible | script-only (optional) | | | | |

### 7c. Mercenary rebellion odds (optional until sim has mercenary ownership)

**Why:** `docs/ai.md` row 2; `docs/behavior/economy.md` lines 86, 106, 224; `docs/sim.md` line 69: script sets `brebellion` when gold stock is short and gold consume > gold income, then each mercenary unit state tick rolls `<100/32768` easy, `<200/32768` normal, `<6000/32768` hard+ to switch owner to the mercenary player 11 (`_misc_ChangePlayer`); no original-game measurement exists and the sim has no ownership switch. `docs/behavior/economy.md` line 224 asks for deaths/rebellions at each difficulty and for human inheritance.

**How to measure:** with a script/hook runner in the editor or a dedicated skirmish (not the standard `run-economy` row): spawn or produce N (e.g. 50-100) mercenaries owned by player 0 (`lightinfantrydip` or `roundshierdip`; record sid), set gold stock 0 and keep `gold consume > gold income`, call `_player_ProcessResourceConsume(0, deltatime)` every progress tick for 60 s; set player difficulty to internal 0, 1, 2 (3 runs each); count units whose owner changed to player 11 and whether the rebellion flag clears when gold >= 2. Record whether mercenaries keep their units/orders or become neutral enemies. If time is short, skip and leave the script odds as unverified.

**Evidence:** `build/references/c3-n4-<date>/difficulty/` (rebellion log excerpts), `logs/`.
**Consumes:** `World` rebellion/mercenary ownership hooks, `docs/behavior/economy.md` line 86/224, `docs/ai.md` row 2/mercenaries.

| internal difficulty | merc sid | count | duration s | deserters (owner -> player 11) | flag clears when gold >= 2? | notes |
|---:|---|---:|---:|---:|---|---|
| 0 | | | 60 | | | |
| 1 | | | 60 | | | |
| 2 | | | 60 | | | |

### 7d. `_ai_TryUnitUpgradeEx` literal cost check (does the original AI ever buy unit grades?)

**Why:** `docs/ai.md` Open line 442 and row 6 ("Verify literal original `_ai_TryUnitUpgradeEx` behaviour on a running bot (log)"): the shipped script adds +1100 food / +150 gold reserve for AI and gates on `(not res >= cost)` for all six resources ANDed, which read literally fires only when every resource is below cost. The port deliberately uses the sane reading (all resources cover base price + reserve; charges base price). `AiUnitUpgradeTests` covers the port assumption; the original needs a log.

**How to measure:** with the measuring-mod script patch (backup/restore), add a temporary `Log` line at entry/accept/completion of `_ai_TryUnitUpgradeEx` / `_ai_TryUnitUpgrade` / `_unit_OrderUpgrade` in `data/scripts/units/global.inc/progresseconomicai.inc` (or `lib/unit.script`) that prints game time, player, upgrade id, required vs stock resources, and accepted/refused. Run a 20-minute skirmish against an English AI at lobby **Hard** or **Very Hard** (internal 1/2, where unit grade caps are non-zero; Normal internal 0 caps are 0/0 in production and 1/2 in upgrades) — use the section 5 game or a separate run; search the log for unit-grade upgrades (`pikeman` attack/defence levels, musketeer/musk17, cavalry17/18 chains; ids from `EconomyAi`/`UpgradeTable`). Record whether any grade was ordered/completed, at what game time, and the AI's stocks against the base price + 1100 food / +150 gold reserve. Also note whether the AI's units visibly have attack/defence grade levels above base in the end-game statistics/unit panel.

**Evidence:** `build/references/c3-n4-<date>/ai-timeline/logs/` (or `difficulty/logs/`).
**Consumes:** `src/Hussars.AI/EconomyAi.cs` unit-grade cost check (`TryUnitGrade`/`_ai_TryUnitUpgradeEx`), `docs/ai.md` row 6 & Open line 442, `AiUnitUpgradeTests`.

| AI lobby label | run | any grade attempted? | upgrade id | game time | stock vs price+reserve | completed? | notes |
|---|---:|---|---|---:|---|---|---|
| Hard | 1 | | | | | | |
| Very Hard | 1 | | | | | | |

### 7e. Other `docs/ai.md` / PLAN open items (not separate parity rows unless stated)

| open item | status / pointer | what to capture on this visit |
|---|---|---|
| Trade frequency/amount semantics (`_ai_DoTrade`, ai.md row 8 and Open line 448) | Rates and `amount` semantics are script-read in `docs/behavior/economy.md` lines 29-39; the AI's trade calls every 2.4 s while conditions hold still want a log check | Optional: log market trade calls/timestamps in the 20-minute Hard+ game; record first trade time, resources/amounts and resulting stock |
| Build order edge cases (`_ai_BuildHouses`, ai.md Open line 449) | Script read; ported ideas worked last-to-first (ai.md rows 4-5) | Covered by section 5 frames/log: note time each AI building foundation appears and the mill/centre/market/smith/barracks order |
| Food overproduction / wood-stone balance (ai.md Open lines 451-452; PLAN N2 line 205) | Open | Section 5 timeline and end-game statistics |
| Officer/drummer/squad behaviour (ai.md Open line 453; PLAN P6 squad effects) | Script: demand `pikeCount div 36` above 28 pikes; `_ai_TryCreateOfficerSquad`; open when they actually appear and how squads get orders | Record officer/drummer counts and first squad appearance in section 5 timeline; optional 60 fps clip of first formed squad moving/charging |
| `_ai_TryUnitUpgradeEx` condition (ai.md Open line 442; row 6) | Open | Section 7d log check |
| Difficulty label mapping, production factor, human inheritance (ai.md Open line 441; `behavior/economy.md` 228) | Open | Section 7a and 7b |
| Famine/rebellion odds by difficulty (`behavior/economy.md` line 224; ai.md row 2) | Easy famine answered (`e_famine_musketeer`, 21/16/19); other levels and rebellion open | Section 7b and 7c |
| Uninitialised/odd script variables: `_ai_BuildMines.reqCount`, `_ai_CheckDiversants.count`, `_ai_ArmyDiversiaLink` dist direction, `_ai_ProgressDefenders` minStr/curStr (ai.md Open line 443) | Script-only DWScript defaults; need a long Hard+ game with mines/divers/guards | Optional: log the values/loops in a 20-minute Hard+ run; lower priority than 7a-7d |
| Stance booleans `defenceStage`/`landBattle`/`waterBattle`/`makeDiversion` (ai.md Open line 444); under-attack reactions (line 445); enemy-info cadence (line 446); archer/grenadier wall scoring (line 447) | Script read/open; mostly need a longer Hard+ game with combat/raids | Optional notes only if the existing play shows them; do not block this visit |
| Dead helpers `_ai_DoTowers`, `_ai_EnemyHasNoArmor`, `_ai_GetArtilleryEnemyZone` (ai.md Open line 454); role duplicate resolution (answered: last wins, ai.md line 450) | Role duplicate already answered in `docs/ai.md`/`AiNation`; dead helpers need a script call trace | No capture needed for role duplicates; mention any observed tower/diversion behaviour in section 5 notes |
| Adviser scope (ai.md Open line 455) | R2/lobby display; not a parity row | No capture needed |
