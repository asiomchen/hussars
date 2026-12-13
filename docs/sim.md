# Simulation core (P5)

**Status:** first slice. Units fight and walk in plain C# (`src/Hussars.Sim/Core/`). Not yet in it: economy, buildings, formations, water movement, and the Unity view. Not yet compared with the original game.

## Run it

```
hussars-headless battle --a 100 pikeman --b 100 musketeer --nation eng --seed 1 --gap 20
```

The command sets up two blocks of 10-wide ranks, 0.6 tiles apart and `gap` tiles from each other. Both sides attack-move towards each other. It prints the unit stats it used, who is left, and a checksum of the final state. Unit data comes straight from the import (`GameImporter.Import`), so the install is read on every run (about 6 s).

Results on Steam build 3154226 (eng, gap 20): seed 1 leaves 78 of 100 pikemen alive after 19.2 game-seconds and seed 2 leaves 80. The musketeers get about two volleys off, about 205 hits. 100 hussars beat 100 musketeers with no losses. 1,000 against 1,000 takes 1.8 ms per tick on an M4, 18 times faster than real time. These are our numbers. The original's numbers for the same fights are still needed (see Open).

## Model

| Rule | Source in the scripts | Ours |
|---|---|---|
| tick | `gc_frames_to_time` = 1/32 s | `World.Dt`; units update in id order, one `SimRandom` (SplitMix64) stream |
| unit stats | `_unit_InitBase` (TObjBase/TObjProp, imported) | `UnitType.FromScript`: hp, shield, protection per weapon kind, weapons, search radius, min attack radius, material/cankill, usage |
| speed | `.acl` walk step (acl.md) | `ObjectData.Motion.WalkUnitsPerSecond` × `TObjBase.speed` |
| enemy search | `units/unit.inc/nothing.inc`: idle units search every `0.3 + uniqrnd·0.15` s | nearest living enemy the unit can kill, within `searchradius`, not nearer than `minattackradius`; ties go to the lower id |
| weapon choice | `_unit_GetWeaponToAttackIndex` | first enabled weapon whose `[radiusmin, radiusmax)` holds the distance, else the one with the nearest range edge |
| too close | `_unit_TryAttack` result 2 clears the order | target dropped. A musketeer (no melee weapon, min range 7.5) does not fight back in melee |
| attack timing | acl `attackN` loop: `OnAclAnimationReachedAttack` is the first item, then the clip, then `...AttackEnd` → `_unit_TryAttack` | first hit after the `attackN from idle` clip (prepare). After that, one hit at the start of each loop when `attackdelay` = 0. Clips at 32 frames/s |
| reload | `_unit_ApplyAttackPause`: `attackdelay = weapon.pause`, counted down in `Nothing` | same; a musketeer fires every 4.6875 s, a pikeman every 15-frame loop (0.469 s) |
| damage | `_misc_DoDamage` | `World.Damage`: −5 for a bullet or arrow hitting a walking fast horse, minus shield, minus `protection[kind]`, a 5% head shot for bullets and arrows (+ floor(attacker uniqrnd × 500), the attacker's fixed random), at least 1 |
| musket shot | `SHOTMUSKET` propagation `immediate` | damage applies when the shot is fired |
| movement | engine track-point mover | straight steps at the unit's speed; move orders follow a flow field (`PathGrid`: half-tile collision grid, 8 neighbours, integer costs, no corner cutting); overlapping units are pushed apart |
| passability | map collision grid | `PathGrid.FromCollision(GeneratedMap.Collision)` (water, slopes); trees and buildings do not block yet |

## Simplified or missing (each has a `shortcut:` comment in the code)

- Every weapon hits as soon as it fires. Arrows, cannon and grenades fly in the original (`_unit_DoProjectile`, ballistic children). Weapon costs (`_unit_ApplyWeaponCost`: musket shots use iron and coal) are ignored.
- Target choice is nearest-first. `_unit_SearchEnemy` also ranks targets and looks at buildings, and that ranking is not ported.
- A unit chasing a target walks straight at it, not along the path grid.
- No turning (`rotatespeed`, acl `TrackPointTurnStep`), no squads or formations (`TSquad` shield and damage bonuses in `_misc_DoDamage`), no peace mode, priests, buildings or capture.
- Units without an attack clip get a 0.5 s attack loop. The clip table is found by unit sid, then by acl lib name, not through the actor.
- The flow-field cache is cleared once it holds 64 goals.

## Open

- **Parity with the original** (PLAN P6). Run the same fights in Cossacks 3 on a Windows PC: 100 pikemen against 100 musketeers, 100 hussars against 100 musketeers, gathering rates, build and train times. Then put the survivors and durations in `tests/parity/`. Until that is done, the tests only check our own rules (cadence, damage, determinism, paths).
- Whether the hit lands at the start of the attack clip or at a frame inside it (acl.md, "Open questions").
