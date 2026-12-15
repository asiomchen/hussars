# Engine notes (`cossacks.exe`)

**Status:** derived from static analysis of the shipped Steam `cossacks.exe` (PE32 Delphi, image base `0x400000`, 5,768,048 bytes) with Ghidra 12.2 on 2026-12-15, cross-checked against the shipped scripts/configs where noted. All entries are derived behaviour, formulas and constants; no game code or data is copied into the repo. Static analysis only: the original was not run or instrumented for these notes. `[exe]` marks binary-derived facts; `[script]` marks script/config cross-checks.

## Source

- `cossacks.exe` static analysis (addresses in local working notes are Ghidra virtual addresses). The Steam install matches the data version 92 / Steam build 3154226 recorded in [lobby.md](../ui/lobby.md).
- Script/config cross-checks: `data/scripts/lib/profile.script:7-62` (`_profile_SetDefault`), `data/scripts/progress/progress.inc/nothing.inc:179` (`orders[curOrd].bremove := true`), `data/env/time.cfg`, `data/scripts/common.inc/init.script` (`SetTimeSpeedFactor(10)`), `data/scripts/dmscript.global` (`gc_settings_gamespeed_0/1/2` = 7/10/14), `data/scripts/units/unit.inc/onendpointreached.inc`.
- Native API surface: 4,838 DWScript declaration strings (`function`/`procedure`) in the binary, each registered with a wrapper pointer; many wrappers need manual function creation before decompiling.

## Rules

### Time units, timers and game speed

- `GetGameTime`/`SetGameTime` wrap the engine timer manager; `GetCurrentTime` is used for real-time timers and `GetGameTime` for game-time timers. [exe]
- `GameObjectDelayExecuteStateByHandle`/`GameObjectMyDelayExecuteState` pass `ftime` straight into the scheduler (stored per object, decremented each update by `timeScale × delta`), where `timeScale = GetTimeSpeedFactor() / normalSpeedFactor`. [exe]
- `speedFactor` comes from `data/env/time.cfg` (ships `speedfactor=8`) but startup `init.script` overrides it with `SetTimeSpeedFactor(10)`. `normalSpeedFactor` comes from `time.cfg` (`normalspeedfactor=10`); fallback is 200 if zero. [exe] [script]
- Therefore **`ftime` is in game seconds**: at factor 10 / normal 10, one unit is one game second. The fixed 32 Hz simulation tick is independent; each tick's delay decrement is scaled by the current speed factor.
- Lobby/in-game factors 7 / 10 / 14 (`gc_settings_gamespeed_0/1/2`) give real-time multipliers **0.7 / 1.0 / 1.4**. [exe] [script]
- Applies to delay timers such as building death stages (`30` = 30 game seconds each, 60 s total), unit death timers (`gc_unit_deathtime_0 = 2` s, `gc_unit_deathtime_1 = 20` s) and `gc_unit_opentraptime = 1.3` s; timers run slower/faster with game speed.
- Script state-machine intervals are milliseconds (`gc_statemachine_interval_*`; scripts divide by 1000), separate from `ftime`. [script]
- `time.cfg` also carries the calendar start (2001-07-01 10:00:00); the `DateTime` manager is disabled by `init.script`. [script]

### Profile storage and defaults

- Binary strings give profile storage `.\data\profiles\`, files `profile.cfg` and `profile.dat`, and replay folder `replays\`. File formats and exact root resolution are not decoded. [exe]
- Script defaults in `lib/profile.script:7-62` (`_profile_SetDefault`) [script]: scroll speeds `keyscrollspeed`, `mousescrollspeed`, `middlemousescrollspeed`, `wheelspeed` = `0.5`; `igamespeed = 1` (Fast); `bautosave`, `bbrushunderunit`, `bclipmouse`, `bsearchenemyinfront`, `bShowPause`, `bShowMiniMap`, `bNewMapOnMainMenu` = true; `binfiniteonleftclick`, `bselectallunitsonz`, `bcenterfirstrow`, `bfreezoom`, `bCheatNoSpeedLimit` = false; sound defaults `sndmute = 0`, `sndmaster/music/ambient/fx/voice = 0.75`, `sndinterface = 0.5`; `displaymode = 'dmWindowFullScreen'`. Full option tables are in [input.md](../ui/input.md) and [screens.md](../ui/screens.md).
- These are script defaults: a saved profile can override them and no live profile file was read.

### Native API surface notes

- There are **no** native script APIs named `Repair`, `Cost`, `Price`, `Money`, `Market`, `Trade`, `Burn`, `Ignite` or `FireArrow` among the 4,838 declarations (only resource-loading and PFX FireFX names match). Repair/economy pricing and market behaviour are script-side; no native repair-cost function is exposed. [exe]
- Confirmed native surfaces include: `RandomExt`/`GetRandomKey`/`SetRandomKey`/`GetRandomExtKey64`/`SetRandomExtKey64` and `GenerateMapRandKey`; `GetTimeSpeedFactor`/`SetTimeSpeedFactor`/`GetGameTime`/`SetGameTime`; `GetMapCollisionTag`/`GetMapCollisionTagInRadius`/`SetGameObjectColIntMaskOptionsByHandle`/`GetGameObjectCollisionMaskValueByHandle`; `GameObjectDelayExecuteStateByHandle`/`GameObjectMyDelayExecuteState`; `GetFOWLOSData`/`FOWBuildFull`/`SetFOWDovFunc`; `GetGameObjectVisibleByHandle` (script object visibility flag, separate from FOW grid); `UserProfileSaveMap`; topology zone/path queries (`TopologyGetZonesCount`, zone centre/weight/neighbours/connections, `TopologyGetZonesPath`, `TopologyGetWeightPath*`, `TopologyGetPathAroundCollision`, `TopologySaveToFile`/`LoadFromFile`). [exe]
- Native progress-state-machine hooks exist (`GameObjectCreateProgressStateMachineBehaviour(..., interval)` and `SetGameObjectStateMachineIntervalByHandle`) with millisecond intervals, separate from game-time delay timers. [exe]
- `GetGameObjectCollisionMaskValueByHandle` has a reflect special case separate from stamping rules (see [buildings.md](../behavior/buildings.md)). [exe]

### Topic docs

Collision, fog, RNG and economy details live in their topic docs rather than here:

| Topic | Topic doc(s) |
|---|---|
| Collision grid, masks, even-width footprints, building stamping, path priority thresholds, trees | [behavior/buildings.md](../behavior/buildings.md), [formats/buildings.md](../formats/buildings.md) |
| Fog of war grid, tile-circle visibility, reveal cadence/fade, unbuilt/scenario reveal | [behavior/vision.md](../behavior/vision.md), [ui/minimap.md](../ui/minimap.md) |
| RNGs (`RandomExt`, Delphi `System.Random`), map seeds and parity caveat | [formats/mapgen.md](../formats/mapgen.md) |
| Economy/market drift caller, cadence and delta time | [behavior/economy.md](../behavior/economy.md) |
| Orders (`bremove`, DelayExecute time scaling) | [behavior/orders.md](../behavior/orders.md) |
| Profile defaults, storage paths, input/lobby/screens | [ui/input.md](../ui/input.md), [ui/lobby.md](../ui/lobby.md), [ui/screens.md](../ui/screens.md) |

## Measured checks

- Static analysis only (`[exe]`): Ghidra 12.2 auto-analysis plus targeted wrapper disassembly; API declaration count 4,838 and presence/absence of named APIs checked against the full declaration list. RNG formulas were checked by C# emulation in the local findings notes (details in [mapgen.md](../formats/mapgen.md)).
- Script cross-check (`[script]`): `lib/profile.script:7-62`; `progress/progress.inc/nothing.inc:179`; `time.cfg` (`speedfactor=8`, `normalspeedfactor=10`); `dmscript.global` gamespeed factors 7/10/14; `onendpointreached.inc` `bremove` branch.
- No original-game runtime measurement and no code test for this doc.

## Open questions

- Live profile file location (root resolution of `.\data\profiles\`) and the contents/formats of `profile.cfg`, `profile.dat` and `replays\` files are not decoded. [open]
- Exact live wall-clock ratio for the 7/10/14 speed modes and pause/adjustable (-1) behavior were not timed in a running game. [open]
- Save-map format behind `UserProfileSaveMap` and snapshot format are engine-side and not decoded. [open]
- Topic-specific open items (fog fade unit/renderer visibility, `RandSeed` startup, collision/trees live checks, market trajectory) stay in their topic docs.

## Implementation impact

- Reference only: the port does not load `cossacks.exe`, call native APIs or read original profile files. Docs use these facts to resolve the shared time-unit/speed mapping (0.7/1.0/1.4), profile defaults and profile storage paths (`.\data\profiles\`, `profile.cfg`, `profile.dat`, `replays\`).
- If the port adds a profile store, choose its own format until the original `profile.cfg`/`profile.dat` layout is decoded; do not depend on the original files.
- Timer logic in the port should treat script/engine delay durations as game seconds and scale elapsed game time by the speed multiplier, keeping the 32 Hz fixed tick independent.
