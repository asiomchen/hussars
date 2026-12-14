# Parity measuring mod

These editor commands set up P6 scenarios and write observations to the game log for `tests/parity/*.csv`. The Windows editor has logged a full pilot battle. Saving a random map still needs verification.

| Command | File | What it does |
|---|---|---|
| `ParitySetup` | `scripts/editor.inc/paritysetup.inc` | Reads the same `settings` string as a CSV row (`a=100 pikeman;b=100 musketeer;nation=eng;gap=20`) and spawns the two blocks the way `hussars-headless battle` does. Modelled on the editor's own `CreateUnits`. |
| `ParityLog` | `scripts/editor.inc/paritylog.inc` | Logs game time, surviving units, total surviving hit points and mean x position for each side, then one `PARITY pos t=.. s=<player> handle:x:z:hp,...` line per side with every living unit (hundredths of a tile). `compare-replay.ps1` and `compare-geometry.ps1` read both against our replays; the Unity replay window draws the positions. |
| `ParitySaveMap` | `scripts/editor.inc/paritysavemap.inc` | Saves the generated map as `<scenario>.map` (`UserProfileSaveMap`), for `hussars-headless map-stats`. |

## Install (by hand, on the Windows PC)

1. Back up `scripts/editor.aix`, `scripts/editor.inc/onautoruneditor.inc`, `editor.ini` and `cossacks.ini` in the Cossacks 3 folder.
2. Copy `scripts/editor.inc/parity*.inc` next to the game's own `scripts/editor.inc/*.inc`.
3. Append the contents of `scripts/editor.aix.append` to `scripts/editor.aix`.
4. Add an `EditorRegisterMenu` call to `OnAutoRunEditor` in `scripts/editor.inc/onautoruneditor.inc` for each of the three commands.
5. Set `LogFileEnabled = true` in `editor.ini` and `cossacks.ini`, then start `editor.exe`. The commands appear under **Script**.

(If the game has a proper mod folder mechanism, `mods/` is empty in the install and `modman.exe` manages it; this overlay is the smallest thing that could work. Which is right is a Step 2 finding.)

## Running the pilot without the editor window

Enable editor logging and ensure `steam_appid.txt` contains `333420` next to `editor.exe`. With Cossacks 3 and the editor closed, run from the repository root in PowerShell.

```powershell
& .\tools\parity_mod\run-pilot.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Runs 10

# any other battle row: copy its settings column from tests/parity/combat.csv
& .\tools\parity_mod\run-pilot.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Runs 10 -Settings 'a=100 hussar;b=100 musketeer;nation=eng;gap=20;minutes=5'

# naval battle: copy the settings from tests/parity/naval.csv and add -OpenWater
& .\tools\parity_mod\run-pilot.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -OpenWater -Runs 3 -Settings 'a=5 galley;b=5 frigate;nation=eng;gap=20;minutes=10'
```

The script launches a fresh editor for each seed. It builds topology on the flat map, spawns the two English armies, checks their starting headings, then issues orders once the units are playable. It returns each seed's duration, survivor counts, total HP and source log path. It reads the measuring scripts from the repository and restores the installed scripts it temporarily edits when it finishes or reports an error.

For `-OpenWater`, the pilot floods the editor map before building topology and counts ships using their wood material. The `PARITY shot` log includes the firing side (`s`), weapon slot (`w`), and shooter handle (`h`). Group shots by handle to measure a ship's firing interval.

The editor needs all regular player slots before it can create the service player that processes movement paths. Without that service, the test observed 200 queued paths and a stationary battle even though the game clock and unit ticks advanced.

## Capturing single-unit timings

Use the same editor setup to run the pikeman walk and the pikeman and musketeer hit sequences from [timing.csv](../../tests/parity/timing.csv).

```powershell
& .\tools\parity_mod\run-timing.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3'
```

Walk time runs from the move order to the native endpoint event. The runner checks the endpoint against the unit's own stopping radius. First-hit time runs from the attack order to the first HP loss on a stationary, passive target. Hit cadence uses the mean interval between the remaining HP-loss events. The runner restores the game files after capture.

Use the same runner for the open-water timing rows in [naval.csv](../../tests/parity/naval.csv).

```powershell
& .\tools\parity_mod\run-timing.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Scenario n_frigate_speed,n_frigate_turn
```

The runner floods the empty editor map and builds topology before spawning the frigate at its center. The speed run uses the 40-tile endpoint event. The turn run sends the ship 20 tiles behind its starting position and records the first progress tick when the bow is within 10 degrees of the ordered bearing.

```powershell
& .\tools\parity_mod\run-timing.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Scenario n_frigate_channel
```

The channel run adds a three-tile land strip to the flooded map, checks the opening on the half-tile collision grid, and applies the game's shore collision rules before building topology. It reports whether the frigate reaches the destination within 120 game seconds. Use `-ChannelWidthTiles 12` for the wider control.

## Reading prices

The `e_price_*` rows of [economy.csv](../../tests/parity/economy.csv) need no battle: the game computes the price in `_unit_GetCostByID` from the player's unit counter. `run-price.ps1` sets the counter to `have`, calls that function from the progress state at game time 3 and logs one `PARITY price` line per row. It restores the game files when done. The result is deterministic, so one run per row is enough.

```powershell
& .\tools\parity_mod\run-price.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3'
```

Script compiler notes: `_country_GetIDBySID` and `_unit_ConvertObjSIDToID` take `var sid : String`, so pass a string variable, never a literal (a literal makes the whole section fail with `Compile script error`). Declare each local once and assign it per row.

## Upkeep and famine

`run-economy.ps1` runs the `e_upkeep_*` and `e_famine_*` rows of [economy.csv](../../tests/parity/economy.csv): `count` musketeers for player 0 in peace mode, the food stock read at game time 3 and after `minutes`, and the units still alive. A line `PARITY eco tick` every 30 game seconds shows progress in the editor's log pane.

```powershell
& .\tools\parity_mod\run-economy.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Runs 3 -Speed 14
```

What the editor does not do, and what the runner adds:
- The editor does not run player upkeep (`counter.resconsumeremains` stays 0 and the food stock never moves). The runner calls the game's own `_player_ProcessResourceConsume(0, deltatime)` every progress tick. The result is the original's arithmetic on the original's counters: 4.8 food a second for 100 musketeers (consume 3000, 30 each).
- The famine rule in `units/unit.inc/nothing.inc` only runs in game mode (`gInterface.gamemode`). For famine rows the runner patches that one test to `if True then`, so deaths are the original's rule, not a copy of it.
- `SetTimeSpeedFactor(10)` is normal speed. The progress loop clamps the speed to `gc_settings_gamespeed_2` (14), so a run can go at most 1.4 times faster, whatever number is set.
- `-Minutes` and `-Count` override the row for quick probes.

Every runner now moves the editor camera to the middle of the test field (`_control_MoveCameraToPosition(0, 0, 0, True)` in the shared setup), and ParitySetup logs the camera target.

 (2026-12-13)

- `editor.exe` exits with code 53 straight away and Steam starts the normal game instead. Putting a `steam_appid.txt` containing `333420` next to `editor.exe` makes it stay up. It opens minimized: restore the window and maximize it.
- **How commands get into the menu:** `scripts/editor.inc/onautoruneditor.inc` (the `OnAutoRunEditor` section) calls `EditorRegisterMenu('Script\Name', 'SectionName', 'Shortcut')` for every Script-menu entry. The editor.aix registrations alone do nothing visible. Add three lines there (the install step does this, shortcuts Alt+Ctrl+Shift+F1..F3) and the commands show at the bottom of the Script menu. The editor reads these files only at start, so restart it after every edit.
- **What works now (verified):** Script > ParitySetup opens a form with the settings string, spawns both armies (player 0 left, player 1 right, ten wide), finds them with `_misc_MakeListObjectsInRadius`, and logs `PARITY parsed/spawned/setup done`. Script > ParityLog logs `PARITY t=.. n0=.. n1=.. hp0=.. hp1=.. x0=.. x1=..` (alive count, total hit points and mean x per side). Pikeman hp is 90 and musketeer hp 70 in the original (9000 / 7000 for 100 each).
- **What does not work yet:** the units never move or fight in the editor. `_unit_OrderMove` with `bsearchenemy` set is accepted without an error, the progressing-pause mode is already off, and replaying the game's after-load steps (`_misc_UpdateTopologyZoneSizeToMapSize(True)`, `_misc_SetUseCollision(True)`, `_misc_ResetProgressPlayer`) changes nothing: mean x stays at -12.7 / +12.7 while game time runs on. File > Test Map (Ctrl+T) on the untitled map, and File > Open on a mission map, both end in "Access violation at address 00900A90 in module editor.exe". After that crash the editor stays up but a file dialog is stuck, so restart it.
- **Script gotchas found:** the DWScript here has no `Pos` or `Copy`; use `StrPos(needle, text)` and `SubStr(text, start, len)` (1-based). `GetDelimiterStringByIndex` also splits on spaces, so it cannot cut `100 pikeman`. A compile failure only shows as `Compile script error: <Section>` in the log, with no line number.
- **Next to try:** a saved map made with Advanced > Map Generator (the editor then has real terrain and topology), or an order sent the way a player's click is, through `PlayerExecuteStateByHandle` with `TPlayerArgs.fordtyp`, instead of the direct `_unit_Order*` call. If neither makes the army move, fall back to the scenario editor plus a stopwatch.
- Undo the overlay by restoring the four backed-up files from `build/parity_backup/` (gitignored) and removing the three parity scripts and the `steam_appid.txt` added for this editor launch.

## Gold mines

`run-mine.ps1` runs the `e_mine_gold_N` rows: N peasants at x = -5, a finished mine (`eurgol`, WriteNew with the buildings race) at the middle. At game time 4 each peasant gets `_unit_ClearOrders` and `_unit_OrderGoInside`, and from then on the progress state calls `_player_ProcessResourceIncome(0, deltatime)` every tick, because the editor does not run the player's income. The gold is read at the order and 3 game minutes later; `-Trace` logs every change of the gold amount.

```powershell
& .\tools\parity_mod\run-mine.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Runs 2 -Speed 40
```

What it found: the game's own income counter reads 13 for each peasant inside (13 x 32 / 250 = 1.664 gold a second each, 99.8 a minute), and the totals match it: 95.67 and 96 a minute with 1 peasant, 288 with 3, 480.33 with 5 (over 3 minutes, entry included). The gold comes in steps of 2 or 3 about every 0.46 s (the trace samples once per progress tick). The first gold arrives about 7.9 s after the order: the peasants stand 5 tiles away and ours gets inside about 4 s sooner (no door or entry animation, shortcut), which is the 2.3 % by which ours is higher. A run is about 1.5 minutes of real time at speed 40.

## Gathering

`run-gather.ps1` runs the `e_gather_wood` and `e_gather_stone` rows: ten peasants stand at x = -5, six trees (`leaftree`) or stones (`stones`) at x = -6 and -4.5, a storehouse (`eursto`, the game's WriteNew with the buildings race) at the middle. At game time 3 the progress state creates the storehouse and the resource objects (`CreatePlayerGameObjectHandleByHandle` in the env race, as the map generator does) and sets every tree's hit points to 10 million, since trees are born with random hit points and ours never run out. At game time 4 each peasant gets `_unit_ClearOrders` and `_unit_OrderGainResource` on the first tree. The player's amount is read at the order and 5 game minutes later.

```powershell
& .\tools\parity_mod\run-gather.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Runs 2 -Speed 40
```

What it found: wood 924 and 918 a minute (4620 and 4592 in 5 minutes), stone 1112 and 1128. A run is about 2 minutes of real time at speed 40. The first 30 s are slow (280 to 400 units, the walk and the first loads), then the rate is steady: 16.07 wood or 19.1 stone a second.

Two traps: `_player_OrderUnitsListToGainRes` aborts with `_unit_GetTObj try to get wrong baseid` on the tree it picks (the error is logged and nothing is ordered), so the runner orders each peasant itself. And the list of peasants must be built from the player's own objects: scanning the map for `body` objects also returns trees.

Food (`e_gather_food`): the progress state creates a mill (`eurmil`) with `WriteNew`, which skips the built-state script, so it calls `_unit_DoSeedWheat` itself (45 fields on open ground). Sown fields ripen after 4 * 21.875 s, so the peasants are ordered at game time 95 onto the field nearest them. Three runs: 900, 1089 and 909 a minute (4500, 5445 and 4545 in 5 minutes). Rerun the new rows only with `-Scenario e_gather_food -FirstRun 3`.

## Building time

`run-build.ps1` runs the `e_build_*` rows: peasants for player 0 stand 3 tiles left of the map middle (ten wide, 0.6 apart, as ParitySetup places every group), and at game time 3 the game's own `_player_ConstructBuildingList` places the site and orders all of them to build it. The progress state logs the first tick the site's hit points rise above the 10 it starts with (the first hammer hit) and the tick `bbuilt` turns true; the row's seconds are done minus first hit. `-Trace` also logs every hit point change, one line per round of hammer hits.

```powershell
& .\tools\parity_mod\run-build.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Runs 2 -Speed 40
```

What it found: a lone peasant swings every 0.4375 s (a house is 86 hits, 37.2 s). The sites allow 15 (house), 22 (barracks) and 10 (mill) builders (`gCustomObjPoints[cid][id].builderCount`), so ten peasants are not capped. In rounds of hammer hits with ten peasants the house gets 1, 3, 5, 9, 9, then 10 or more hits: full speed comes about 2 s after the first hit, and a round takes about 0.46 s. The mill (10 builder points for 10 peasants) varies most: 12.5, 12.6, 12.7 and once 15.6 s.

The game's clock runs at 1.4 times normal speed at most because the progress loop caps it with `gc_settings_gamespeed_0/1/2` (7, 10, 14). The runner rewrites those three names to the `-Speed` number in its patched copy, and speed 40 gives the same result as 14 within 0.3 % at about 3.5 times the pace. Builders are only ordered once the player's resources have synced (a tick or two after the start), or the order fails with site 0.

## Training time

`run-train.ps1` runs the `e_train_*` rows: a finished producer building for player 0, one unit ordered at game time 3 with the game's own `_unit_OrderProduce`, and the moment the player's counter of that unit first goes above 0. The progress state logs it once (it uses `gPlayer[1].stat.resonlife[0]` as the "already logged" flag), so the time is exact to one progress tick.

```powershell
& .\tools\parity_mod\run-train.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Runs 3
```

A building can only be spawned through ParitySetup's `WriteNew` path with the `buildings` race (`gc_racename_buildings`); with the `units` race the object is not created and the progress state logs `pobj=nil` on every tick. The runner patches that one line for side 0. Measured: peasant 12.61, 12.51 and 12.58 s, musketeer 6.05, 6.06 and 6.06 s; ours gives 12.5 and 6.0.



- Verify `ParitySaveMap` on a generated skirmish map with starting units for every player.
- Extend the pilot capture to the remaining scenarios in `tests/parity/README.md`. The pilot takes any battle row of combat.csv through `-Settings` (default: pikemen vs. musketeers); only the `c_pike_musk`, `c_hussar_musk`, `c_hussar_pike`, `c_cannon_pike`, `c_archer_pike`, `c_pike_mirror` and `v_cannon_15/25/35` rows are measured so far. For the volleys pass `mode=volley` (side B stands still, side A's gun attacks the man in row 5 of the block; `gap` is the distance minus 3, so 12, 22 and 32) with `minutes=1`, then take kills and HP lost at the end divided by the shots that landed (the `PARITY shot` lines), not the pilot's own summary. The order half of `paritysetup.inc` runs in the progress state, so a setting it reads must also be declared in `run-pilot.ps1` (as `volleyOn` is) and the script compiler refuses some constructs without saying which. `run-pilot.ps1` also logs one `PARITY shot` line per scattered shot (archers, guns), and `run-timing.ps1` logs every shot, every landing and every hit of the `hits` scenarios; its `turn` rows place the dummy at an angle and time the first shot.
- Use the scenario editor and a stopwatch or a 60 fps recording for scenarios that still need manual capture.

Notes for the next visit:
- Editor launch: `steam_appid.txt` (`333420`) next to `editor.exe`, restore the minimized window, maximize.
- Restart the editor after every `.inc` edit, and copy the changed files into the install first.
- The log is `Documents\cossacks\log\cos_*.log`; filter with `Select-String PARITY`.
- Computer-use clicks work on the editor's menus; file dialogs are blocked for the click tool, and a crash dialog on top of one blocks it too. Close the editor process and restart it instead.
- The mod install touches the game folder (listed above); `build/parity_backup/` holds the originals.

## Known gaps

- The unattended pilot builds topology and issues attack-move orders after the units have finished spawning. The editor menu still relies on the current map and immediate order timing.
- `ParityLog` reads living units and hit points directly from the game objects. Economy resources still need a separate capture path.
- The unattended pilot samples about once a second. In the editor menu, `ParityLog` still takes one snapshot per invocation.
- Positions are written as tiles; check the editor's unit against `gc_pixels_to_tile` (53.33 px per tile).

If a number cannot be had this way, `tests/parity/README.md` allows the scenario editor and a stopwatch or a frame-by-frame screen recording.

## Turning a log into a CSV row

Subtract the `PARITY setup done` timestamp from the first snapshot where either side reaches zero, or use the five-minute limit. For a fight ending between snapshots, the first zero-count snapshot gives an upper bound on the duration. Copy `n0` and `n1` into `alive_a` and `alive_b`, and `hp0` and `hp1` into `hp_a` and `hp_b`. Record the sampling interval in `notes`.

## Academy upgrades (`u_*`)

`run-upgrade.ps1` runs the `kind=upgrade` rows of [economy.csv](../../tests/parity/economy.csv): it builds the upgrade's academy, gives the player plenty, orders the upgrade as the interface does (`_unit_OrderUpgrade`, `_unit_ApplyUpgradeCostBySID`, `inprogress`, `timestart`), and logs the probed value before and after, the research time (first progress step after `upgstate.done`), and what the order took. Probes: `eff:RES`, `damage:SID:SLOT`, `shield:SID`, `speed:SID`, `fieldlife`. Prerequisites are not checked by the order functions.

```powershell
& .\tools\parity_mod\run-upgrade.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3' -Runs 3 -Speed 40
```

## Vision sight radius and name lookup (`o_sight_*`)

`run-sight.ps1` starts the hidden editor with one pair of English units a time (the `ParitySetup` spawn path) and at game time 3 calls the game's own `_unit_GetVision` for every body object near the middle, plus `_misc_GetUnitNameBySID` for a few sids. It logs `PARITY sight sid=.. raw=.. radius=.. built=..` and `PARITY name sid=.. text=[..]` lines (the editor language decides the name text; the sight numbers do not depend on it).

```powershell
& .\tools\parity_mod\run-sight.ps1 -GameFolder 'D:\SteamLibrary\steamapps\common\Cossacks 3'
```

Measured 2026-12-14 (build 3154226): `peaeng` 1 -> 24, `pikeman` 1 -> 24, `musketeer` 2 -> 28, `drummer` 6 -> 44, `hussar` 3 -> 32, `priest` 1 -> 24 tiles: `floor(20 + 4 * vision)`, confirming `_unit_GetVision` (docs/behavior/vision.md).
