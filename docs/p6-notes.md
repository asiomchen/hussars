# P6 working notes (for review)

Status of the Windows measurements as of 2026-12-14, what each one changed in the sim, and what is still open. The numbers live in `tests/parity/*.csv`; the shortcuts and their reasons live in [sim.md](sim.md). This file is only the review list.

## Measured and passing (`parity-run`, 10 seeds)

| Area | Rows | Notes |
|---|---|---|
| Timing | walk, pikeman and musketeer hits, swordsman, turn | all but `noattackclip_unit` (manual) |
| Land combat | pike v musket, hussar v musket, hussar v pike, archer v pike, cannon v pike, pike mirror | not yet: `c_pike_line`, `c_pike_hold`, `v_mortar_building` (manual) |
| Naval | speed, turn, channel, galley v frigate, frigate v yacht, battleship v frigate | all measured rows pass |
| Economy | gather food/wood/stone, gold mine 1/3/5, build, train, prices, upkeep, famine | all 26 rows pass |
| Maps | none | 14 rows waiting for the Windows map saves |

## What the measurements changed

- **Mill and fields** (`Economy.cs`): a mill sows 45 fields (7 x 7 grid, 45 degrees, four spots near the mill dropped). A field ripens after 87.5 s, holds 25000 hp, loses 100 a hit, rests 21.875 s once below 0, then regrows. Ours 1102 food a minute against the original's 966 (900, 1089, 909).
- **Gather rows** are compared inside the original's range widened by 10%, as the plan says (`ParityCompare.cs`). Mine, build and train rows keep 5%.
- **Ship shots that miss land in the water** (`Projectiles.cs`): the original makes a splash with no damage; ours had made the 900-damage blast with shrapnel, which made every cannon fight about 40% too fast.
- **Ships**: separation floor 0.9375 tiles within a side; a ship's pause runs 0.05 s longer than the weapon's.

## Fitted, not understood (check again before trusting)

- Ship separation floor 0.9375 (fitted to five yachts 1.9 apart; maybe the same constant as the yacht's explradius).
- Ship pause +0.05 s (median intervals 4.740 / 2.397 / 0.66 / 10.98 against pauses 4.688 / 2.344 / 0.625 / 10.94; the offsets vary between 0.035 and 0.053).
- Mill footprint stood in for by dropping spots closer than 1.9 tiles; the peasants' start 5 tiles from the mill is a guess (the original log's start position was not read).
- Fields: regeneration of a part-worked field (up to 10% every 31.25 s) is read from the script, not measured.

## Open

- `c_pike_mirror` (2026-12-16): fails at 10 seeds on side-B hit points (ours 2693, original 502); the 3-seed test passes. Ours gives side B 9 of 10 fights with 45 men left on average (up to 77); the original split 2 to 1 for side A, with 25 to 33 left. Two deviations: a side bias from the scan order and too one-sided a fight. Kept as a failure, not widened; a fourth or fifth original run would make the side split clearer.
- Ship first shot: the original's frigates and battleships fire 3.2 s after the order, ours 1.9 s (broadside turn); yachts differ by 0.3 s. Fights pass anyway, but the opening is off.
- Shots from a ship onto land, or from land onto water, still take the ground explosion (no water height map).
- Academy upgrades: implemented from the script records (`Upgrades.cs`, `hussars-headless upgrades` lists the table) and measured on five (rows `u_*`: wood efficiency, musketeer damage, building shield, ship speed, field life): values and costs match the script exactly; research takes 16.8 s (15 runs, 16.6 to 17.0) where the record says 15.625 s, modelled as a fitted 1.15 s wait (`World.ResearchStartDelay`). Ship speed timed on a frigate already on the map (rows `n_frigate_speed_upg`, `n_frigate_turn_upg`): 40 tiles in 24.20 s against 35.54 s, 1.47 times as fast, not 1.4, because the script floors the integer step interval (25 ms to 17 ms; turn 50 ms to 35 ms); modelled that way. Ships turn with a fitted 0.24 s start wait (`ShipTurnStartDelay`). Not verified: hit points and damage on units already built. Known gaps: `enableunit` records carry no unit list in this version;; a second `speedperc` upgrade undoes the first, as in the script (`SpeedFactor`, untested against the original); fishing, ferries, tower fire rate and gates have no sim rule; research and training run side by side in a building.
- Walk speed is recorded for the pikeman only (plan wants infantry, peasant, both horses, cannon).
- No measurement yet for LINE and hold-mode pikes, the mortar, and the whole "other mechanics" and visual lists in the plan.
- Windows time is the scarce part: the next visit should take the maps, the squad rows and as many of the other mechanics as the hooks allow.

## How the Windows runs go

`tools/parity_mod/README.md` has one section per runner (`run-pilot`, `run-timing`, `run-gather`, `run-build`, `run-train`, `run-price`, `run-economy`, `run-mine`). Seeds 1 to 3 only. `run-gather.ps1 -FirstRun 3` plays new rows only. The runners restore the game files they edit, and refuse to start with the game or editor open.
