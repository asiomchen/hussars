# Which mesh the game shows when (buildings, ships, walls, units)

**Status:** reverse-engineered from the shipped scripts (P2). Evidence is the building and unit state scripts (`data/scripts/units/building.inc/`: `ontagstates`, `settagstates`, `deathstage1/2`; `units/unit.inc/ontagstates` for ships and units), `lib/unit.script` (the build-progress routine and the ship-dummy progress routine), `env/env.inc/*`, and the constants in `dmscript.global`. Catalog API: `ActorCatalog` gives every `MeshVisual` a `Role` and `Stage`.

## The rule (confirmed)

The engine never selects a mesh by index. The scripts compute a mesh **name** from the object's `LODActorName` and ask the engine to switch to it. The actor's `ActorList.Items[i].Name` must therefore be `<actor>.mesh`, `<actor>1..4.mesh` or `<actor>_death1/2.mesh`; this holds for every 7-mesh building and ship (the name pattern is a consequence of the rule, not a guess).

| Situation | Mesh shown | Confidence |
|---|---|---|
| Finished (state "none") | `<actor>.mesh` (also the `DefaultMeshName` of the prop) | confirmed |
| Under construction | `<actor><n>.mesh`, n = 1 + floor(progress * 4), n in 1..4 | confirmed |
| Destroyed | `<actor>_death1.mesh`, then `_death2.mesh` | confirmed |
| Walls and gates under construction | only `<actor>1` and `<actor>2`: 3-mesh actors; progress below one half shows 1, otherwise 2 | confirmed (rule), wall = 3-mesh actor is likely |
| Walls and gates destroyed | no death mesh: the object is hidden and removed | confirmed |

Details, in plain words:

- **Construction progress** is the building's hit points divided by its maximum, only ever increasing, and only while the building is not yet complete (the build-progress routine in `lib/unit.script`). The four quarters map to the four "visual stage" bits, which the state handler turns into mesh 1..4. When hit points reach the maximum, the building switches to the finished mesh. Ships built at a port use the same quarters (the ship-dummy progress routine passes progress through the same floor(progress*4) step) and the same 1..4 names.
- **There are no damage states.** After completion the state handler only ever picks the finished mesh; losing hit points does not change the mesh. (Mesh 1..4 are not "damaged versions"; they are build stages. Fire and smoke on damaged buildings, if any, are effects, not meshes; not traced.)
- **Death** is a two-step timed sequence for buildings: when destroyed, the death state starts at visual stage 0 and shows `_death1`; after a delay (`gc_building_deathtime_0`, 30 game seconds, doubled for mines) a script advances to stage 1 and shows `_death2`; after another delay (`gc_building_deathtime_1`, 30 game seconds, doubled for mines) the object is removed. A building destroyed while still being built skips `_death1` and goes straight to `_death2` (after the raw 30 game seconds of `gc_building_deathtime_1`, with no mine doubling). The explosion effect fires only if it was finished or at least half built (construction stage 2 or 3 in the 0-based stage numbering). There is no persistent "ruin" object beyond `_death2`. The delay argument is in game seconds: `GameObjectDelayExecuteState` stores `ftime` directly for the scheduler, whose tick subtracts `timeScale * delta` where `timeScale = speedFactor / normalSpeedFactor` (10/10 = 1 at normal speed) [exe]. The building's collision mask tag 80 stays stamped through both death stages and is removed only in `OnDestroy` [exe] (see [docs/behavior/buildings.md](../behavior/buildings.md)).
- **Ships** (units whose actor has the 7 names) follow the same stage/death naming in `units/unit.inc/ontagstates`; the death delays are separate constants (`gc_unit_deathtime_*ship`). The ship `xebec` additionally swaps its material to a "scaffold-like" `xebeca` at stage 1 and `xebec` afterwards.
- **Scaffold child.** A building's first child object (the `<actor>a` actor from `autochildrenproperty`, e.g. `auscena`) is switched in step with the parent: mesh `<actor><n>a` with material `scaffold` during construction; `<actor>a` with material `detail` (`detailw` in winter; a dedicated `eurmara` for the two market actors) when finished; `<actor>_death<n>a` with material `debris` when destroyed (all other children hidden). Gates do not take this path.
- **Winter** is materials only: the season type chooses the `...w` material (`UseableWinterMaterials`) for the same meshes. No winter-specific meshes exist. Confirmed.
- **Artillery units** do not use mesh slots for death: the script swaps the whole object properties to a separate object `<sid>_death` (`cannon_death`, `framegun_death`, `howitzer_death`, `mortar_death`, `multicannon_death`; each has its own actor with one `.oss` and the live unit's material) and plays the death animation clip on it. Confirmed. Infantry and cavalry death is an animation clip (`.aaf`), not a different mesh. Confirmed.
- **Env objects** (trees, stones, plants) are different: the 2..10 numbered meshes of an env actor are random visual variants chosen at creation (`RandomMeshName` + `UseableMeshes` in the prop, 58 of 354 env props); growth and damage stages of fields are done by switching materials named `<sid>`, `<sid>5`, `<sid>6`, `<sid>7` (and `w`). Tree stumps are picked by name from a random roll (`pinestump1..4`). Confirmed. These are all `MeshRole.Other` in the catalog.

## Inventory (from `actors/**/*.actor`, template actors in `ref/` excluded)

| Group | Mesh slots | Count |
|---|---|---|
| Buildings, main actor | 7 (base, 1..4, death1, death2) | 236 |
| Buildings, main actor | 3 (base, 1, 2): walls and gates | 28 |
| Buildings, main actor | 1 (base only, e.g. animation helper actors) | 22 |
| Building attach actors (`attach/`, scaffold children) | 7, same naming with a trailing `a` | 226 |
| Building attach actors | 3 / 1 | 4 / 58 |
| Ships (units) | 7 | 9 |
| Ship attach children (`units/attach`) | 7 | 17 |
| Other unit attach actors | 1 | 68 |
| Units | 1 (`.oss`) | 106 |
| Artillery | 3: body and two wheels (not stages) | 5 |
| Env | 1 (52); 2..6 or 10 (random variants) | 104 |
| Misc, pfx | 1 (pfx debris sets: 18 and 21) | 79 + 2 |

No building or ship has death meshes without all four construction meshes. Exceptions: about 10 building actors whose slot names do not follow the pattern (mostly `*anim` helper actors, a door) and the `chaika_flag*` flag actors; the catalog gives these `Other`.

## Catalog API

`MeshVisual.Role` (`Finished`, `Construction`, `Death`, `Other`) and `MeshVisual.Stage` (1..4 for construction, 1..2 for death). The role is **derived from the naming rule above**, not looked up: the scripts build names, the catalog parses them back (`ActorCatalog.ClassifyMesh`), and only for categories `buildings` and `units` (env variants are not stages). Because the script rule is itself name-based, the name is the authoritative signal; no prop key or actor key states the role.

## Open

- Whether the walls' two build meshes show at exactly one half (`1 + stage div 3` in a 1-based stage 1..4 gives 1,1,2,2); the rule is confirmed from the script, the intent is not.
- Fire/smoke on damaged buildings (effects), `*anim` helper actors, and how Unity should place the scaffold child (offset) are not traced.
- Live visual timing of the two death stages in the original was not frame-measured; the 30 + 30 game-second delays are taken from the script constants and the binary scheduler [script][exe].
