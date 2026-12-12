# Animation cycles (`data/animations/acl/*.acl`) and unit speed

**Status:** reverse-engineered (P2). Tool: `tools/research/acl.py` (`--scan`, `--unit <sid>`, `--unit <sid> --foot`). Syntax: `structtext.md`; clip tables: `aaf.md`; skinned meshes: `oss.md`. All 28 `.acl` files (738 cycle entries) and the 5 libs parse. **Imported** (P2): `AclReader` (`src/Hussars.Formats/AclReader.cs`) reads the cycles; `GameImporter` resolves each unit's `.acl` and stores `GameData.Cycles` (every `.acl` a unit uses) and `ObjectData.Motion` (see "Import" below).

An `.aaf` clip is a frame range of a mesh. An `.acl` file is the layer above it: **named cycles** that chain clips, and for walking cycles say how far the unit moves per tick. The unit's state machine (scripts) asks for a cycle by name and the engine plays it.

## Files and the link from a unit

```
objects/units/<sid>.prop   frameanimationproperty.FrameAnimationCyclesLibName = <lib name>   (usually = sid)
  -> animations/acl/acl.lib (+ acl_dlc1/2/3.lib, acl_exp1.lib)   section {Name, FileName = ...\<x>.acl}
    -> animations/acl/<x>.acl   cycles
       -> items: AnimationName = clip name in the actor's .aaf   (actors.lib -> .actor Animations.LoadFromFile)
```

`resource.lib` names the library: `AnimationsLibraryFileName = ...acl\acl.lib` (confirmed). 154 entries, 124 distinct names over the five libs; where a name repeats (the DLC libs re-list some base names) it maps to the same file every time. `refunit.prop` defaults the lib name to `unit`, which has no entry (only `unitbox` is left on it; static). 145 object props resolve to an `.acl`; the two that don't are `unitbox` and `framegun_death`. **confirmed**

Files and who uses them (props incl. `dip` and nation variants):

| acl file | props | walk `TrackPointMoveStep` | examples |
|---|---:|---:|---|
| `infantry.acl` | 48 | 0.03 | pikeman, roundshier, musketeer, chasseur, bagpiper, drummer, lightinfantry |
| `infantryarcher.acl` | 5 | 0.03 | archer (+ sco/tur/dip) |
| `infantrygrenadier.acl` | 8 | 0.03 | grenadier, musketeer18den |
| `infantryofficer.acl` | 4 | 0.03 | officer variants |
| `infantryswordsmansco.acl` | 1 | 0.04 | swordsmansco |
| `peasant.acl` | 8 | 0.0375 | peaaus ... peaukr (also work/construct cycles) |
| `hardhorse.acl` / `hardhorsetatar.acl` | 23 / 1 | 0.0525 | reiter, cuirassier, dragoon*, cossackdon, lightcavalry |
| `fasthorse.acl` | 10 | 0.09 | hussar*, croat, cossacksich, hackapell, raidersco |
| `cannon`, `framegun`, `howitzer`, `mortar`, `multicannon` | 2 each | 0.020625 / 0.020625 / 0.020625 / 0.0225 / 0.018 | guns (each also a `_death` prop) |
| ships: `battleship`, `chaika`, `ferry`, `fishboat`, `frigate`, `galley`, `xebec`, `yacht`, `yachttur` | 1 each | 0.015 / 0.0375 / 0.028125 / 0.015 / 0.028125 / 0.0375 / 0.02625 / 0.0375 / 0.065625 | |
| `shipsail`, `shippaddle` | 9 / 8 | none | attached sail and paddle objects of ships |
| `balloon`, `bui`, `pfx` | 1 / 1 / 0 | none | |

Cavalry: the horse is a child object (`actors/units/attach/<sid>_horse.oss`, autochildren of the rider's prop). Its own prop has an empty lib name; the unit's `frameanimationproperty` has `FrameAnimationSwitchChildren = True` and children `FrameAnimationSynchronizeOption = fasoInherited`, so a cycle switch on the rider switches the horse to the same cycle/clip names (the horse actor uses the rider's `.aaf` name). likely

Traced:

| unit | prop lib name | acl | actor / aaf |
|---|---|---|---|
| archer | `archer` | `infantryarcher.acl` (77 entries, 15 names) | `archer.aaf`; 16 clip names the acl uses are not in it (see below) |
| musketeeraus | `musketeeraus` | `infantry.acl` | `musketeeraus.aaf` |
| hussar | `hussar` | `fasthorse.acl` (69 entries) | `hussar.aaf`; horse mesh `hussar_horse.oss` |
| peaaus (peasant) | `peaaus` | `peasant.acl` (79 entries, 25 names) | `peaaus.aaf` |

`uv run acl.py --unit <sid>` prints the same chain, the cycle table, the speed numbers and (with `--foot`) the measurement below.

## File structure

Struct-text (`structtext.md`): a file is one anonymous section holding an array of cycle entries. Some files inherit blocks through `refurl`: `animations/ref/refunit.acl` (templates `default`, `idle`, `walk`) and `animations/ref/refspeed.acl` (a table of `<unit>idle` / `<unit>walk` speed presets, used by `peasant` and the artillery and ship files via `global : struct.begin {refurl=...refspeed.acl; refkey=.<unit>walk}`). `infantry*.acl` and the horse files write the numbers inline.

| Field (per cycle entry) | Meaning | Confidence |
|---|---|---|
| `Name` | the cycle the game asks for (`idle`, `walk`, `attack0`, ...; see below) | confirmed |
| `From` | the cycle that is playing when the switch is requested. `(Name, From)` is the key: one `Name` has up to 9 entries. `Name == From` is the **loop** that plays while the unit stays in that state; the others are **transitions** (prepare, unprepare, trans) that run first | likely (structure is regular: every name appears once per possible From) |
| `CyclesList` | `False` in 731 entries. `True` only in `shipsail`/`shippaddle` (7 entries, no `Options` or `global`). Meaning unknown | unknown |
| `Options.acoSmoothAnimation` | `True` everywhere: blend between clips (the engine blends frames, see `SetGameObjectMinFrameBlend` use in scripts) | likely |
| `Options.acoSkipActions` | `True` on 333 entries: the idle, walk and death loops and many transitions that leave an attack or `walk` stance (attack loops with exec items are `False`). Probably lets the engine skip the item list when a switch is forced | unknown |
| `Options.acoRandomCycle`, `acoRandomFrame` | `True` in 3 entries: the horse `idle` loop (hardhorse, hardhorsetatar, fasthorse). Items are `idle x10`, then `idle_rest x1`: random loop count and start frame so a herd does not idle in sync | likely |
| `global.Action` | always `actTrackPoint` (217 entries) | confirmed |
| `global.TrackPointMoveStep` | movement step of this cycle; `0` in 163 of 217 `global` blocks (idle, attack, work, death) | confirmed |
| `global.TrackPointTurnStep` | turn step; 11.125 infantry/cavalry, 10 death, 2.225 cannon, 8.9 mortar/howitzer, 1.1125 to 4.45 ships | confirmed |
| `global.TrackPointMode` | `mmNone` (163) or `mmDoTrackOnce` (54): walk cycles follow the path point list once | likely |
| `global.TrackPointIdleName` | cycle to return to when the path ends (`idle`, `idle0`, ...) | likely |
| `global.TrackPointPreset` | always empty | - |
| `items[n].Action` | `actTrackPoint` (927), `actAnimation` (749), `actExecuteState` (109): executed in order | confirmed |
| `items[n].AnimationName`, `NumberCycle` | clip name (a key of the unit's `.aaf`) and repeat count. 1 almost everywhere, 10 in the horse idle, 0 in the balloon (`transform`, `rope`: probably "run until stopped") | clip name confirmed, NumberCycle 0 unknown |
| `items[n].ExecuteStateName` | script state to run at that point: `OnAclAnimationReachedAttack` / `...AttackEnd` (51 each), `...ReachedWork` (3), `...ReachedConstruct` (1), `OnAclAnimationEnd`, `OnAclAnimationFloat` (balloon). These are real states in `scripts/units/unit.aix` | confirmed names; timing likely |
| `items[n].TrackPointMoveStep/TurnStep/Mode/IdleName` | an `actTrackPoint` item changes the movement mid-cycle | confirmed |

How items compose: `walk` from `idle` is "play `prepare0`, then start moving with the walk step" (one `actTrackPoint` item with step 0 and mode none before the clip, the moving item after it). The unit does not move during the prepare/unprepare clips; the loop entry `walk` from `walk` has the step in `global` and just plays `walk`. For archers an attack is split into `attack0before`, an `OnAclAnimationReachedAttack` item (the release point), `attack0after`, then `OnAclAnimationReachedAttackEnd`; other infantry have the two exec items around one clip. Timing of the exec items relative to the clip frames is not verified.

## Import

`GameImporter` follows the chain above for every non-building nation object: objects.lib -> `.objects` -> the unit's `.prop` -> `frameanimationproperty.FrameAnimationCyclesLibName` -> `acl*.lib` (all libs in the folder, `acl.lib` first, first entry for a name wins) -> `.acl`. `ObjectData.Motion` (`MotionData`) holds:

| Field | Meaning | Confidence |
|---|---|---|
| `AclLib`, `AclFile` | lib name and the `.acl` it resolves to (no extension) | confirmed |
| `WalkClip` | `AnimationName` of the first clip item of the `walk` from `walk` loop | confirmed |
| `WalkMoveStep` | that loop's `global.TrackPointMoveStep` (world units per move interval) | confirmed (it is the file's number); that it is the speed: likely |
| `MoveStepIntervalMs` | `moveproperty.MoveStepInterval` of the prop (25 everywhere; default 25) | value confirmed, unit ms likely |
| `WalkUnitsPerSecond` | `WalkMoveStep * 1000 / MoveStepIntervalMs` (infantry 1.2) | **likely** |

`GameData.Cycles` maps the `.acl` file name to its cycle list (`AclCycle`: Name, From, Options, global move/turn step, mode, idle name, and `AclItem`s with Action, AnimationName, NumberCycle, ExecuteStateName and the track-point values). `GameData.CurrentFormatVersion` is 2.

Coverage on the shipped game (Steam build 3154226): of 798 unit objects (24 nations), **752 have a walk step** and 46 have none: `unitbox` (23, static; the prop keeps the default lib name `unit`, which has no `acl*.lib` entry) and `field` (23, its prop has no cycles lib name). Every walk loop found names the clip `walk`. No import problems.

Almanac check: the almanac's `speed` is the old `gc_obj_speed_*` constant, our value is `WalkMoveStep / 0.0009375`. They agree for every unit except 105 values (83 retuned, 21 `unitbox`, 1 `tatar`): `cannon`, `framegun`, `howitzer`, `multicannon`, `ferry`, `chaika` and `swordsmansco` (retuned in the `.acl`, see above), `tatar` (the script block sets no speed, the `.acl` is the hard-horse step) and `unitbox` (static). These are listed in `Parity.cs` as known almanac errors.

## Cycle names and unit states

Names are a fixed vocabulary (`gc_anim_*` constants in `dmscript.global`) chosen by `OnTagStates` from the unit's state tags (move: idle/turn/walk; action: attack/build/work; weapon: none/0/1/2; essential: death). Script evidence, in my words:

| State | Cycle(s) asked for |
|---|---|
| idle, turning in place | `idle` (weapon "none"); `idle0`/`idle1`/`idle2` for weapon slots 0/1/2 |
| walking | `walk`, or `walk0/1/2` per weapon slot; falls back to `walk` when the unit's clip table has no such clip (checked with a helper that tests for the clip) |
| attacking | `attack0/1/2` by weapon slot (weapon "none" uses `attack0`) |
| dying | `death`, or `death0/1/2` by weapon slot |
| peasants | `workfood/workwood/workstone`, `construct`, `walkfood/...` and `idlefood/...` when carrying or working |
| stance changes | `prepare0..2`, `unprepare0..2`, `trans01/02/10/12/20/21` between stances (idle <-> weapon-ready, stance <-> stance); only appear as the first item of a transition entry |
| other names in the files | `walk0/1/2` loops, `turn*`, `collide*`, `walkprepare*` exist as constants; the shipped acl files do not define `turn`/`collide` |

So weapon slot 0/1/2 (`idle0/1/2`, `attack0/1/2`) is the "stance" the unit holds, and `trans` clips move between them. The unit's initial cycle is `idle`, the move animation names are set to `walk`/`idle`, and "use animation cycles" is switched on for the track-point mover (so the cycle's `TrackPointMoveStep` is what moves the unit).

Cycle names in the `.acl` are matched to **clip names of the unit's `.aaf`** one to one (`AnimationName` = `.aaf` clip name). An acl file is shared by many units and lists every stance (0, 1, 2): in `--scan` about 100 of 145 props use an acl that names clips (`walk1`, `walk2`, `attack2`, `death2`, `trans*`, `prepare2`, ...) their `.aaf` does not contain. The scripts test for clip existence before choosing a name, so that is expected, not an error. Props without `walk` and `idle` clips: `balloon`, `bui` and the `*_death` gun props. **confirmed** (script behaviour likely)

Clip frame rate: the `.aaf` ranges are in frames at 32/s (`aaf.md`). With the walk cycle's interval factor (below) the engine plays them faster or slower.

## Where movement speed comes from

**Answer: the walk cycle's `TrackPointMoveStep` in the `.acl`.** Confidence: **likely** (strong circumstantial evidence: the numbers are the old design constants times a fixed factor, and the clips' foot speed agrees; no engine source). The real-time conversion is a second, weaker inference (see below).

Evidence:

1. `refunit.prop` `moveproperty` is `MoveStep = 0.03`, `MoveStepInterval = 25`; `rotateproperty` `TurnStep = 10`, `TurnStepInterval = 50`. No unit `.prop` outside `objects/ref` overrides them. Units also switch on "use animation cycles" in their initial state, and the cycle's `TrackPointMoveStep` then replaces the prop default (acl value for infantry 0.03 equals the prop default).
2. The speed multiplier `TObjBase.speed` is applied in the unit's init as a multiplier of the **interval**: `movestepinterval = floor(movestepinterval * speed)`, same for the turn interval. Speed upgrades (`gc_upg_type_speedperc`) set it to `1 / (speed * (1 + value/100))` (a 40% sailing upgrade gives 0.714, i.e. 40% shorter interval = 40% faster). So `speed` is a pure multiplier on an engine-side step rate, with the base set by the acl. For speed = 1 nothing is changed. (This is why P1 found only the multiplier 1.)
3. The commented-out `gc_obj_speed_*` lines in `unit.script` were the original design values, and the acl numbers are exactly those values times 0.0009375 (= 0.03 / 32), for 12 of the 17 constants: default 32 -> 0.03 (all infantry, officers, grenadiers, archers), peasant 40 -> 0.0375, hardhorse 56 -> 0.0525, fasthorse 96 -> 0.09, mortar 24 -> 0.0225, fishboat 16 -> 0.015, battleship 16 -> 0.015, yacht 40 -> 0.0375, galley 40 -> 0.0375, frigate 30 -> 0.028125, xebec 28 -> 0.02625, yachttur 70 -> 0.065625. The five exceptions show the acl was retuned afterwards: cannon/howitzer 20 -> 22 (0.020625; the old 0.01875 is still commented in `refspeed.acl`), multicannon 16 -> 19.2 (0.018), ferry 28 -> 30 (0.028125), chaika 55 -> 40 (0.0375). Also infantry `swordsmansco` has 42.67 (0.04), which has no constant; its script block gives the Scottish version a different walk interval factor (1.12, others 1.25). TurnStep follows the same pattern: `gc_obj_rotatespeed_*` (5, 1, 4, 4, 5, 2) times 2.225 gives 11.125, 2.225, 8.9, 8.9, 11.125, 4.45 (the values seen in the acl). The units a `gc_obj_speed_*` applied to are the entries in `unit.script`: peasants (40), fast horse (96), hard horse (56) for reiter-type and dragoon-type blocks, cannon, howitzer, mortar, multicannon, framegun (cannon), fishboat, yacht, yachttur, galley, frigate/xebec/battleship/chaika, ferry.
4. Where the .acl and the almanac differ (cannon, howitzer, multicannon, ferry, chaika, swordsmansco), the acl value is what the engine data holds. Use the acl.

**Per unit** the speed is the walk step of the acl its prop selects. Since `speed` stays 1 in the base data, all units on `infantry.acl` walk at the same speed; differences between infantry exist only for `swordsmansco` and for the file choice (peasants 0.0375 are 25% faster than soldiers; hard horse 0.0525; fast horse 0.09). Stationary cycles (idle, attack, work, death) have step 0; so "most values are 0" is by design, the walk loops carry the step. Within one file, the `walk0/walk1/walk2` loops and the walk steps inside the transition entries carry the same number (e.g. all 0.03 in `infantry.acl`).

### Real-time conversion (likely, not confirmed)

If `MoveStepInterval = 25` is milliseconds and one step is made per interval (the same unit as the mesh positions after `DefaultScale`), then **speed = step * 1000 / 25 = 40 * step world units per second**: infantry 1.2, peasants 1.5, scots swordsman 1.6, hard horse 2.1, fast horse 3.6, cannon 0.825, frigate 1.125, yachttur 2.625. This is the same as `gc_obj_speed_x` times 0.0375: and 0.0375 = 2 / 53.333 (`gc_pixels_to_tile`), i.e. the old speed constants (pixels per half second) convert exactly to tiles per second if one world unit is one tile. That exact fit is why this is rated likely; the assumption "1 world unit = 1 script tile" was not tested independently (a soldier is 1.0 units tall: the 2.0-tall `.oss` times scale 0.5).

## Root motion and foot sliding (question 3)

**No root motion in the clips.** Over a full walk clip the net first-to-last drift of the posed mesh centroid is at most 0.06 model units per axis (mostly the vertical bob) for every unit tested: pikeman, archer, musketeer, peasant, scots swordsman, and the horse meshes of hussar, reiter, croat, cuirassier. The animation is in place; the engine moves the object. **confirmed** (hypothesis b rejected as a source of speed).

**Foot-planting matches the step.** In the clips the facing direction is -Y. The planted foot moves +Y relative to the body at a constant rate (vertices touching the ground, median per clip frame, model units; world distance = model * `DefaultScale`):

| unit | measured model units / clip frame | step * frame ms / 25 / scale (see below) | ratio |
|---|---:|---:|---:|
| pikeman | 0.065 | 0.060 | 1.09 |
| archer | 0.0625 | 0.060 | 1.04 |
| musketeeraus | 0.069 | 0.060 | 1.15 |
| peasant (peaaus) | 0.087 | 0.075 | 1.16 |
| swordsmansco | 0.100 | 0.089 | 1.12 |
| reiter / cuirassier (hard horse, scale 0.5375) | 0.113 / 0.112 | 0.098 | 1.15 |
| hussar / croat / cossacksich (fast horse) | 0.2415 / 0.2432 / 0.2153 | 0.209 | 1.03 to 1.16 |

The predicted column assumes: the walk clip plays at 32 clip frames/s times the unit's `walkintervalfactor` (script: 1.25 for infantry, peasants and hard horses; default 1 for fast horses; 1.12 for scots swordsman), and movement is one `TrackPointMoveStep` per 25 ms. With that, **one clip frame lasts 25 ms for infantry and hard horses, so each frame moves the unit exactly one step** (0.03 world units = 0.06 model units, and the foot slides back 0.06 model units per frame), and a fast horse frame lasts 31.25 ms and moves 1.25 steps. All 10 units tested come out 3 to 16% above the prediction (the measure includes sliding vertices, so a small positive bias is expected), none below, and the ordering between unit classes is reproduced. This is evidence for both the 25 ms interval and the `walkintervalfactor` semantic "playback rate = 32 fps * factor" (a factor above 1 plays faster). Alternative readings (one step per 1/32 s, or factor as a slow-down) predict 25% or more error. Confidence: **likely**.

Consequence for an engine: advance walk animation time by `dt * 32 * walkintervalfactor` clip frames while the unit moves at `40 * TrackPointMoveStep` world units/s. Feet then stay planted to within about 10%.

Wheeled guns have no leg clip; their wheels are rolled procedurally from the distance moved (`InitRollBehaviour` sets a 0.01 move step and wheel radius ~0.34), and ships bob using the `.tlf` list (`actor.md`), so neither has a foot problem.

## Other findings

- `animations/tpl/tpl.library` (`TrackPointLibraryFileName` in `resource.lib`): one profile `unit` with `MoveStep 0.264`, `MinMoveStep 0.1`, `MaxMoveStep 0.9`, `StrafeMoveStep 0.264`, interval range 0.5 to 1, acceleration 1.5/1, `MaxTurnAngle 70`, `AnimCycle walk`. It is a locomotion template (blending steps and accelerating) but every `TrackPointPreset` in the acl files is empty, so it is not used for unit speed. unknown
- `TrackPointMoveStep` in `unit.script` initial state is only set explicitly (0.01) for wheeled guns' roll behaviour.
- `gc_settings_gamespeed_*` (7, 10, 14) is the game-speed setting, separate from unit speed; it is a time scale, not stored in the acl.

## Open questions

- Is `MoveStepInterval` really milliseconds, and the move rate fixed in real time (not scaled by game speed)? Fit is good but no engine source.
- What `acoSkipActions` and `CyclesList = True` do exactly, and what `NumberCycle = 0` means.
- When the `OnAclAnimationReachedAttack` item fires relative to the clip (before it plays vs. at a marker): archers split the clip in two, other units do not.
- Per-nation `walkintervalfactor` overrides are keyed on the last three letters of the sid in the script (only `sco` swordsman differs among units with their own acl); the importer already holds the base value in `TObjProp.walkintervalfactor`.
- Whether units with `speed != 1` at start exist (all start at 1; only upgrades change it).
- 1 world unit = 1 script tile is assumed, not proven.
