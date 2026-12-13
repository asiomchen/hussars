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
- **How commands get into the menu:** `scripts/editor.inc/onautoruneditor.inc` (the `OnAutoRunEditor` section) calls `EditorRegisterMenu('Script\Name', 'SectionName', 'Shortcut')` for every Script-menu entry. The editor.aix registrations alone do nothing visible. Add three lines there (the install step does this, shortcuts Alt+Ctrl+Shift+F1..F3) and the commands show at the bottom of the Script menu. The editor reads these files only at start, so restart it after every edit.
- **What works now (verified):** Script > ParitySetup opens a form with the settings string, spawns both armies (player 0 left, player 1 right, ten wide), finds them with `_misc_MakeListObjectsInRadius`, and logs `PARITY parsed/spawned/setup done`. Script > ParityLog logs `PARITY t=.. n0=.. n1=.. hp0=.. hp1=.. x0=.. x1=..` (alive count, total hit points and mean x per side). Pikeman hp is 90 and musketeer hp 70 in the original (9000 / 7000 for 100 each).
- **What does not work yet:** the units never move or fight in the editor. `_unit_OrderMove` with `bsearchenemy` set is accepted without an error, the progressing-pause mode is already off, and replaying the game's after-load steps (`_misc_UpdateTopologyZoneSizeToMapSize(True)`, `_misc_SetUseCollision(True)`, `_misc_ResetProgressPlayer`) changes nothing: mean x stays at -12.7 / +12.7 while game time runs on. File > Test Map (Ctrl+T) on the untitled map, and File > Open on a mission map, both end in "Access violation at address 00900A90 in module editor.exe". After that crash the editor stays up but a file dialog is stuck, so restart it.
- **Script gotchas found:** the DWScript here has no `Pos` or `Copy`; use `StrPos(needle, text)` and `SubStr(text, start, len)` (1-based). `GetDelimiterStringByIndex` also splits on spaces, so it cannot cut `100 pikeman`. A compile failure only shows as `Compile script error: <Section>` in the log, with no line number.
- **Next to try:** a saved map made with Advanced > Map Generator (the editor then has real terrain and topology), or an order sent the way a player's click is, through `PlayerExecuteStateByHandle` with `TPlayerArgs.fordtyp`, instead of the direct `_unit_Order*` call. If neither makes the army move, fall back to the scenario editor plus a stopwatch.
- Undo: restore `scripts/editor.aix`, `cossacks.ini` and `editor.ini` from `build/parity_backup/` (gitignored), delete `scripts/editor.inc/parity*.inc` and `steam_appid.txt` from the install.

## For later

Where the Windows work stopped, and what to try next, in order:

1. **Saved map first.** Build a map with Advanced > Map Generator (or open a saved skirmish map), then run ParitySetup on it. The untitled editor map has no terrain or topology, which may be why orders are ignored. File > Open of a mission map crashed once with the access violation above (the crash may come from the stuck file dialog, not the map); retry with a person typing the map name into the dialog, since the click tool cannot drive file dialogs.
2. **Player order path.** Send the order as a click does: fill `TPlayerArgs` (`fordtyp`, `fintlst`, `fposx`, `fposz`, `fclrord`; see `_player_OrderUnitsToAttackPoint` in `data/scripts/lib/player.script`) and call `PlayerExecuteStateByHandle`. `_player_OrderUnitsToAttackPoint` itself only orders artillery.
3. **Is the editor world ticking units at all?** Log the `Progress` state of one unit, or spawn a unit, order it to move and watch its `TObj` fields. Game time advances (about 1 s per real second) but nothing proves units are processed. View > Time and File > "Open and pause" exist in the editor and are untested.
4. **Test Map (Ctrl+T)** crashes on an untitled map. Try it on a saved map; it probably starts the full game, where editor.aix commands are not available. If so the mod would need to be a game mod (`mods` folder) instead, with the commands bound to a hotkey or a console.
5. **Once units fight:** call `ParityLog` about once a second (Script > Cadencer... F9, or a state with a timer), stop at one side's last unit, and give an explicit attack order on enemy handles. The CSV mapping is in `tests/parity/README.md`.
6. **Fallback:** the scenario editor plus a stopwatch or 60 fps screen recording, as the PLAN says. The measured numbers go straight into the CSVs, so the mod is a convenience, not a blocker.

Notes for the next visit:
- Editor launch: `steam_appid.txt` (`333420`) next to `editor.exe`, restore the minimized window, maximize.
- Restart the editor after every `.inc` edit, and copy the changed files into the install first.
- The log is `Documents\cossacks\log\cos_*.log`; filter with `Select-String PARITY`.
- Computer-use clicks work on the editor's menus; file dialogs are blocked for the click tool, and a crash dialog on top of one blocks it too. Close the editor process and restart it instead.
- The mod install touches the game folder (listed above); `build/parity_backup/` holds the originals.

## Known gaps

- `ParitySetup` spawns but does not yet order the attack-move or start the clock: the unit handles of each side must be collected first (`_player_OrderUnitsToAttackPoint(plhnd, list, x, z, bClearOrders)` takes a `TIntegerList` of handles).
- `ParityLog` has unit counts and resources (`gPlayer[pl].unitcount`, `.res[]`) but not hit points: units are not listed in `gPlayer`; walk the map's game objects and read `TObj.hp` via `_unit_GetTObj`.
- Nothing calls `ParityLog` once a second. A cadencer or timer machine is needed; until then run it by hand, or read the numbers off screen.
- Positions are written as tiles; check the editor's unit against `gc_pixels_to_tile` (53.33 px per tile).

If a number cannot be had this way, `tests/parity/README.md` allows the scenario editor and a stopwatch or a frame-by-frame screen recording.

## Turning a log into a CSV row

`PARITY` lines carry game seconds and per-side unit counts, so a fight's `duration_s` is the `t` of the last line before one side reaches 0, and `alive_a` / `alive_b` are the units at the end. Copy them into the row by hand; the log format is simple on purpose.
