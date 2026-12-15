# Minimap

**Status:** layout, size, primitive symbols, clicks and config are read from the shipped GUI scripts and `minimap.cfg`; terrain/fog rendering, click coordinate mapping and dot visibility under fog are engine-side `[open]` (no link from the engine FOW grid to the minimap code has been found `[exe]`). Unity has a minimap in `LandscapeDemo` and now also in `SkirmishGame`.

## Source

- `data/gui/minimap.cfg` (240x240 element, frustum line style, primitive collection `pl2x2.*`, `pl3x3.*`, `lens.0`, `cross1x1`, `ptborder`, `primitives.bmp` material).
- `data/gui/menu.inc/initminimap.inc` (`InitMinimap`), `eventminimap.inc` (`EventMinimap`), `onmousedown.inc` (LButton/RButton handling), `doprogress.inc` (primitive timeout, alarm), `showhud.inc`, `showunitcontrol.inc` (`cMinimapSizeX = 289`), `doinitialize.inc` (`bShowMiniMap`), `onshortcut.inc` (`interface|minimap` Alt+M), `dodestroy.inc`.
- `data/scripts/lib/misc.script`: `_misc_UnitCreateMiniMapPrimitive`, `_misc_RemoveMiniMapPrimitive` (`_misc_UnitRemoveMiniMapPrimitive`), `_misc_UpdateMiniMapPrimitives`, `_misc_UnitUpdateMiniMapPrimitive`; `scripts/lib/miscext2.script` `_misc_ShowAlarm`, `_misc_DoAlarm` in `misc.script`; `scripts/lib/gui.script` highlight update; `scripts/lib/player.script` `_control_SetPlayer`/selection updates; `scripts/lib/map.script` `_map_ResetMapPlayer` (player colour index).
- `data/hud/hud.mat`: `minimap.background` (tex03, 280x279 at 1768,179), `icons.keycolor.1..` (from `primitives.bmp`), material using `.\\data\\hud\\textures\\primitives.bmp` (64x64, sampled).
- `data/scripts/dmscript.global`: `gc_MaxColorCount = 13`, `gc_hud_icons_keycolor = 'icons.keycolor.'`, `gc_gui_underattackalarminterval = 135`. `data/locale/en/gui.txt`: `minimap.info.time`/`text.minimap.gametime` = "Game time".

## Rules

### Geometry and position

| Constant / routine | Value | Note |
|---|---|---|
| `InitMinimap` `cMinimapSize` | 240 | square minimap, scaled by `scale = _gui_AbsScaleByDPI(elmParent)` `[script]` |
| `cMinimapOffsetX`, `cMinimapOffsetY` | -8, -8 | parent placed at `x = GetViewerWidth - 240*scale - 8`, `y = -8` from the bottom-right corner (align halLeft/valBottom; minimap API) `[script]` |
| `cBorderSize`, `cOffset` | 2, 2 | 2 px border images (`bgleft/bgright/bgtop/bgbottom`) in material `gc_hud_icons_keycolor + (player.color + 1)`, offset -2/+2, i.e. 2 px outside the 240 box (244 outer) `[script]` |
| `cKeyColorSize` | 3 | only used for the `minimap.background` image offsets (`-3-29 = -32`, `-3-28 = -31`) `[script]` |
| engine setup | `SetGUIMiniMapHAlign('halLeft')`, `SetGUIMiniMapVAlign('valBottom')`, `SetGUIMiniMapPosition(viewerW - 240*scale - 8, -8, 0)`, `SetGUIMinimapZoom(1)`, `SetGUIMiniMapLayer(3)` | `[script]` |
| `showunitcontrol.inc` | `cMinimapSizeX = 289` | bottom-left unit panel width is `GetViewerWidth - 289` and height 151, 9 px below edge; the 289 px right-hand column is reserved for the minimap and its margin `[script]` |
| `doinitialize.inc` | `gProfile.bShowMiniMap` | hides minimap and its `minimap` parent element at game init when false `[script]` |

- `minimap.cfg`: `ImageWidth/Height = 240`, `Width/Height = 240`, `VAlign = valBottom`, `HAlign = halLeft`, `Visible = True`, `FrustumVisible = True`. The frustum line style is anti-alias off, white `(1,1,1,1)`, pattern 65535, width 1, inner `Visible = False`; `SetMiniMapFrustumVisible(true)` at init and false on destroy `[script]`.
- `initminimap.inc` creates an image `minimapwnd` using `minimap.background` at offset (-32, -31) (size 0x0 = material size?) and hides its `bg` child; the exact look/role of this background frame relative to the 240 box is `[open]`.
- The commented block in `InitMinimap` (custom minmap texture / `mmwidth` `mmheight` map values) does not execute `[script]`.

### Colours and content

- **Terrain baseline** (textures, fog shading, non-square map fit): rendered by the engine under the minimap element `[open]`. No terrain or fog drawing calls exist in scripts.
- **Player colours:** `_map_ResetMapPlayer` sets `mapplayer.color := player index` (mercenary `gc_MaxColorCount - 1 = 12`); the primitive set has `pl2x2.0..13` and `pl3x3.0..13`. Colours sampled from `primitives.bmp` `[measured]` (bitmap sample):

| Index | RGB | Index | RGB |
|---:|---|---:|---|
| 0 | 206, 8, 7 red | 7 | 255, 80, 140 pink |
| 1 | 31, 101, 203 blue | 8 | 255, 235, 0 yellow |
| 2 | 58, 255, 160 mint | 9 | 0, 153, 167 teal |
| 3 | 146, 61, 216 purple | 10 | 140, 190, 80 olive |
| 4 | 255, 106, 6 orange | 11 | 140, 100, 80 brown |
| 5 | 36, 180, 18 green | 12 | 144, 68, 7 dark orange |
| 6 | 164, 255, 255 cyan | 13 | 16, 16, 16 near-black |

- **Units and buildings:** unit dot `pl2x2.<color>` 3x3 px; building dot `pl3x3.<color>` 4x4 px; selected unit/building `pl2x2.sel` / `pl3x3.sel` 3x3 / 4x4 px, white `(255,255,255)` `[script]`. `_misc_UnitCreateMiniMapPrimitive` attaches a `TXMiniMapPrimitiveBehaviour` keyed `prim`, `GetOrCreatePrimitive = primname`, `Interval = 50`, `AutoDestroy = True`, `UpdateDirection = False`, `UseCustomDir = True`, `CustomDir = (1,0,0)`. `_misc_UnitUpdateMiniMapPrimitive` creates/updates the primitive only if `GetGameObjectVisibleByHandle(goHnd)` is true, otherwise removes it; `_misc_UpdateMiniMapPrimitives(bSkipUnits)` sweeps all non-dead player objects (buildings only when `bSkipUnits`) and adds them to `gGuiUpdateHighlights`; `gui.script` calls the update per highlighted object with `bPicked` (selected = white `.sel`). This path calls `GetGameObjectVisibleByHandle`, not `GetFOWLOSData`; no FOW-grid link to minimap code was found in the engine analysis `[exe]`, so enemy dots remain script-visibility based here while whether the engine hides them under fog is `[open]`.
- **Geology:** when the interface player has `bgeology` (geology upgrade), `_misc_UpdateMiniMapPrimitives` stamps a `cross1x1` (4x4, black) primitive at every env object tagged `gc_properties_stringtag_mines`, once per call; the upgrade handler calls it with `bSkipUnits = True` `[script]`.
- **Peace mode:** while `gbool_peacemode`, primitive `ptborder` (4x4, grey ~86,86,86) is placed at each `misc` object with property `ptborder` (peace boundary markers) `[script]`.
- **Alarm marker:** `_misc_ShowAlarm(px, pz)` creates `lens.0` (40x40, UV 0.5..1 of `primitives.bmp`) at `(round(px), round(pz))`, tag `floor(GetCurrentTime)`, `SetGUIMiniMapPrimitiveBlink(prim, 0.2, floor(10/0.2)*10)`, visible. `doprogress.inc` hides it after `cVisibleTime = 10` s. `_misc_DoAlarm` sets it (via `gbool_gui_doalarm`/`gfloat_gui_alarmx/z`) on attack/attacked/capture/captured events when the affected friendly/own object is not in the camera frustum and `gPlayer[interface].lastattacktime = 0`; then sets `lastattacktime = GetCurrentTime + gc_gui_underattackalarminterval` (135 s) `[script]`.
- **Camera footprint:** the white 1 px quadrilateral/trapezoid showing the current view, configured by `FrustumLineStyle`/`FrustumVisible` and enabled with `SetMiniMapFrustumVisible(true)` `[script]`; its projection math is engine-side `[open]`.

### Interaction

- `InitMinimap` registers `SetGUIEventStateOnPressMiniMap('EventMinimap')` (`menu.cfg` `StateOnPressMiniMap` is blank by default) `[script]`.
- `EventMinimap` reads `Press` (`d` down, `r` repeat, `u` up), `Key` and integer `X`, `Y` supplied by the engine `[script]`. `X,Y` are used directly as map/world coordinates for camera target and orders; exact mapping from minimap pixels to world (rounding, non-square maps, DPI, offset) is `[open]`.
  - LButton down: `Tag = 10`, `gfloat_gui_movecamerax/z := x,y`, executes `OnMouseDown` with `Name = LButton`.
  - LButton repeat: `Tag = 20`, executes `OnMouseDown` LButton.
  - LButton up: `Tag = 30`, executes `OnMouseDown` LButton.
  - RButton up: executes `OnMouseDown` with `Name = RButton`, then `RButtonUp`, then `GameManagerCancelBrush`. RButton down/repeat are commented out `[script]`.
- **Left click / drag = move camera** (`onmousedown.inc` LButton): when `GetGUIMinimapUnderMouse`:
  - double-click: `_control_MoveCameraToPosition(x, y, 0, False)` jumps the camera target (`time = 0`, no smoothing) `[script]`.
  - single click / drag: `SetCameraElasticTargetObject(0)`, `_control_GetMoveCameraToPositionOffset(x, y, newx, newy)`, `SetMainCameraRotateToTargetDir(false)`, `SetMainCameraMoveToTargetXZ(newx, newy)`. The offset helper reads `data/cameras/camera.cfg` (`RestrictInfo`, `FreeRotationInfo`) and shifts the target forward/back along the current view angle by height (`ArcTan(angleZ)*height` plus dx) so the point under the cursor is not hidden by the bottom HUD `[script]`.
  - left click on minimap does not select/deselect units; `_control_GetUnitUnderCursor` and `_control_PrepareUnitUnderCursorList` exit immediately when `GetGUIMinimapUnderMouse` `[script]`.
- **Right click = order at minimap point:** `EventMinimap` on RButton up runs RButton/RButtonUp. In `onmousedown.inc`:
  - RButton path computes the target from `GetGUIMinimapUnderMouse ? (GetIntValueByName('X'), GetIntValueByName('Y')) : GetCurrentMouseWorldCoord` (`gfloat_gui_movearrowx/z`); the selection target check `_control_GetUnitUnderCursor` returns 0 over the minimap, so it resolves as a ground move/attack-move/patrol/guard order at that point; with stretch-brush/formation mode it uses the minimap point as the group target geometry `[script]`.
  - RButtonUp with minimap under mouse uses `res := 1` for `SLogicFrmRotateGetStretchResult` and corners/formations/orders use `X,Y` as the target point `[script]`.
  - No scripted "minimap attack marker" or ping message exists; the only order feedback is the normal move arrow / attack order.
- **Visibility toggles:** Alt+M (`onshortcut.inc` `'minimap'` → `_misc_SetMinimapVisible(not GetGUIMiniMapVisible)`) toggles minimap and the `minimap` parent element; `bShowMiniMap` profile hides it; menus, query window, editor placement and end-game screens hide/show it via `_misc_SetMinimapVisible` / `SetGUIMiniMapVisible`; on destroy `GUIMiniMapPrimitivesClear`, `SetGUIMiniMapUseCustomMaterial(false)`, `SetGUIMiniMapVisible(false)`, `SetMiniMapFrustumVisible(false)` `[script]`.
- No minimap buttons are defined inside `minimap.cfg`; there are no other scripted overlays besides the primitives above `[script]`.

### Config file fields (minimap.cfg relevant keys)

| Key | Value | Meaning |
|---|---|---|
| `section.begin` root | `ImageWidth = 240`, `ImageHeight = 240` | element image size `[script]` |
| | `Width = 240`, `Height = 240`, `Visible = True` | displayed size and default visibility |
| | `VAlign = valBottom`, `HAlign = halLeft` | anchors; exact placement overridden by `SetGUIMiniMapPosition` |
| | `Position : struct { X=0, Y=0, Z=0, W=1 }` | default transform |
| `FrustumVisible` | `True` | camera view trapezoid shown |
| `FrustumLineStyle` | `AntiAliased=False`, `LineColor=(1,1,1,1)`, `LinePattern=65535`, `LineWidth=1`, `Visible=False` | white 1 px non-antialiased frustum line; inner Visible false while `FrustumVisible` is true |
| `PrimitiveCollection.Items` | 1 `lens.0` 40x40 (LeftTop 0.5,0.5 → RightBottom 1,1); 14 `pl2x2.*` 3x3; `pl2x2.sel` 3x3; 14 `pl3x3.*` 4x4; `pl3x3.sel` 4x4; `cross1x1` 4x4; `ptborder` 4x4 | primitive atlas rectangles; coordinates are UV fractions of `primitives.bmp` (64x64). `.0-.7` and `.sel` have `NoZoom=True`/`CriticalScale=1`; `.8-.13` have `NoZoom=False`, `CriticalScale=0` (meaning of these flags `[open]`) |
| `PrimitiveCollection.Material` | `BlendingMode=bmTransparency`, `FaceCulling=fcNoCull`, `moIgnoreFog=True`, `moNoLighting=True` | unlit transparent primitives, unaffected by fog |
| | `image = .\\data\\hud\\textures\\primitives.bmp`, `imagealpha=tiaDefault`, `magfilter=maNearest`, `minfilter=miNearestMipmapNearest`, `mappingmode=tmmUser` | shared 64x64 primitive sheet |

`menu.cfg`: `StateOnPressMiniMap` is empty; the event handler is installed at runtime by `InitMinimap`; `ProgressInterval = 10`, `StateProgressGUI = DoProgress` `[script]`.

## Measured checks

- None against the original game yet; no minimap screenshot comparison and no automated minimap test in the repo.
- Atlas colours above are direct pixel samples of `data/hud/textures/primitives.bmp` (64x64) `[measured]`; the original's rendered minimap look (terrain/fog/scale, border, frame art, alarm lens) has not been measured.

## Open questions

- `[open]` **m_mapping:** exact `EventMinimap` `X,Y` coordinates (world units vs map pixels, range, rounding for non-square maps, DPI/resolution scaling, the 8 px offset and 2 px border) and whether right/bottom edge clamps to map bounds.
- `[open]` **m_render:** how the engine draws the terrain minimap (downsample, lighting, winter/season, water), whether non-square maps letterbox, crop or stretch into the 240 square, and the minimap update rate.
- `[open]` **m_fog:** how the engine shades the minimap terrain with fog (the FOW grid has a separate clear/fog fade grid with no explored state `[exe]`, but no link from that grid to minimap rendering was found) and whether enemy units/buildings are omitted from minimap dots under fog beyond the script's `GetGameObjectVisibleByHandle` gate.
- `[open]` **m_frame_art:** exact role/appearance of `minimap.background` (tex03 280x279 at -32,-31, `bg` child hidden), the 2 px player-colour border, and whether the border colour follows player index 0..12 exactly.
- `[open]` **m_primitive_flags:** meaning of `NoZoom`/`CriticalScale` for `pl2x2.8..13` (whether those colours are scaled or drawn differently at zoom), and `Interval=50` units for primitive behaviour updates.
- `[open]` **m_right_click:** verify that right-clicking an enemy dot on the minimap issues only a move/attack-move order (cursor unit lookup returns 0 over minimap) rather than targeting that enemy; verify stretch-brush/formation targeting from minimap.
- `[open]` **m_alarm:** look of `lens.0` (40x40 blink 0.2 s, 10 s lifetime), whether alarm triggers per attack/underattack/capture and the exact 135 s cooldown semantics (`lastattacktime` is set to current + 135 and tested against 0).
- `[open]` **m_time_text:** original game-time text position/format near the minimap (`gui|text.minimap.gametime` exists in locale; `gui|minimap.info.time` is used in editor/advisor info; HUD script reference not found).
- `[open]` **m_toggle:** minimap button/icon layout, Alt+M behaviour and whether hiding removes the reserved 289 px panel area or leaves it blank.

## Implementation impact

Read: `unity/Assets/Hussars/Scripts/Rendering/Minimap.cs`, `FogOfWar.cs`, `Hud.cs`, `LandscapeDemo.cs`, `UnitSelection.cs`, `Game/SkirmishGame.cs`, `Game/SkirmishInput.cs`.

| Area | Exists | Missing / differs from original |
|---|---|---|
| `Minimap.cs` geometry | `ScreenRect = (Screen.width - 10 - 220, 10, 220, 220)` px bottom-right, fixed 220 px, no DPI scale | original 240 px at 8 px margins with 2 px player-colour border (outer 244), 289 px reserved panel column; ours has 10 px margin, 1 px white frame and no border colour |
| rendering | 256x256 RenderTexture from an orthographic top-down camera at y=300, size `max(width,height)/2`, black clear, rendered manually every 0.25 s; `OnGUI` draws the texture stretched to 220x220 | original 240 zoom 1, likely native/resolution based; no `minimap.background` art, no `minimap.cfg` loading |
| camera footprint | four `Camera.main` viewport corners raycast onto plane y=0, clamped to rect, drawn as 1.5 px white lines | original 1 px non-anti-aliased white frustum from engine config; ours is a reasonable approximation but not measured |
| unit/building dots | `Units` list of `Vector3`; 2x2 green `(0.3,1,0.3)` green squares; only player0 units are added in `LandscapeDemo` | original 3x3 unit / 4x4 building dots in player colours from `primitives.bmp`, selected white `.sel`, geology crosses, peace border, alarm lens, 2-sel/3-sel sizing; no buildings or selection state |
| input | LMB down inside rect starts drag, LMB held moves RTS camera target via `ToWorld`/clamped model; `UnitSelection` ignores clicks inside `Minimap.Contains` | original smooth camera move with height compensation (`_control_GetMoveCameraToPositionOffset`), double-click instant centring, RMB order at minimap point, Alt+M toggle, hover/click suppression on other HUD elements |
| fog integration | minimap uses the main world camera, so terrain shader fog (`FogOfWar`) is visible in the render; skirmish builds the human player's `FogGrid` strength/fade from live built units/buildings (`VisionRadius = 20 + 4 * vision`) and filters enemy dots and enemy visuals with `FogOfWar.IsVisibleAt` (committed strength > 0); `LandscapeDemo` still uses one global grid with placeholder radii 18/28 | script minimap dots only see `GetGameObjectVisibleByHandle` and no engine FOW-to-minimap link was found `[exe]`; per-player/team fog, AI fog and engine-exact minimap fog shading are missing; the visible-only enemy dot rule is the port's choice, not verified engine behaviour |
| where attached | `LandscapeDemo.Start` adds `Minimap` to the RTS camera and calls `Init(map.Width, map.Height)`; `SkirmishGame.Start` adds `Minimap` to `_rig` with `Init(map.Width, map.Height)` and sets `FrameColor` from the human player colour; `Hud` reads `Minimap.ScreenRect` for the "Game time mm:ss" label above the minimap | `SkirmishInput.DrawPanel` reserves `Screen.width - 289` for the unit panel, but bottom-right clicks are not yet routed to a minimap and the original 240 px/8 px/2 px border/289 px layout and selection/markers are not implemented |

To match: feed live sim units/buildings with player colours and selection, use 240 px bottom-right layout with 8 px margin/2 px player border and the 289 px panel reservation, add state colors/atlas or flat equivalents (unit 3 px, building 4 px, selection white), route LMB drag/double-click camera moves and RMB orders through `SkirmishInput` with platform-correct minimap world coordinates, keep dots aligned with whichever minimap-fog rule is measured, and add alarm/geology/peace markers if those layers are in scope.
