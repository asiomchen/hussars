# Objects, actors and the reference chain

**Status:** reverse-engineered (P2). Tool: `tools/research/structtext.py` (`--trace <object>` prints the chain below). Syntax: `structtext.md`. Meshes: `osm.md` (and `.oss`, skinned meshes, documented separately). Materials and textures: `materials.md`.

## The chain (confirmed)

```
data/objects/objects.lib            sections {Name, ObjectCollection.LoadFromFile}   (units, buildings, misc, env; "progress" has none)
  -> objects/<cat>/<cat>.objects    ObjectItems[*].PropertiesFileName = .\data\objects\<cat>\<sid>.prop
    -> <sid>.prop                   one named section per property; see below
       actorproperty.LODActorName = <actor name>
         -> actors/actors.lib       section with LODActorName, LODActorFileName; inherits refactors.lib
            -> <name>.actor         Animations / TransformationFrameList / ActorList.Items[i]...MeshObjects.LoadFromFile
               -> .osm / .oss       meshes
       materialproperty.Mesh[i].DefaultMaterialName = <material name>
         -> materials/materials.lib   MaterialLibraryInterfaceName -> .\data\materials\<cat>\<cat>.mat
            -> .mat section Material.Name = <material name>
               Material.Texture.image = .\data\materials\...\<name>.dds
```

The material library is not named by the object; it comes from `actors.lib`: the actor's section inherits `MaterialLibraryInterfaceName` (`units`, `buildings`, `env`, `pfx` or `misc`) from `actors/ref/refactors.lib`. The material mesh index `Mesh[i]` matches `ActorList.Items[i]` of the actor (confirmed on the traced examples: same count and order).

Counts: 964 sections in `actors.lib` (576 buildings, 213 units, 96 env, 58 pfx, 21 misc) cover 964 of the 976 `.actor` files; the other 12 are the base templates in `actors/ref/`. 1,275 non-template `.prop` files; 1,268 name an actor present in `actors.lib` and 7 do not name one. Of 5,685 `DefaultMaterialName` values, 5,662 resolve in the library for the actor's category and 23 do not (e.g. `eursga`, `white`); likely stale data.

## Object `.prop` (`data/objects/<cat>/<sid>.prop`)

The "sid" is the file stem and equals `mainproperty.CustomName` / `BaseName` (checked for the three examples). Every `.prop` inherits sections from a `ref/ref<kind>.prop` (unit, building, env, misc, proj...). Sections (key names confirmed, meaning mostly likely): 

| Section | Keys of interest | Confidence |
|---|---|---|
| `mainproperty` | `CustomName`, `BaseName`, `RaceName` (= category), `PlayableObject`, `StaticObject` | confirmed |
| `actorproperty` | `LODActorName` (-> `actors.lib`), `DefaultMeshName` (an `ActorList.Items[i].Name`) | confirmed |
| `materialproperty` | `Mesh[i].DefaultMaterialName`, `UseableMaterials[n]`, `UseSeasonMaterial`, `UseableSummerMaterials[n]` / `UseableWinterMaterials[n]` (buildings use `<name>` and `<name>w`) | confirmed |
| `scaleproperty` | `DefaultScale.X/Y/Z`: factor applied to raw mesh coordinates. 0.5 for units (base), 0.359 for the Austrian town centre | likely |
| `directionupproperty` | `DefaultRollAngle` etc. (buildings 45 deg) | likely |
| `collisionmeshproperty` | bounding box (`CustomBoundingAABBMin/Max`), `CI*` collision radii | likely |
| `collisionmaskproperty` | `Mask[*] = 0/1 strings`: a footprint grid (buildings) | likely |
| `autochildrenproperty` | child objects attached to each mesh index, e.g. the building's scaffold object `auscena` (materials `scaffold` for the build stages, `debris` for death meshes) | likely |
| `frameanimationproperty` | `FrameAnimationCyclesLibName` (-> `data/animations/acl`) | likely |
| `statemachineproperty`, `moveproperty`, `rotateproperty`, `cmdsproperty`, ... | scripting and behaviour; out of scope here | unknown |

## Actor `.actor`

Inherits `ref/ref<kind>.actor` (unit, building, buildingattach, buildingattachship, tree, stone, mountain, pfxbones, pfxstatic, vertexcolor, obj). Counts of direct bases: refbuilding 315, refbuildingattach 231, refunit 216, refpfxbones 52, refstone 49, reftree 47. Keys used by the data (all confirmed unless noted):

| Key | Meaning | Confidence |
|---|---|---|
| `ActorList.Items[i].Name` | mesh name, e.g. `auscen1.mesh` (matches `DefaultMeshName` / `Mesh[i]` order) | confirmed |
| `ActorList.Items[i].LODList.Items[j].MeshObjects.LoadFromFile` | mesh file. 3,949 `.osm` and 327 `.oss` references; LOD index 0 in 4,172 uses, 1 in 104. In those 104 actors (buildings of the Dutch, Danish, Saxon and other nations) LOD 0 is a 24-vertex stub (`<name>b.osm`, about 660 bytes) and LOD 1 is the real model, so the engine loads the largest LOD file (`ModelBuilder.BestLod`), not the first | confirmed |
| `LODList.Items[j].DistanceMin/Max`, `FrameInterpolation` | LOD range; `afpNone` (static), `afpLinear` (frame morph), `afpLSkin` (skinned, 269 actors) | likely |
| `Animations.LoadFromFile` | `.aaf` clip table (317 actors), see `aaf.md` | confirmed |
| `TransformationFrameList.LoadFromFile` | `.tlf` (19 actors, see below) | confirmed |
| `Reference` | animation kind: `aarNone` (647), `aarMorph` (298, vertex animation `.osm`), `aarTransform` (19, `.tlf`) | likely |
| `AnimationMode` | `aamNone` (674) or `aamLoop` (290) | likely |
| `ShaderLODList.List[0].ShaderID` / `ShaderIDNoBones` / `ShaderIDIM` | engine shader selector (e.g. 19, 8, 12 for archers): the number in the `data/shaders/obj` program file names; see `materials.md` (7 = buildings, 8 and 16 to 28 = units, 6 = foliage) | likely |
| `Direction`, `Up`, `Position`, `Scale` | default transform (base has direction (0,1,0), up (1,0,0)); axis convention not confirmed | unknown |

Mesh variants per actor: buildings typically have 7 (`name`, `name1..4`, `name_death1`, `name_death2`; 371 of the building actors); these are construction stages (1..4) and destruction states (see `buildings.md` for the confirmed rule). Ships have the same 7. Units have one `.oss`.

## Traced examples

Run `uv run structtext.py --trace <sid>`. Paths below are relative to `data/`.

**archer (unit)**

| Step | Value |
|---|---|
| list | `objects/units/units.objects` -> `objects/units/archer.prop` |
| prop | `LODActorName` archer, `DefaultMeshName` archer.mesh, `Mesh[0].DefaultMaterialName` archer |
| actors.lib | `LODActorName=archer` -> `actors/units/archer.actor` (material library `units`) |
| actor | base `refunit.actor` -> `refobj.actor`; `ActorList.Items[0].Name` archer.mesh; mesh `actors/units/archer.oss`; `Animations` `animations/aaf/archer.aaf`; no `.tlf` |
| material | `units.mat` section `archer` -> `materials/units/archer.dds` (512x512 DXT5) |

**auscen (Austrian town centre)**

| Step | Value |
|---|---|
| list | `objects/buildings/buildings.objects` -> `objects/buildings/auscen.prop` (base `refbuilding.prop`) |
| prop | `LODActorName` auscen; `Mesh[0..6].DefaultMaterialName` auscen; summer `auscen`, winter `auscenw`; `DefaultScale` 0.359; child object `auscena` (scaffold) |
| actors.lib | `auscen` -> `actors/buildings/aus/auscen.actor` (library `buildings`) |
| actor | base `refbuilding.actor`; 7 meshes `auscen.osm`, `auscen1..4.osm`, `auscen_death1/2.osm` in `actors/buildings/aus/` |
| material | `buildings.mat` section `auscen` -> `materials/buildings/aus/auscen.dds` (2048x2048 DXT5); winter `auscenw` -> `auscenw.dds` |

**battleship (ship)**

| Step | Value |
|---|---|
| list | `objects/units/units.objects` -> `objects/units/battleship.prop` (units base, with the material section taken from `refbuilding.prop`) |
| prop | `LODActorName` battleship; seven `Mesh[i].DefaultMaterialName` battleship; child object `battleshipa` (`actors/units/attach/battleshipa.actor`, same 7 mesh slots with `...a.osm` meshes; its default material is `xebeca`, apparently copied from another ship) |
| actors.lib | `battleship` -> `actors/units/battleship.actor` (library `units`) |
| actor | base `refbuilding.actor`; 7 meshes `battleship.osm`, `battleship1..4.osm`, `battleship_death1/2.osm`; `Animations` `aaf/battleship.aaf`; `TransformationFrameList` `actors/units/battleship.tlf`; `Reference` aarTransform, loop |
| material | `units.mat` section `battleship` -> `materials/units/battleship.dds` (2048x2048 DXT5, `FaceCulling` fcNoCull) |

Attached parts are separate objects under `attach/`: the child `battleshipa.actor` reuses the same `.tlf`, and the sails are their own actor, `attach/battleship_sail.actor` (`battleship_sail.osm`, 181 morph frames, `Reference = aarMorph`, `Interval = 30`), with flags as `.oss` (`battleship_flag1..4`). How the sail object is attached to the ship (which property or script) was not traced.

## `.tlf` transformation frame lists (confirmed format, purpose likely)

10 files (`actors/misc/bui.tlf` and `actors/units/{battleship,chaika,ferry,fishboat,frigate,galley,xebec,yacht,yachttur}.tlf`), referenced by 19 actors (the ship and its attached `...a` actor, plus `bui`). Text, CRLF. Two lines per frame:

```
x y z                # translation (always 0 0 0 in the shipped files)
qx qy qz qw          # unit quaternion (norm 1.0000 in every row)
```

281 frames each (562 lines, 16,511 bytes), matching the 1..280 clip range in the ship `.aaf` files; frame 280 equals frame 0 (loop). All ten files are byte-identical (same MD5). The rotations are tiny (|qx|,|qy| up to 0.011, i.e. roughly 1.3 degrees): a pitch/roll bob of the ship hull on the water, used with `Reference = aarTransform`. Component order x,y,z,w is likely (w near 1). How it composes with the object's rotation is unknown.

## Open questions

- How `.oss` materials and sub-meshes map onto `Mesh[i]` (units have a single `Mesh[0]`).
- The 23 unresolved material names and 7 props without an actor.
