# Parity measuring mod

Editor commands for the Windows visit (PLAN P6, Step 1). They set a scenario up and write numbers to the game log, so that the original's results land in `tests/parity/*.csv`. **Written on the Mac, not run yet:** nothing here has been loaded by the game. Every game function it calls was found in the install's own scripts (so the names and signatures are real), but how they behave in the editor is what Step 2 debugs.

| Command | File | What it does |
|---|---|---|
| `ParitySetup` | `scripts/editor.inc/paritysetup.inc` | Reads the same `settings` string as a CSV row (`a=100 pikeman;b=100 musketeer;nation=eng;gap=20`) and spawns the two blocks the way `hussars-headless battle` does. Modelled on the editor's own `CreateUnits`. |
| `ParityLog` | `scripts/editor.inc/paritylog.inc` | Writes one `PARITY t=… p0_units=… res0=…` line to the game log. Meant to run once a second and at the end. |
| `ParitySaveMap` | `scripts/editor.inc/paritysavemap.inc` | Saves the generated map as `<scenario>.map` (`UserProfileSaveMap`), for `hussars-headless map-stats`. |

## Install (by hand, on the Windows PC)

1. Back up `scripts/editor.aix` in the Cossacks 3 folder.
2. Copy `scripts/editor.inc/parity*.inc` next to the game's own `scripts/editor.inc/*.inc`.
3. Append the contents of `scripts/editor.aix.append` to `scripts/editor.aix`.
4. Turn the game log on in `cossacks.ini`: `LogFileEnabled = true` (it is `false` in a fresh install).
5. Start `editor.exe`. The commands should be reachable like the other editor scripts (`CreateUnits`, `SaveMapAs`).

(If the game has a proper mod folder mechanism, `mods/` is empty in the install and `modman.exe` manages it; this overlay is the smallest thing that could work. Which is right is a Step 2 finding.)

## What the first Windows try showed (2026-12-13)

- `editor.exe` exits with code 53 straight away and Steam starts the normal game instead. Putting a `steam_appid.txt` containing `333420` next to `editor.exe` makes it stay up. It opens minimized: restore the window and maximize it.
- With the files above installed, the editor started without errors in its log (`Documents\cossacks\log\cos_*.log`, written once `LogFileEnabled = true`). The `ParitySetup` and `ParityLog` commands did **not** appear in any menu. The Script menu is a fixed list, and the Tools and Advanced menus have nothing for `CreateUnits` either, so editor.aix sections are not menu items. Advanced > "Query State Machine..." and Script > "StateMachines..." (F7) open script tools, not obviously a way to run a named command. How the editor runs a section such as `CreateUnits` is not found yet.
- Also untested: the three sections were appended after editor.aix's closing `CurrentState = PostProcessBitmap` block. Putting them before `RegisterEditorShortcuts` is the safer place.
- Undo: restore `scripts/editor.aix`, `cossacks.ini` and `editor.ini` from `build/parity_backup/` (gitignored), delete `scripts/editor.inc/parity*.inc` and `steam_appid.txt` from the install.

## Known gaps

- `ParitySetup` spawns but does not yet order the attack-move or start the clock: the unit handles of each side must be collected first (`_player_OrderUnitsToAttackPoint(plhnd, list, x, z, bClearOrders)` takes a `TIntegerList` of handles).
- `ParityLog` has unit counts and resources (`gPlayer[pl].unitcount`, `.res[]`) but not hit points: units are not listed in `gPlayer`; walk the map's game objects and read `TObj.hp` via `_unit_GetTObj`.
- Nothing calls `ParityLog` once a second. A cadencer or timer machine is needed; until then run it by hand, or read the numbers off screen.
- Positions are written as tiles; check the editor's unit against `gc_pixels_to_tile` (53.33 px per tile).

If a number cannot be had this way, `tests/parity/README.md` allows the scenario editor and a stopwatch or a frame-by-frame screen recording.

## Turning a log into a CSV row

`PARITY` lines carry game seconds and per-side unit counts, so a fight's `duration_s` is the `t` of the last line before one side reaches 0, and `alive_a` / `alive_b` are the units at the end. Copy them into the row by hand; the log format is simple on purpose.
