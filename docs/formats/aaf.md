# Animation tracks (`data/animations/aaf/*.aaf`)

**Status:** imported (P1). Code: `src/Hussars.Formats/AafReader.cs`.

Text file: the line `AAF`, a clip count, then one clip per line:

```
"walk",1,24,morph
"idle",28,78,morph
```

`name, first frame, last frame, blend mode`. 32 frames = 1 game-second. Lines starting with `//` are commented out, and the count in the header doesn't include them. Imported as `GameData.Animations[<file name>]`.

Not yet imported: the animation **cycles** in `data/animations/acl/*.acl` (`section.begin` / `struct.begin` text). They chain clips into actions and hold the per-frame movement step (`TrackPointMoveStep`), i.e. the real movement speed. They belong with the model work in P2.
