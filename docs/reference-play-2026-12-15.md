# Original Cossacks 3 skirmish as Poland: movement, town hall, peasant menu (2026-12-15)

One 1v1 random map, Poland vs "Нормальный" England, Summer / Land, 5000 start resources, Rich minerals, Normal size (lobby defaults). Played with computer-use on the original build 2.2.3.92.6008. Seed 1 only (one run). [seen] = observed, [guess] = unverified.

## Poland town hall (Городской центр - Польша)

- [seen] The tall bell tower rises at the **back (north) of the footprint**. The front face with the arched arcade, red ribbon stripe and orange roof faces the **camera (south-east, lower right)**. Peasants line up along the front and left sides, on a paved footprint.
- [seen] 18 peasants built it in about 25 s (placed 0:30, done 0:55); event line "Построено здание: Городской центр"; score +10.
- [seen] Panel: title "Городской центр - Польша", hp 4300 (England's is 4030), one peasant icon, the idle-peasant button with the count, an "XVIII" century slot.
- Our remake: the user reports the Poland hall is rotated to the wrong side and looks poor. Not reproduced here (see below). Check the model's yaw against the original: tower at the back, arcade facing the camera.

## Peasant panel (Крестьянин - Польша)

- [seen] Title with nation, portrait with count (18), hp 50, attack 20, shield slot. Build grid 6 columns x 3 rows.
- [seen] At 0:30, only these are lit: row 1 = House, Mill, Storehouse, Mine, Church, Port-like icon (house, windmill, storehouse, mine cart, cross, anchor); row 3 = Town Centre (only lit icon in its row, at column 4). Everything else dimmed until the centre stands.
- [seen] After the centre: more icons light in rows 1-2 (smithy, etc.); the tooltip format is in reference-play-2026-12-14.md.
- Our remake: the user says peasants show the wrong menu. Compare icon order, which slots are lit at start, and the nation in the title.

## Unit movement

Order: 18 selected peasants, right-click on open ground about 8 tiles away.

- [seen] **No instant start**: units stand about 1 s, then all walk together.
- [seen] While walking they form a loose crowd that bends round the building outline, not a straight conveyor; they trail as a curved line (an arc), the nearest ones first.
- [seen] On arrival they stand as a **tight block of 3 rows x 6 columns**, rows perpendicular to the walk direction, facing the way they walked, with even spacing. No overlap, no jitter, nobody walks again afterwards.
- [seen] Speed looks constant (no acceleration), turns are quick.
- [guess] The 1 s delay is the order-acknowledge tick; the block is the engine's group formation (see docs/behavior/orders.md).
- Our remake: the user says units still move strangely. Check: (a) arrival slots form the same 6x3 block, (b) no sliding or spinning after arrival, (c) they turn to face the walk direction, (d) they path round footprints.

## Not done: our build

Our Windows build (`build/win/Hussars/Hussars.exe`) opened to the main menu (New Game / Load Game / Quit) but ignored the synthetic mouse (no hover, no click) from the same tool that drove the original, so the skirmish was not played. Menu observation only: the menu column sits right of centre and the render filled only about 85% of the maximized window (black strip on the right).
Next: play it by hand, or run the editor batch (`SkirmishRun.Batch`) with a scripted order and compare the same three points above.

## Tooling notes

- Original's window is owned by `cossacks.exe`; grant it with `request_access("cossacks.exe")` after it runs. Starting the exe a second time shows "Can not be run twice".
- Input reaches the original only for a moment after the window is brought forward (restore with ShowWindow + SetForegroundWindow on its handle), then is dropped; one action per refocus worked. Batch the first click straight after refocusing.

## Code check against the notes (same day)

- Peasant menu [seen in code]: `SkirmishInput.cs` (~line 788) lists only the 13 roles in `BuildRoles`, packed column by column (3 rows), and drops roles the nation lacks. The original shows a fixed 6x3 grid with fixed slots (row 1 house, mill, storehouse, mine, church, port; Town Centre in row 3), dimmed until the requirements stand. Fixed (unverified in play): `BuildSlots` is now a fixed 6x3 grid, unmet slots dimmed, Church and Port added; Mine, Wall, Gate slots stay empty (no role/placement yet). Slot order source not found yet (look in `data/scripts` / `data/ui` for the peasant build list).
- Town hall: `SkirmishGame.ScaleAndYaw` takes yaw from `.prop` `DefaultRollAngle`; `polcen.prop` says 135, same as `engcen.prop`, so a wrong side for Poland only is not a yaw-constant error. Poland differs in two ways: its collision mask is 11 columns and asymmetric (England's is 14), and its bounding box is taller (Y max 3.55 vs 2.40, the tower). Suspects: the footprint mask is not rotated with the roll angle, or the model's front axis differs. [open] needs a screenshot of ours.
- `polcen.prop` also has an `autochildrenproperty` child `polcena` (scaffold overlay). `SkirmishGame` never reads building children, so the finished hall cannot draw it; not the cause.

## Screenshots (local only, the game's art, not committed)

`build/references/c3-poland-2026-12-15/`: 01 start, 02-03 peasant selection and panel, 04-08 Poland town hall (ghost, built, zoom, selected, centre panel), 09-12 move order at 0 s, 2 s, 5 s and arrival block. Put the same shots from our build in `build/references/hussars-poland-<date>/` with the same numbers to compare side by side.

## Town hall rotation: cause and change (unverified on screen)

- Exit points in `objcustom.cfg` are unrotated offsets (docs/behavior/buildings.md), so the building's front faces its last exit point: Poland (+1.68, +1.68), the diagonal most nations use. In the original the Poland tower stands behind the front, so the tower direction after the roll should be opposite the exit.
- Mesh (Z-up) tower offset of `polcen.osm` is +1.05 on mesh y; with roll 135 and Unity's `RotateY(+roll)` the tower ends 91 degrees off the exit (beside it); with `RotateY(-roll)` it ends 179 degrees off (behind). Pol, Pie, Spa and Pru (all roll 135, exit (k, k)) agree. Other nations' towers are not a reliable front marker, so this is one clear case plus theory, not a full proof.
- Theory: the importer maps game (x, y, z) to Unity (x, z, y), a mirror; a mirror reverses rotation direction, so the engine's roll must be applied negated. Units already negate their facing (`270 - facing`); buildings did not.
- Change: `SkirmishGame.ScaleAndYaw` now returns `-DefaultRollAngle` (ghost and placed buildings share it). Map-placed buildings use the map's own quaternion and are untouched. Check in play: Poland hall tower at the back, arcade towards the camera; other nations' buildings also turn by 90 degrees (45 vs 135 pairs swap), look at barracks and houses too.
