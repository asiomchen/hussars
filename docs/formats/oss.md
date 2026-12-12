# Skinned meshes (`data/actors/**/*.oss`)

**Status:** reverse-engineered (P2). Code: `src/Hussars.Formats/OssReader.cs` (engine reader, posing), `tools/research/oss.py` (research reader, OBJ export, `--scan`). All 335 `.oss` files under `data/actors` parse with every byte accounted for.

Little-endian binary. One file holds one mesh (all parts merged into a single vertex/triangle list), plus a rigid animation: per-bone, per-frame transforms. It is **skeletal, not vertex-morph**, even though the `.aaf` clips say `morph` (that word is just the blend mode name).

The `.actor` descriptor points to it with `ActorList.Items[0].LODList.Items[0].MeshObjects.LoadFromFile = ...\archer.oss`, and the `.aaf` named by `Animations.LoadFromFile` supplies the clip ranges.

## Layout

All counts come from the header. `V` = vertices, `T` = triangles, `U` = UVs, `B` = bones, `F` = frames.

| Offset | Size | Type | Meaning | Confidence |
|---|---|---|---|---|
| 0 | 4 | u32 | `F`, number of frames (includes frame 0, the bind pose) | confirmed |
| 4 | 4 | u32 | Always 30 in all 335 files. Probably a nominal frame rate; not the `.aaf` 32/s | unknown |
| 8 | 4 | u32 | `B`, number of bones (rigid parts), 1 to 42 seen | confirmed |
| 12 | 4 | u32 | `V`, vertex position count | confirmed |
| 16 | 4 | u32 | `T`, triangle count | confirmed |
| 20 | 4 | u32 | `U`, UV count | confirmed |
| 24 | 12 V | 3 x f32 | Vertex positions (x, y, z), bind pose, Z up | confirmed |
| next | 12 T | 3 x u32 | Triangle position indices (into positions) | confirmed |
| next | 8 U | 2 x f32 | UVs (u, v). Range about -0.01 to 4.05, so textures tile; v is bottom-up: use 1 - v (verified on `.osm`, see osm.md) | likely |
| next | 12 T | 3 x u32 | Triangle UV indices (into UVs), parallel to the position triangles | confirmed |
| next | variable | see below | Per-vertex skin binding, V records | confirmed |
| next | 28 B F | see below | Bone transforms, bone-major | confirmed |

Position and UV indices are separate, so a corner is the pair (position index, UV index). An engine needs to split vertices where the same position has more than one UV. There are no stored normals, tangents or colours; compute normals from the triangles. Winding was not checked against a renderer.

### Skin binding

For each of the `V` vertices:

| Size | Type | Meaning |
|---|---|---|
| 4 | u32 | `n`, number of influences (1 to 5 seen) |
| 8 n | `n` x (u32 bone, f32 weight) | Bone index (< `B`) and weight |

Weights sum to 1 (error < 1e-6 on all files). 149225 of 149964 vertices use one bone with weight 1.0, so the mesh is almost entirely rigid parts; 739 vertices across the set (500 two-bone, 161 three, 63 four, 15 five) blend bones, for example at joints.

### Bone transforms

`B x F` records of 28 bytes, **bone-major**: `index = bone * F + frame`. Each record is 7 f32:

| Floats | Meaning |
|---|---|
| 0..2 | translation (tx, ty, tz) |
| 3..6 | unit quaternion (x, y, z, w), w last |

Frame 0 is the identity for every bone in all 335 files, so the stored positions are the bind pose. Quaternions are unit length in all 1.6 million records.

Posed vertex, per influence: `v' = conj(q) * v * q + t`, i.e. rotate `v` by the **inverse** of the stored quaternion, then add the translation. Final position is the weighted sum over influences. Confirmed by measuring how the gap between adjacent vertices of different bones changes during animation (inverse rotation keeps joints closed; the plain rotation tears them apart). The rotation is about the model origin, not a bone pivot, so the translation absorbs the pivot offset. Exactly which handedness convention this corresponds to is unresolved; the formula is what matters.

There are no bone names, no parent links and no hierarchy in the file: each bone is an independent rigid transform. Some bones have no vertices.

## Animation and the `.aaf` clips

The `.aaf` ranges index directly into the frame axis, with frame 0 as the bind pose (e.g. archer `walk` 1..24, `idle` 28..78, `death` 80..129, `attack0` 130..157). For archer `F` = 159, so valid frames are 0..158 and the last clip ends at 157. Across the 116 unit meshes that have an `.aaf`, `F` equals the largest clip end frame plus 2 in 83 cases, plus 1 or 3 in 25, and differs more in a few (ships, drummers, grenadiers). Treat it as "frame count in the file", and clamp clip ranges to it.

Playback speed in game seconds is defined by the `.aaf` (32 frames per second) and `.acl` files, not by the header's 30. Interpolating between frames (lerp translation, slerp quaternion) is presumably what the game does for in-between times; not verified.

## What is not in the file

- No LODs: one mesh per file. Lower-detail meshes are probably separate `.oss` files referenced by the `.actor` LOD list.
- No materials or texture names (they come from the `.actor`).
- No bounding box (compute from positions per frame).
- No normals.
- No bone names or hierarchy.

## Validation

- Size check: `24 + 12V + 12T + 8U + 12T + sum(skin records) + 28*B*F == file size` holds exactly for 335 of 335 files.
- All position indices < `V`, all UV indices < `U`, all bone indices < `B`.
- Archer at frame 0 is a T-pose figure about 2.0 units tall (Z up); at walk frame 12 the arms are down and the legs apart.

## In Unity (verified by rendering, `tools/preview_models.sh`)

- Axes: game `(x, y, z)` → Unity `(x, z, y)`. A bone's stored quaternion `(x, y, z, w)` becomes the Unity bone rotation `(x, z, y, w)`. That is the inverse rotation, mirrored. Bones are flat children of the model root with identity bind poses.
- Winding: by signed volume, `.oss` triangles are counter-clockwise seen from outside in game axes, the opposite of `.osm`. After the axis swap (a mirror), `.oss` needs its triangles reversed for Unity and `.osm` doesn't.
- UVs: flip V (`1 - v`) when sampling a DDS loaded as stored (top row first). Earlier notes said to use them as stored; that was never verified and mapped every building and unit texture wrongly.
- Horses and other attachments share the rider's origin and play the same clip names from the rider's `.aaf`. They need no offset (see `actor.md`, `autochildrenproperty`).

## Open questions

- Header word at offset 4 (always 30): rate, or something else?
- Which axis the unit faces and what one model unit means in world scale (the `.actor` or `.prop` may carry a scale).
- Whether the game interpolates between frames at runtime.
- Why `F` is usually clip end + 2.
