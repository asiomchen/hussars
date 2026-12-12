# RTS camera (P3)

Code: `unity/Assets/Hussars/Scripts/Camera/`. The maths lives in `RtsCameraModel` (no Unity types). `RtsCameraController` reads the devices and moves the transform. Put the controller on the Camera object.

## How the camera works

The camera orbits a focus point on the ground. Input moves *target* values (focus x/z, yaw, log distance); each frame the current values ease towards them by `1 - exp(-rate * dt)`, so the feel does not depend on frame rate. Zoom is exponential (each pinch step changes the distance by the same percentage). Pitch follows the zoom: `pitch = lerp(PitchNear, PitchFar, t^PitchPower)`, t = 0 at the closest distance and 1 at the farthest, so close is flat (22 degrees) and far is steep (55). The focus is clamped to a rectangle (`MinX/MinZ/MaxX/MaxZ`; terrain will replace it). Pan by drag converts pixels to ground distance at the focus point, so the map follows the fingers.

## Controls

| Action | Trackpad | Mouse + keyboard |
|---|---|---|
| Pan | two-finger scroll | WASD / arrows (Shift = faster), middle-drag, screen edge (Tab toggles, off by default) |
| Zoom | pinch (spread = in) | wheel; Cmd or Ctrl + two-finger scroll |
| Rotate | two-finger rotate | Q / E, Option + left-drag |

Scroll direction follows the macOS "natural scrolling" setting.

## How gestures reach the game

- Unity's macOS player implements `scrollWheel:` but has no handler for `magnifyWithEvent:` or `rotateWithEvent:` (checked in the 6000.7 player binary). Legacy `Input` therefore gives only `mouseScrollDelta`, and cannot tell a notched wheel from a trackpad. The project uses the legacy input handler (`activeInputHandler: 0`). I did not install the Input System package: it reads the same native player events, so it would not add pinch or rotate (not tested).
- So a small native plugin is needed: `tools/native/HussarsGestures.m`, built with `bash tools/build_native_mac.sh` into `unity/Assets/Plugins/Hussars/macOS/` (git-ignored, like the engine DLLs; `tools/camera_demo.sh` builds it too). It installs a local `NSEvent` monitor for magnify, rotate and scroll events, passes every event on unchanged, and sums what arrived since the last poll. `TrackpadGestures` (C#) polls it once per frame. Unity includes the dylib in the player (checked: `Contents/PlugIns`).
- Without the dylib (or off macOS) pinch and rotate are off, and scroll is treated as a mouse wheel (zoom). A warning is logged.
- Limits: the monitor sees every window of the app, so in the editor, gestures over other panels also reach the Game view's camera while it plays. The macOS trackpad "zoom" and "rotate" settings must be on in System Settings.
- Not tested with a real trackpad here: the plugin was tested by feeding synthetic magnify and scroll `NSEvent`s through `-[NSApplication sendEvent:]`. Signs and gains (`PinchGain`, `RotateGain`, `PreciseZoomPerPoint`) may need tuning by hand.

## Game data used (`data/cameras/camera.cfg`)

Read at runtime from the install (never copied into the repo) by `RtsCameraConfig`. Struct text; the file is one anonymous section, so keys are dotted paths. Anything missing keeps our default.

| Key | Use |
|---|---|
| `RestrictInfo.SphereHeightMin` / `RestrictInfo.SphereHeight` | closest / farthest camera distance (20 / 58; the same as our defaults). My reading of the names; the unit is assumed to be our world unit |
| `FreeRotationInfo.MinHeightMinAngle` / `MaxHeightMinAngle` | pitch (absolute value) at closest / farthest. The shipped file sets both to -32, so a flat value is ignored and our 22 to 55 curve is used; a file with different values switches the curve to them |
| `ElasticInfo.MoveVelocity` | key pan speed, as a ratio to the shipped 0.125 |
| `ElasticInfo.RotationVelocity` | key rotate speed, as a ratio to the shipped 0.05 |

Not used: `MinFocalLength`/`MaxFocalLength` (400; the unit is unknown, so the vertical FOV stays at our 35 degrees), the DOF and fog keys, and `default.cameras` (its `Camera0` only holds a start position in the original map space; its position vector implies the same 32 degree pitch).

## Test bench

- Editor: menu `Hussars > Camera demo scene (P3)` saves `Assets/Hussars/Scenes/CameraDemo.unity` (ground, cubes, camera rig). Press Play.
- Headless: `bash tools/camera_demo.sh [dir]` runs scripted input (scroll pan, pinch in and out, rotate, keys into the map edge), checks the maths (frame-rate independence, yaw, zoom limits, pitch curve, bounds) and writes PNGs. There is no EditMode test assembly yet, so the checks live in `Editor/CameraDemo.cs`.

## Not done yet

Zoom towards the cursor, terrain height under the focus, camera-follow and jump-to-location, settings UI for the toggles and gains.
