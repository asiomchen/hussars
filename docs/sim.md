# Simulation core (P5)

**Status:** units fight, shoot, walk, gather, build and train in plain C# (`src/Hussars.Sim/Core/`). Squads hold formations from `formations.cfg`. Ships sail on water. Not yet in it: ferries, fishing, ports, fields and mills, building footprints, and the Unity view. Not yet compared with the original game.

## Run it

```
hussars-headless battle --a 100 pikeman --b 100 musketeer --nation eng --seed 1 --gap 20
```

The command sets up two blocks of 10-wide ranks, 0.6 tiles apart and `gap` tiles from each other. Both sides attack-move towards each other. It prints the unit stats it used, who is left, and a checksum of the final state. Unit data comes straight from the import (`GameImporter.Import`), so the install is read on every run (about 6 s).

Results on Steam build 3154226 (eng, gap 20), with turning and target ranking: seed 1 leaves 90 of 100 pikemen alive after 23.2 game-seconds and seed 2 leaves 88 after 25.0 s. The musketeers land about 210 hits. 100 hussars beat 100 musketeers with no losses, and 94 of 100 hussars survive 100 pikemen. 100 archers (`archerdip`) beat 100 pikemen in 31.5 s with 85 pikemen left (the original loses all its archers in 33.8 s); an arrow hurts one man near where it lands, never the shooter, friends included. 5 cannon kill 100 pikemen without loss. 1,000 against 1,000 (gap 40) takes 1.7 ms per tick on an M4. Both sides start with 1,000,000 of everything, so shot costs never stop a fight. These are our numbers. The original's numbers for the same fights are still needed (see Open).

```
hussars-headless battle --a 120 pikeman --b 120 pikeman --fb LINE120 --stand b
```

`--fa` / `--fb` put a side in a squad with the nation's officer and drummer, in a formation from `data/game/var/formations.cfg`. `--stand` makes that squad stand its ground until it is in hold mode (37.5 s after it stops), before the other side attacks. 120 pikemen against 120 pikemen (seeds 1 to 3): without squads side B wins with 57 to 70 left. With B as a LINE120 squad (+2 damage, +2 shield) 97 to 102 are left. With B in hold mode (+7 / +7), a pike hit on B does the minimum of 1, so B loses 0 to 2 men. Side B wins the plain fight because of the script's scan order: cells are scanned from low x to high x, and a melee unit takes the first target under 2 tiles. Check this in P6 with mirrored sides.

`battle` works for ships too, on open water: 5 galleys beat 5 frigates in 125 s without loss, because the galley's mortar (20.6–58 tiles) outranges the frigate's guns (7.5–31).

```
hussars-headless game --seed 42 --map islands --ai 2 --minutes 30
```

A whole game without a screen. It generates the map, adds its trees and stones as resources (env.inc rolls their hit points), and starts each player with the generator's 18 peasants and 1000 of each resource (`resourcestart` 0). A placeholder bot then plays each player until the AI of P8: a town centre at the start point, a mill, houses when living places run low, a third of the idle peasants each on food, wood and stone, and peasant training up to 80 units. The state is printed every 5 minutes, with a checksum at the end. On seed 42 both players reach 80 units by minute 15 and have gathered about 40,000 of each resource by minute 30. The 30 minutes run in about 5 s on an M4 (plus 9 s of loading), and the same seed gives the same checksum.

```
hussars-headless economy --nation eng --peasants 10 --dist 6 --minutes 5
```

The economy scenarios for P6. Ten peasants gather each resource 6 tiles from the storehouse: 1197 food, 958 wood and 1208 stone a minute. A gold mine with 5 peasants inside gives 499 gold a minute. The command also prints build times with 1 and 10 peasants (a house: 35.3 s and 3.7 s) and the train times and prices from the script records.

## Model

| Rule | Source in the scripts | Ours |
|---|---|---|
| tick | `gc_frames_to_time` = 1/32 s | `World.Dt`; units update in id order, one `SimRandom` (SplitMix64) stream |
| unit stats | `_unit_InitBase` (TObjBase/TObjProp, imported) | `UnitType.FromScript`: hp, shield, protection per weapon kind, weapons, search radius, min attack radius, material/cankill, usage |
| speed | `.acl` walk step (acl.md) | `ObjectData.Motion.WalkUnitsPerSecond` × `TObjBase.speed` |
| enemy search | `units/unit.inc/nothing.inc`: idle units search every `0.3 + uniqrnd·0.15` s; `_unit_SearchEnemyScanCells` | one random candidate per 4-tile scan cell (per enemy player, `mmask & kmask` ≠ 0, body or iron), nearest wins; melee weighs distance² × (1 + 0.125 × attackers) and stops early under 2 tiles; ranged units that have walked in the last 0.25 s reach 3 × uniqrnd less |
| turning | acl `TrackPointTurnStep` every 50 ms (11.125° → 222.5°/s for infantry and cavalry, 44.5°/s for guns); `_unit_TryAttack` turns first | a unit turns to its target before it attacks, within 5° |
| projectiles | `misc/projectile.inc`, `_misc_DoExplode`, `_misc_DoRoundDamage` | `Projectiles.cs`: analytic arcs for fly, angle and random throws (gravity by code, speed in tiles/s, dispersion), explode on landing or timer, round damage to everyone but the owner (at most 1 + (r/0.35)² units), custom explosions by ground, children and fragments |
| weapon choice | `_unit_GetWeaponToAttackIndex` | first enabled weapon whose `[radiusmin, radiusmax)` holds the distance, else the one with the nearest range edge |
| too close | `_unit_TryAttack` (target inside `radiusmin`) and `_unit_DoSearchVictim` (nothing to shoot, an enemy inside `minattackradius`) call `_unit_DoRunAway`: a run-away move of `gc_unit_runawaydist` = 3.5 tiles straight away from the enemy, when the unit is not standing its ground and has just walked (standtime 0) or stood more than `gc_unit_runawaydelay` = 1.3 s | same, `World.RunAway`; the unit keeps its target and readies its weapon again after the run. The `TryAttack` retreat only fires once the attack pause is over (see below); a stand-ground unit drops the target instead; ships never run |
| capture | `_misc_CheckCapture` (every 0.5 s per gun), `_unit_SearchCapturers`, `_unit_SearchProtectors` | `World.CheckCapture`: a gun changes owner when an enemy soldier is within 4.01 tiles and none of its own soldiers within 7.99; enemies within 3 tiles keep it from firing for 3.1 s. One random fitting unit per 4-tile scan cell, as in the script. Guns only: peasants and buildings are not captured, and no AI-only chance of the gun dying instead |
| attack timing | acl `attackN` loop: `OnAclAnimationReachedAttack` is the first item, then the clip, then `...AttackEnd` → `_unit_TryAttack`; `ontagstates.inc` plays every clip at interval factor 0.8 while the action is attack | first hit after the `attackN from idle` clip (prepare). After that, one hit at the start of each loop when `attackdelay` = 0. Clips at 32 frames/s, attack clips at 25.6 (`UnitType.AttackIntervalFactor`): **confirmed**, pikeman loop 0.594 s against 0.611 s measured, musketeer first shot 1.06 s against 1.07 s |
| reload | `_unit_ApplyAttackPause`: `attackdelay = weapon.pause`, counted down in `Nothing` | same; a musketeer fires every 4.6875 s, a pikeman every 15-frame loop (0.469 s) |
| damage | `_misc_DoDamage` | `World.Damage`: −5 for a bullet or arrow hitting a walking fast horse, minus shield, minus `protection[kind]`, a 5% head shot for bullets and arrows (+ floor(attacker uniqrnd × 500), the attacker's fixed random), at least 1 |
| musket shot | `SHOTMUSKET` propagation `immediate` | damage applies when the shot is fired |
| movement | engine track-point mover | straight steps at the unit's speed; move orders follow a flow field (`PathGrid`: half-tile collision grid, 8 neighbours, integer costs, no corner cutting); overlapping units are pushed apart, with a smaller disc while they move or fight (0.85 of the radius for men, 0.35 for horses; see `UnitType.SeparationScale`) |
| passability | map collision grid | `PathGrid.FromCollision(GeneratedMap.Collision)` (water, slopes); trees and buildings do not block yet |
| squads | `_player_CreateSquad`, `_player_SetSquadFormation`, `_group_Initialize`; `formations.cfg` | `World.FormSquad`: slots filled from the last mask row up, officer and drummer in the `O` cells, a mask cell 4 × 0.8 × the unit radius wide (0.6 tiles); `MoveSquad` sends each member to its slot and ends hold mode |
| squad bonuses | `_misc_DoDamage` (fAddDamage / fAddShield, the hold versions in fHoldMode); progress.inc | the target squad's shield bonus is taken off, the attacker squad's damage bonus added (not for fire arrows); a stand-ground squad that has not moved for 37.5 s goes into hold mode. LINE/SQUARE/KARE 15–196: +2/+2, hold +7/+7; 400: +3/+3; the NB (mercenary) and small LINEnPUS formations give nothing |
| ships | `_unit_IsWaterUnit` (media = water), engine ship mover | `PathGrid.ForWater(clearance)`: water cells (collision tag 2) with water within the hull radius, rounded down to half tiles; ships turn at their turn rate and make way only within 45° of their heading; ships and men don't push each other |
| ship targets | `_unit_SearchEnemyScanCellsShips`, `_unit_SearchEnemyInCellShips`; `_unit_TryAttack` bshotdirection | one random unit per scan cell (any player), an enemy man, iron thing or ship; nearest by distance² × (1 + 0.1 × attackers); flank guns turn the ship to keep the target abeam on its side |
| shot costs | `_unit_EnoughResForShot`, `_unit_ApplyWeaponCost` | a unit won't fire without the weapon's cost (musket 2 iron 4 coal); it is paid when the shot lands, never below 0 |
| gathering | `OnAclAnimationReachedWork`, `_unit_TryExtractResource`, `_res_GetHitsNeeded`, `_unit_GetPeasantResPortion` | one hit at the end of each work loop (clip workfood/workwood/workstone); 22 / 14 / 20 hits, then 45 food / 28 wood / 40 stone to the nearest storehouse that takes it; trees lose 1 hp a hit, stone never runs out; next node within 6 tiles when one is gone |
| building | `OnAclAnimationReachedConstruct` | each hammer loop (clip construct) adds 0.359375 / buildtime of progress and as much of max hp; built at 1, then its farm and consume count |
| training | `DoProgressOrders` | price charged when ordered (times costpercent/100 per unit the player has); takes buildtime seconds while `farmused < farm` |
| upkeep, mines | `_player_ProcessResourceIncome` / `Consume` | income bank: produce per peasant inside × 32 / 250 a second; upkeep: (consume + 30 food per hungry unit) × 32 / 20000 a second; famine and rebellion flags |

## Simplified or missing (each has a `shortcut:` comment in the code)

- Projectiles never hit a unit directly (the scripts aim only at buildings); the ballistic solution is ours, the engine's throw behaviour is not public; fragments draw from the world stream.
- The long-range random-cell search for guns is a full scan. Walking turns at once; the 5° facing epsilon is a guess. A unit turns in 50 ms steps after a 40 ms start delay (the delay is fitted to the seven `turn_musketeer` rows, not read from the script).
- A unit chasing a target walks straight at it, not along the path grid.
- The run-away is a straight 3.5-tile walk (no path, no map-edge clamp). A shooter only reacts once its attack pause is over: in the original the front musketeers stood until pikemen were about 4 tiles away (minimum range 7.5), and a check on every tick made ours run 2 s early. How the script schedules `_unit_TryAttack` during a pause is not read yet; the pause rule is the measured stand-in. The `DoSearchVictim` path ignores the clause that always lets a human player's units run (`not bai and difficulty <= normal`).
- Remaining `c_pike_musk` differences, seen in the Unity overlay and `tools/parity_mod/compare-*.ps1`: from 24 s to 36 s ours kills musketeers 2 to 4 s later than the original, and some of our musketeers and pikemen are left 3 to 4 tiles behind their army (the original's stay in one body). Ours ends 4 s late on average (54.9 s against 50.5 s) and loses 3 pikemen more. The stragglers came from men pushing each other apart too hard: the original's hussars pack to a median 0.19 tiles from their nearest neighbour in a melee (ours 0.46), which is why `c_hussar_musk` was 2 s slow. Separation now uses a smaller disc while units move or fight (hussars 0.35, men 0.85); the cause of the remaining pikeman gap is not found.
- Remaining `c_hussar_pike` difference: the armies' positions and the pikeman losses match through 9 s (same hit sizes, 8 per pike hit and 10 per hussar hit), then ours kills 25 pikemen a second against the original's 14. Ours ends 1.6 s early (11.05 s against 12.61 s) and loses 0.7 hussars against 6.1. In the original only 10 of 62 living pikemen are damaged at 8 s, in ours 43 of 60: it focuses its hits more. Switching off the 0.125 per attacker weight in the target search leaves the duration at 11.0 s; a search delay after each kill gives 13.1 s here but breaks `c_hussar_musk` (16.0 s) and `c_pike_musk` (59.4 s), so neither is the cause. The original starts moving about 0.3 s after the orders; ours does not wait.
- Remaining `c_cannon_pike` difference: in the original, capturing the five guns takes 10.96 to 12.05 s, and the pikemen lose 3 more men on average than in ours (97 units left on their side against 103, counting the 5 captured guns).
- Archers (`c_archer_pike`, measured with 5 seeds, plus the single-archer `hit_archer` and shot logs of the original). What matches the script: the fire arrow carries an attack mask (buildings, wood, walls), so `PickWeapon` skips it for men; the original's pikemen only ever lose multiples of 19 (25 minus 6 protection), no fire arrow hits. Aim scatter is 200 px for the dip archer (1 tile at 10), and the original's arrows land that far from the target (rms 0.57 on each axis); one in seven lands within the 0.375-tile arrow radius. The measured stand-ins, none found in the script: an archer shoots every 3.28 s, the pause plus the fire arrow's 0.78 s pause (22 consecutive shots, 3.18 to 3.32 s), added in `UnitType.FromScript`; an arrow hurts one man (the script's cap for radius 0.375 is 2 - the original lands 0.74 hits per shot into a packed block, ours 1.1 with the cap); and an archer backs off only after standing 3.0 s instead of 1.3 s (a third of the original's archers still stand between 18 and 24 s, ours almost none). Seeds: `SimRandom` used to start seed s+1 on seed s's stream, one draw later, so five seeds were nearly one run; the key is now hashed.
- The longer attack clips also slow ships' guns: the naval baselines moved (galleys against frigates 236 s, was 125 s; battleships against frigates 441 s). Archers now back off from pikemen too. None of these has an original run yet.
- Ships have no acceleration or turning circle, and the hull clearance is our guess. AI ships don't target buildings, and shells landing on water explode as on grass. No ferries (transport), fishing boats, ports or boarding.
- Squad members fight on their own once in their slots and chase targets out of formation. Which mask row is the front rank is our guess (row 0). Squads don't close gaps (`_squad_RebuildGrid`) or disband, formations aren't picked by unit count, and cavalry formations aren't set up. No peace mode, priests or capture. Buildings don't shoot.
- No building footprints or resource and exit points: peasants work, drop off and enter within 1.5 tiles of a building's centre, and trained units appear 1.5 tiles in +z.
- Fields don't grow or wear out. A finished mill gets four everlasting fields 3 tiles away instead of sowing them. Mine deposits on the map are skipped. Famine is flagged but kills no one. Income and upkeep run every tick, while the script runs them once per player progress.
- Units without an attack clip get a 0.5 s attack loop. The clip table is found by unit sid, then by acl lib name, not through the actor.
- The flow-field cache is cleared once it holds 64 goals.

## Open

- **Parity with the original** (PLAN P6). The 10 recorded `c_pike_musk` battles averaged 50.525 s in Cossacks 3 and 54.9 s in Hussars (was 23.0 s before the run-away and the slower attack clips); the 10 `c_hussar_musk` battles 13.339 s against 13.6 s (15.2 s before the softer separation); the 10 `c_hussar_pike` battles 12.611 s against 11.05 s. the 10 `c_cannon_pike` battles 11.507 s against 11.0 s (it ran to the 30 s no-damage stop before guns could be captured); the 5 `c_archer_pike` battles 33.8 s with 86.6 pikemen left against 31.5 s with 85 (58 s with 8 left before the fixes below). Duration, survivors and surviving HP are inside tolerance for all five. The other scenarios still need measurements in [the parity run sheet](../tests/parity/README.md).
- **Single-unit timings.** Hussar walk (5.563 s against 5.658 s) and hit interval (0.559 s against 0.57 s) pass as well. Pikeman walk (16.726 s against 16.688 s), hit interval (0.611 s against 0.594 s), first hit (0.386 s against 0.406 s) and musket first shot and reload all pass. [Timing measurements](../tests/parity/timing.csv)
- Whether the hit lands at the start of the attack clip or at a frame inside it (acl.md, "Open questions").
