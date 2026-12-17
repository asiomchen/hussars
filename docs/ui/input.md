# Input and selection model

**Status:** read from the shipped GUI and library scripts (`data/game/var/hotkeys.cfg`, `data/gui/menu.inc/*.inc`, `data/gui/common.inc/onmousewheel.inc`, `data/scripts/lib/player.script`, `control.script`, `unit.script`, constants in `data/scripts/dmscript.global`). Nothing here has been timed or compared against the running game; the only repo checks are the camera scripted tests and the skirmish command tests noted at the end. Script paths below are relative to the Cossacks 3 `data` directory. All numbers are the scripts' constants, not measurements.

## Source

- `game/var/hotkeys.cfg` — default action-to-key table; `gui/menu.inc/registershortcuts.inc` — the hard-coded shortcuts and the loader that turns `hotkeys.cfg` into `OnShortcut` entries; `gui/menu.inc/onshortcut.inc`, `onshortcut1.inc` — handlers.
- `gui/menu.inc/hotkeysettings.inc` — rebinding rules (forbidden keys/combos, duplicate check per action class); no action semantics.
- `gui/menu.inc/onmousedown.inc` (mouse buttons, selection, right-click order resolution), `onmousemove.inc` (drag start, live selection), `onmouseenter/leave.inc`, `dombtncameracontrol.inc` (middle-drag), `oncamera.inc` + `cameracontrol.inc` (edge scroll), `doupdatecursor.inc` (cursor), `doupdateselection.inc`, `showrallypoints.inc`.
- `gui/common.inc/onmousewheel.inc` (wheel zoom), `onmousehook.inc` (interface sounds).
- `gui/menu.inc/eventunitcontrol.inc`, `showunitcontrol.inc` (panel button tags and their names).
- `scripts/lib/control.script` (cursor picking, move arrow, selection helpers, camera to position, game-speed modes), `scripts/lib/player.script` (order procedures), `scripts/lib/unit.script` (single-unit orders).

## Rules

### Default key bindings

`registershortcuts.inc` lines 187-221: if no user file exists at `GetAppSaveDirectoryPath + gc_filepath_hotkeys_relative`, `hotkeys.cfg` is loaded; every entry becomes `RegisterGUIShortcutIgnoreShift(False, action, key, 'Shift+Ctrl+Alt', presstype, 'OnShortcut', -1)` with `spiRepeat` when `Repeat = True`, `spiUp` when `Up = True`, else `spiDown`; `AlternativeKey` becomes `action|alt`; empty `Key` is registered as `nohotkeyN` (`spiUp`, tag -1, never fires). Level 1 `build|...` entries only act when `bProcess`, `gInterface.control.bshowproduce` and a building is under the unit panel; `%nat%` expands to the controlled building's country code, `%com%` to the common building code (`eur`, with per-nation exceptions, `_country_GetUnitSIDBySIDMask` in `country.script`). [script]

| Action | Key | Action id / source |
|---|---|---|
| Town centre | C | `build\|%nat%cen` (`hotkeys.cfg` 4-6) |
| House | H | `build\|%nat%hou` (8-10) |
| `%nat%bla` | L | `build\|%nat%bla` (12-14) |
| Barracks (`%nat%bar`) | B | `build\|%nat%bar` (16-18) |
| Academy | E | `build\|%nat%aca` (20-22) |
| Stable | S | `build\|%nat%sta` (24-26) |
| Artillery depot | R | `build\|%nat%art` (28-30) |
| Diplomatic centre | D | `build\|%nat%dip` (32-34) |
| `%nat%ba2` | K | `build\|%nat%ba2` (36-38) |
| Temple | J | `build\|%nat%tem` (40-42) |
| Mill | I | `build\|%com%mil` (44-46) |
| Storehouse | O | `build\|%com%sto` (48-50) |
| Market | M | `build\|%com%mar` (52-54) |
| Gold / iron / coal mine | N (shared) | `build\|%com%gol`, `%com%iro`, `%com%coa` (56-66; rebinding one rebinds all three, `hotkeysettings.inc` 271-275) |
| Port | P | `build\|%com%por` (68-70) |
| Tower | T | `build\|%com%tow` (72-74) |
| Stone / wooden wall | (none) | `build\|%com%swa`, `%com%wwa` (76-82) |
| Attack mode | A | `unit\|attack` (84-86) |
| Stand ground (hold position) | S | `unit\|standground` (88-90) |
| Free order (cancel hold) | C | `unit\|nostandground` (92-94) |
| Guard / cancel guard | G | `unit\|guard`, `unit\|cancelguard` (104-110) |
| Enable / disable attack | E / D | `unit\|enableattack`, `unit\|disableattack` (112-118) |
| Artillery attack point | R | `unit\|attackpoint` (120-122) |
| Line / column / square | J / K / L | `squad\|rank`, `squad\|column`, `squad\|square` (124-134) |
| Fill squad | F | `squad\|fill` (96-98) |
| Disband squad | (none) | `squad\|disband` (100-102) |
| Stop | Ctrl+S | `unit\|stop` (136-138) |
| Unload all | U | `unit\|unloadall` (140-142) |
| Toggle minimap | Alt+M | `interface\|minimap` (144-147) |
| View collision | Q | `interface\|viewcollision` (148-151) |
| Select all military | Ctrl+Alt+A, alt Ctrl+Shift+A | `select\|militaryunits` (153-157) |
| Select all units | Ctrl+A | `select\|allunits` (159-162) |
| Select all ships | Ctrl+Q | `select\|allships` (164-167) |
| Select all buildings | Ctrl+B | `select\|allbuildings` (169-172) |
| Idle peasants | Ctrl+P, alt `` ` `` | `select\|idlepeasants` (174-177) |
| All peasants | Ctrl+`` ` `` | `select\|allpeasants` (179-182) |
| Idle mines | Ctrl+M | `select\|idlemines` (184-186) |
| Same type: select / add / all / add all | Z / Shift+Z / Ctrl+Z / Ctrl+Shift+Z | `select\|unitsofsametype`, `addunitsofsametype`, `allunitsofsametype`, `addallunitsofsametype` (188-206) |
| Main-menu events | C, R, S, E, L, X, M (`Up = True`) | `event\|eventmainmenu\|...` (208-242); not gameplay |

Hard-coded in `registershortcuts.inc` / `onshortcut.inc` / `onshortcut1.inc`: [script]

| Action | Key | Handler |
|---|---|---|
| Pan camera | Left, Right, Up, Down (`spiRepeat`, `OnCamera`) | `oncamera.inc`; `OnMouseMove` `OnMouseEnter/Leave` toggle the edge layers |
| Centre on selection | Space down (`SpaceD`) | `_control_MoveCameraToSelectedUnits` (`onshortcut.inc` 837-847); Space up is registered but does nothing |
| Pause on/off | Pause, Ctrl+Shift+P | `OnShortcut` 951-990 (`WritePause`); online: 1 pause per 120 s, 4 per window (`gc_pause_timelimit = 120`, `gc_pause_countlimit = 4`, `dmscript.global` 1662-1663) |
| Resume / cancel | Escape | `OnShortcut` 865-883: if paused, unpause; always clears attack/attackpoint/guard modes, cancels building placement |
| Game speed | `-` / numpad `-` slower, `=` / numpad `+` faster | 1040-1075: `gProfile.igamespeed` 0..2 (`gc_settings_gamespeed_count = 3`), factors 7, 10, 14 (`dmscript.global` 1025-1029); from paused `-` stays paused at step 0, `+` unpauses |
| Camera distance | PgUp / PgDn (`spiRepeat`) | 1088-1105: `GetCameraElasticDistance ± 5` (±0.25 in screenshot camera) |
| FOV | Ctrl+PgUp / Ctrl+PgDn | 1076-1087: `focal = 400 + 5 × screenshotcamerafov`, screen-camera only |
| Home / attach | Home, Ctrl+Home | 991-1009: `_control_MoveCameraToPosition(player start, 1500 ms)`; Ctrl: instant and `bSetMaxHeight` (`control.script` 618-665) |
| Attach camera | C | registered at `registershortcuts.inc` 63, but the `'C'` block in `onshortcut.inc` 1250-1327 is commented out: no effect in game mode [script] |
| Kill selected own objects | Del, Ctrl+Del | `onshortcut.inc` 1106-1139: picks own objects that are buildings or carry `gc_statetag_essential_none`, runs player `WriteDeath` |
| In-game menu | F10 | 904-926: clears modes, cancels placement, toggles `EventMenu` |
| Quick save / chat / screenshots | F5 / Return, Ctrl+Return / PrintScreen, Alt+PrintScreen, Ctrl+Alt+P | 848-855, 884-895, 896-897; `CreateSnapShot(True)` switches to the screenshot camera |
| Control groups | 1..9, 0; Ctrl+N; Shift+N | `onshortcut.inc` 668-806 (see Control groups) |
| Spectator player switch | numpad 0-9, `*`, Alt+N, Shift+Alt+N | 1140-1173; only spectator/cheat/editor/replay, not groups |
| Cheat / editor keys | Ctrl+Shift+`` ` ``, Ctrl+W, Ctrl+F, Ctrl+Shift+M, F11, F6-F8, dev F2-F4/F9 | 64-71 `onshortcut1.inc`, 1175-1197, 127, 927-946; skipped here |

Conflicts: S, C, L, E, D, R, J, K each name a build action and a unit/squad action; the build handler only runs with a producing building under the panel, the unit/squad handlers only when `gInterface.buttons.*` flags are set (which `showunitcontrol.inc` sets from the current selection), so the selection decides which one fires. Ctrl is never a general modifier on shortcuts; it is part of specific key names.

### Mouse state machine

**Hover / picking.** `_control_GetUnitUnderCursor(bMyPlayerOnly)` (`control.script` 156-274) ray-casts the mouse ray, filters playable, visible, collision-detection objects whose AABB the ray crosses, and scores each as `relativeDst = (1 + dist) / prio`; lowest wins (`prio` is 0.5 for a plain unit, `gc_gui_cursorprio_*` in `dmscript.global` 227-233): my object 1, wood 2, food 3 (only a ripe field, `TRes.brised`), stone 4, go-inside 5, unfinished own building that the selected units can build 6, enemy that the selection can attack 7. Resources only count on land (collision tag 0). The winner is dropped if fog of war hides it. `bMyPlayerOnly = True` is used for left-click selection, `False` for the cursor and right-click targets. [script]

**Left button down** (`onmousedown.inc` `'LButton'` 110-363):
1. If attack mode is active it is turned off first (111-115).
2. Minimap click: move camera to the clicked map point, double-click jumps with `_control_MoveCameraToPosition` (116-142).
3. If a building dummy is being placed (`gint_gui_pickedbldhnd <> 0`): validate with `_misc_CanPlaceBuilding`, then `_player_ConstructBuildingList(myPlHnd, cid, sid, px, pz, gSelectedObjects, not Shift, True)`. Peasants in the selection build it. Without Shift the dummy is cleared (Shift keeps placing, paying again next click); mines snap to the nearest resource within `gc_gameplay_findminepositionradius = 1.5`; regular buildings snap to half-tile grid `floor(p*2)/2 + 0.25` (147-267, 243-247). Only with attackpoint/patrol/guard/editor mode inactive (144-145).
4. Otherwise `goHnd = _control_GetUnitUnderCursor(True)` (280):
   - **Double-click or Ctrl+click on an object**: `_misc_SelectAllUnitsOfType(cid, id, True, False, Shift, squadSel)` — selects every unit of that type on the map (officer/drummer resolve to their squad's soldier type, `_unit_GetUnitForSelectionByType`); Shift adds (281-293).
   - **Single click on an object**: no Shift → replace the selection with it (`_misc_SetUnitsToSelection`); Shift → add it if not already selected (squad members count as selected; the Ctrl-remove branch at 324-341 is unreachable because Ctrl was caught above) (296-345).
   - **Click on empty ground**: no Shift/Ctrl → `_control_DeselectAllUnits`, clears attack mode; Shift/Ctrl alone keeps the selection (346-357). `DoUpdateSelection` refreshes highlights and the panel.
   - Alt is not read in this handler (Unity reserves Alt for camera orbit in our port).
5. Clicking GUI elements never reaches `OnMouseDown`; panel buttons fire their own `EventUnitControl`.

**Left button drag** (`onmousemove.inc` 63-170): with LButton held and not placing a building, the first sample records the world point `(x, z)`; when the world point moves more than `epsilon` from it (0.005 tiles, 0.25 tiles while attackpoint or guard mode is active), `GameManagerBeginSelection` + `GameManagerStartSelection('spmAdd')` with Shift, else `'spmRunTime'` (adds own units under the box while dragging; the Ctrl `'spmRemove'` branch is commented out). Selection box drawing, hit test and the live pick happen in the engine's GameManager; the script never draws the rectangle. `doupdateselection.inc` only queues highlights. [script; engine internals open]

**Left button up** (`onmousedown.inc` `'LButtonUp'` 364-444): ends the selection flag. If it was a drag, `GameManagerCancelSelection` ends the live selection and clears attack, guard, attackpoint and patrol modes. Otherwise, in mode order: guard mode → `_player_OrderUnitsToGuard(plHnd, gSelectedObjects, trgHnd, not Shift)` if a non-enemy unit is under the cursor, then mode off; patrol mode → `_todo_order_OrderSelectedUnitsToPatrol(x, z, not Shift)`, mode off; attack-point mode → `_player_OrderUnitsToAttackPoint` on the selected objects and again on every selected squad's members, mode off. Double clicks (the second up) skip this block.

**Right button** (`'RButton'` / `'RButtonUp'`, 445-901). Right-click is a press-drag-release "stretch brush", not an on-click order:
- Down in guard, patrol or attackpoint mode: cancel that mode with the cancel sound and do nothing else (446-453).
- Down otherwise (with a movable selection, `_unit_SelectedUnitsCanMove`): `_player_CreateGroupsFromSelected` builds the `gc_group_selected` group (when the selection mixes buildings and units, buildings are dropped from the group), `GroupSetPickedByHandle` per group/squad marks them picked, `SLogicFrmRotateSetStaticDir(Ctrl)` and `GameManagerStartBrush` start the engine's formation preview. Land brush settings: `SLogicFrmRotateSetMaxWidth(40)`, `MaxGroupsDist(20)`, `MaxGroupsAngle(20)`, shift 1, row shift 1, `FindFreePosition`; a water selection swaps in water collision and tighter settings. The cursor world point is saved as `gfloat_gui_movearrowx/z`. While dragging, the brush shows the formation footprint; Ctrl keeps the formation's facing fixed (static direction) (474-635).
- Up with the building dummy picked: cancels placement (`_misc_GUICancelBuilding`) (641-647).
- Up during the brush (`GameManagerIsBrushMode`), target resolution with `goHnd = _control_GetUnitUnderCursor(False)` (650-876):
  1. Enemy object and the selection can attack → `_player_OrderUnitsToAttack(plInd, goHnd, gSelectedObjects, gSelectedSquads, not Shift, True)`; `move := false` in Down, so the move is skipped.
  2. Peasant selected and the object is a resource on land → food only if ripe, wood, stone → `_todo_order_OrderSelectedUnitsToGainResource(goHnd, not Shift)`: clear orders (unless Shift) and `_unit_OrderGainResource` on each selected object that accepts it, with `gc_obj_order_type_gainres`.
  3. Own building, peasants selected, `_unit_UnitsCanBuild` and (unbuilt or damaged) → `_player_OrderUnitsToBuild(gSelectedObjects, goHnd, not Shift, bRepair = bbuilt, True)`: assigns builder points round the building, nearest peasants with fewest build orders first, max 30 builders (`gc_MaxBuilderCount`), `gc_BuilderDist = 1.0`.
  4. Own object the selection can go inside (mine with free `peasantabsorber`, transport with free `transport`) → `_player_OrderUnitsToGoInside`, capacity-checked.
  5. Otherwise the brush itself issues `_player_SetGroupPosition(myPlHnd, grHnd, sqInd, realX, realY, clickX, clickY, dirX, dirZ, bAddOrder = Shift, ..., mode)` for each picked group; `mode = gc_obj_order_move_mode_attack` (1) while attack mode is on, else `gc_obj_order_move_mode_default` (0). `not Shift` clears attack mode unless Ctrl is held (863-871: Ctrl keeps attack mode armed for the next order). The order respects the collision grid (`GetGroupUncollidedPositionByHandle`).
  6. After a plain move without Shift, `_control_CreateMoveArrow(x, z)` spawns the `movearrow` misc object at the target (869; `control.script` 411-418). No move arrow for Shift-added orders or Ctrl-held moves.
- Up with no brush and no target order: if the *first* selected object is a building, `SelectedUnitsSetRallyPoint(x, z)` calls `_unit_SetRallyPoint(goHnd, x, z, True, True)` for every selected object that has `bcansetrally` (8-18, 887-896; markers drawn by `showrallypoints.inc`).
- Mixed unit + building selection: the building is not movable, `_player_CreateGroupsFromSelected` drops it from the group when units exist, so the right-click is a unit move; with only buildings selected there is no brush and the right-click sets rally points. Target orders (1-4) pass the whole `gSelectedObjects` list to the order procedure, which filters by ability.
- Shift on orders is "add order" (`bAddOrder` / `not Shift` as clear-orders); Ctrl is static direction (and keeps attack mode); Alt is not used.

**Middle button** (`onmousemove.inc` 63-64, `dombtncameracontrol.inc`): while MButton is held, each mouse move pans the saved camera target and position by `deltaX = (prevX - curX)/60 × (0.5 + middlemousescrollspeed)`, `deltaY = (prevY - curY)/45 × (0.5 + middlemousescrollspeed)`, clamped horizontally to the elastic restrict rectangle. Selection drag is suspended while MButton is held (`onmousemove.inc` 5). Middle click/down/up alone do nothing (`onmousedown.inc` 106-109).

**Panel and icons** (`eventunitcontrol.inc` 374-383, 513-568; `showunitcontrol.inc` 1195-1200, 1475-1525): every control button is created as `_btn_<hotkey action>` (for example `_btn_unit|standground`, `_btn_unit|attack`, `_btn_squad|fill`); a click replaces the `_btn_` prefix and calls `EmulateGUIShortcut(action)`, so the panel button is exactly the hotkey and the `gInterface.buttons.*` flag gates both. Building list icons carry `build` targets; production icons run `_unit_ProduceUnit` with amount from modifiers: Shift 5, Ctrl+Shift `infinite × 5`, Ctrl+Alt 100, Ctrl alone infinite (`gc_obj_order_produce_infinite = -1`) when `binfiniteonleftclick` is off, else 1; right-click cancels production. Market/gate/unload/squad-formation buttons have their own tags. Hover highlights and button click sounds come from `onmousehook.inc` (only for TXButton/TXComboBox with a non-blank material).

**Cursor** (`doupdatecursor.inc`, never over a GUI element): `crDefault`; `crConstruct` while placing or over an own unfinished/damaged buildable building with peasants selected; `crAttack` in attack mode (if selection can move) or over an attackable enemy; `crSetRallyPoint`; `crArtillery` in attack-point mode (the later `crAttackPoint` branch is dead); `crGuard`/`crNotGuard` in guard mode over a non-enemy unit / anything else; `crPatrol`; `crCaptureAttack`/`crCapture` over an enemy gun that `_unit_IsUnitsCanCapture` + `_unit_TestCapture` accept; `crGainFood`/`crGainWood`/`crGainStone` over a land resource with a peasant selected; `crGoInside` over an own absorber. Camera edge layers use `crScrollLeft/Right/Top/Bottom/LeftTop/RightTop/LeftBottom/RightBottom` (`cameracontrol.inc`).

### Order modes and shortcuts

| Mode / action | Enter | Cursor | Effect | Off |
|---|---|---|---|---|
| Attack-move | A, or panel `unit\|attack` (`onshortcut.inc` 309-312) | `crAttack` | next move brush uses `gc_obj_order_move_mode_attack`; the panel icon lights while `gbool_gui_goinattackmode` | LMB down, drag end, RMB up unless Shift or Ctrl; never if selection cannot move |
| Attack point (artillery preparation) | R (`unit\|attackpoint`, only if a selected unit or selected squad member has `bartprepare`, `UnitsListCanAttackPoint` 96-127) | `crArtillery` | LMB up: `_player_OrderUnitsToAttackPoint` (clears orders unless Shift; `bstandground=false`, `bsearchenemy=true`; only `bartprepare` units receive it, `player.script` 2447-2481) | LMB up, RMB down (cancel sound), Esc, F10 |
| Patrol | no default key (`unit\|patrol` not in `hotkeys.cfg`; handler at 400-403; panel button commented out `showunitcontrol.inc` 1496) | `crPatrol` | LMB up: `_unit_OrderPatrol(own pos → target)`, clears orders unless Shift, sets `bstandground=false`, `bsearchenemy=true` | same |
| Guard | G when a selected unit is not guarding and `buttons.bguard` | `crGuard` / `crNotGuard` | LMB up on own/allied unit: up to `gc_MaxGuardOrderCount = 2` nearest built mobile non-capture units get `_unit_OrderGuard`; they leave the selection | LMB up, RMB down, Esc |
| Cancel guard | G when every selected unit is guarding (`buttons.bcancelguard`) | — | `_unit_ClearOrders` on selected units (348-365) | — |
| Stand ground / hold position | S (`unit\|standground`, `buttons.bstandground`) | — | `_unit_ListSetStandGround(..., True)` and `_unit_SetSquadsStandGround` for selected squads (366-398) | C (`unit\|nostandground`, `buttons.bnostandground`) |
| Enable / disable attack | E / D (`buttons.benableattack` / `bdisableattack`) | — | `_unit_ListSetSearchEnemy(..., True/False)` and squad version | opposite key |
| Stop | Ctrl+S (`unit\|stop`) | — | `_player_StopSelectedUnits`: `_unit_Stop` = clear non-static orders, path idle at current position (non-buildings and towers); selected squads re-form at their centre and stop (`player.script` 559-612, `unit.script` 4767) | — |
| Formations line/column/square | J / K / L (`squad\|rank\|column\|square` 409-466) | — | with a controlled squad: formation index 0/1/2 resolved from the officer's formation masks by `fBaseCount` (`GetFormationInfo`, `formtype`) and applied to every selected squad by `_player_SetSquadFormation`; without a squad it only presets `gint_gui_officer_selectedformation` for the next squad | — |
| Fill squad / disband | F / no key (467-497) | — | `_player_FillSquad` with same-type units within `gc_gameplay_officersearchradius`, then select only that squad / `_misc_DisbandSquad`, members put back in the selection | — |
| Unload all | U (323-347) | — | inside units of a selected transport leave | — |

Formation changes are squad commands (`_player_SetSquadFormation` rewrites the grid and bonuses from `formations.cfg`; see `docs/sim.md` for slot rules). "Free order" in the old commented register list is `V`; the shipped `hotkeys.cfg` binds the same `unit|nostandground` action to C and labels it `control.btn.cancelholdposition` (`freeposition` icon).

### Control groups

`onshortcut.inc` 668-806 (name is not split by `|`, so it falls into the `else` case of `OnShortcut`; `tag` is -1, names are `'1'..'9','0'`, `'Ctrl+N'`, `'Shift+N'`). Groups live in `gCtrlGroups[plInd][num]` and each unit carries a 10-bit `ctrlgroupmask` (`1 shl num`). [script]

- **Select (N)**: deselect all, then for each handle in the group: dead handles are purged; a squad member selects its whole squad (`TSquad.fSelected := True`), a loose unit is added and picked. `_misc_SetUnitsToSelection`, `_gui_ForceShowUnitControl(True)`. Double-click N centres the camera on the group's centre (`_control_MoveCameraToUnitsListCenter`, 0 ms). Groups can hold buildings as well as units.
- **Assign (Ctrl+N)**: first XOR-toggles the mask bit off every unit already in the group and clears the list, then adds every unit of every selected squad and every selected object with the mask bit set. This is replace, not append; selecting nothing with Ctrl+N empties the group.
- **Add (Shift+N)**: adds selected squad members and selected objects only where the mask bit is not yet set (no duplicates; no removal).
- Max players 12 (`gc_MaxPlayerCount`); numpad numbers and Alt/Shift+Alt+number switch the viewed player rather than selecting groups.

### Camera controls

Docs for camera maths, easing and limits are in `docs/camera.md`; the original script only supplies the inputs and the target position. [script]

| Input | Original binding | Source |
|---|---|---|
| Edge scroll | 8 px screen edge strips (`cMargin = 8`), 24 px corner squares (`cCornerMargin = 24`), tags 20-27, cursors `crScroll*`; active while the pointer is over the `cameracontrol` layer | `cameracontrol.inc` 20-35; `oncamera.inc` 15-58 |
| Pan speed | `SetCameraElasticMoveFactor(keyscrollspeed × 4)` for arrow keys, `mousescrollspeed × 4` for edge scroll; moving cancels camera attach and elastic target | `oncamera.inc` 10-29, 69-76 |
| Keyboard pan | Left/Right/Up/Down arrows only (`spiRepeat`); no WASD in the script | `registershortcuts.inc` 9-17 |
| Middle drag | pixel delta × `(0.5 + middlemousescrollspeed)`, saved in `@CameraMiddleBtn`, x clamped to elastic restrict | `dombtncameracontrol.inc` 19-58 |
| Wheel zoom | over the world: `wheelDelta = -(delta/60) × (wheelspeed × 0.5 + 0.25) × 2`, `ZoomCamera(0, wheelDelta)` height-clamped and turned into a new camera offset, then `SetMainCameraMoveToTargetXZ`; over a GUI element the wheel scrolls that layer instead | `onmousewheel.inc` 288-304, 173-286 |
| Zoom keys | PgUp/PgDn change elastic distance ±5 | `onshortcut.inc` 1088-1105 |
| FOV | Ctrl+PgUp/PgDn change screenshot-camera focal length by 5 per press from 400 | 1076-1087 |
| Home / Ctrl+Home | move to the player's map start; 1500 ms eased, or instant at max height with Ctrl | 991-1001; `control.script` 618-665 |
| Space | centre on the selected units | 845-846 |
| Minimap | LMB moves camera to that point (double-click jumps instantly); RMB with units selected orders a move to the minimap point | `onmousedown.inc` 116-142, 618-622, 788-792 |
| Speed / pause | `-`/`=` step speed 0..2 (factors 7, 10, 14), Pause or Ctrl+Shift+P toggles pause | 951-990, 1040-1075 |

### Profile input defaults

`_profile_SetDefault` (`lib/profile.script:7-62`) sets the profile fields the input, camera and UI scripts read [script]: `keyscrollspeed`, `mousescrollspeed`, `middlemousescrollspeed`, `wheelspeed` = `0.5`; `igamespeed = 1` (Fast); `binfiniteonleftclick = False`; `bselectallunitsonz = False`; `bfreezoom = False`; `bsearchenemyinfront = True`; `bcenterfirstrow = False`; `bCheatNoSpeedLimit = False`; `bShowPause`/`bShowMiniMap` = `True`; `bclipmouse`/`bautosave` = `True`. These are script defaults; a saved profile can override them and no live profile file was read. Profile storage path strings are in [screens.md](screens.md) and [engine-notes.md](../engine/engine-notes.md).

### Input -> simulation contract

What each user action becomes in the scripts, and the current Hussars call (`SkirmishSession` / `World` unless noted). The session is the intended boundary: `SkirmishInput.cs` should not reach into `World` except for read-only queries.

| User action | Original script call | Hussars call (today) |
|---|---|---|
| Move (RMB ground / targetable ground) | `_player_SetGroupPosition(..., mode = default 0)` → `WriteMove` | `SkirmishSession.Move(units, x, z, false, queue)` → `World.OrderMove(u, x, z, false, queue)` — present (block spread is ours; Shift `queue` appends to the per-unit list, logged as the last `M` field) |
| Attack-move (A then RMB, or Ctrl+RMB) | same, `mode = gc_obj_order_move_mode_attack` (1) | `Move(units, x, z, true, queue)` → `World.OrderMove(u, x, z, true, queue)` — present; A arms the mode and the next RMB orders it |
| Attack enemy | `_player_OrderUnitsToAttack` → `_unit_OrderAttack` | `SkirmishSession.Attack(units, target, queue)` → `World.OrderAttack(u, target, queue)` — present, Shift queues (`A` log line has the queue flag) |
| Gather | `_unit_OrderGainResource` (`gc_obj_order_type_gainres`) | `SkirmishSession.Gather(units, node, queue)` → `World.OrderGather(u, node, queue)` — present, Shift queues (`G` log) |
| Enter mine / transport | `_player_OrderUnitsToGoInside` | `SkirmishSession.Enter(peasants, mine, queue)` → `World.OrderEnter(u, mine, queue)` (`E` log) — present |
| Place building / repair existing | `_player_ConstructBuildingList` (pays cost, creates site), `_player_OrderUnitsToBuild(..., bRepair)` | `SkirmishSession.Build(sid, x, z, builders, queue)` → `World.Found` + `World.OrderBuild`; `Help(..., queue)` for foundations/repair (`B`/`H` logs); Shift on the build panel still means keep-placing, not queue |
| Train unit | `_unit_ProduceUnit` (amount by modifiers) | `SkirmishSession.Train(building, sid)` → `World.Train` (one unit, no modifier quantities) |
| Research upgrade | `_unit_MakeUpgrade` | `SkirmishSession.Research(building, id)` → `World.Research` — present |
| Stop | `_player_StopSelectedUnits` → `_unit_Stop` | Ctrl+S: `SkirmishSession.Stop(units)` → `World.Stop(u)` (clears job, goals, target, running and pending queue to idle; logged `S`; squads are not re-formed, `shortcut:` in session/Orders) |
| Stand ground / free / enable-disable attack | `_unit_ListSetStandGround`, `_unit_ListSetSearchEnemy` + `_unit_SetSquads*` | S / C set stand ground for loose units and squads (S stands, C clears hold; Ctrl+S is Stop); enable-disable attack is missing |
| Guard / patrol / attack point | `_player_OrderUnitsToGuard`, `_unit_OrderPatrol`, `_player_OrderUnitsToAttackPoint` | G: `SkirmishSession.Guard(units, friendly, queue)` → `World.OrderGuard` (up to 2 nearest selected mobile units, logged `Z`; G again or Stop cancels); P then click ground: `Patrol(units, x, z, queue)` → `World.OrderPatrol` (logged `V`); R then click ground: `AttackGround(units, x, z, queue)` → `World.OrderAttackGround` (logged `N`; projectile units stop in weapon range and fire at the point, others attack-move to it, both engage enemies on the way). Shift queues all of these |
| Set rally point | `_unit_SetRallyPoint` | `SkirmishSession.SetRally` (logged `P` order) → `World.SetRally`; right-click with only buildings selected, `bcansetrally` checked in `SkirmishInput.CanRally`; red cross marker on selected buildings. No default rally at the last exit point, no `FindBestPosition` relocation |
| Squad formation / fill / disband / create | `_player_SetSquadFormation`, `_player_FillSquad`, `_misc_DisbandSquad`, `_player_CreateSquad` | `SkirmishSession.FormSquad` (officer panel: one button per soldier type with nearby count, size -/+, nearest drummer and soldiers within 24 tiles; logged `Q` order) and `SetFormation` (J/K/L and the panel's three formation buttons; logged `J` order) over `World.FormSquad`/`SetSquadFormation`; squad members are selected together and `SkirmishSession.Move` moves a squad as a block facing the move. `Fill` (F and the panel; logged `F`), `Disband` (panel; logged `K`), `StandGround` (S / C and the hold buttons, squads only; logged `D`); a squad breaks up below 25 % of the soldiers it was formed with. No cavalry/artillery squads |
| Kill selected | player `WriteDeath` with `mode`/`randkey` | `SkirmishSession.Resign(player)` kills everything; no per-selection kill |
| Pause / speed | `WritePause`, `WriteTimeSpeed` | Pause / Ctrl+Shift+P toggles `SkirmishSession.Paused`; Space centres the camera on the selection; `=`/`-` still double/halve `SkirmishSession.Speed` (original three steps not ported) |
| Select / box / groups / camera / cursor | `GameManager*Selection`, `gCtrlGroups`, camera calls | Unity view state only (`SkirmishInput`, `RtsCameraController`); no sim call |

## Measured checks

- `tests/Hussars.Tests/OrderTests.cs`: Shift queue order and replacement, queued attack then move and queued gather, guard follow/engage/Stop/target death, patrol go/return/new order, attack-ground stop-in-range fire and engage-on-the-way, Stop clears goal/queue/target, and a `SkirmishSave` replay determinism check for the new `M`/`A`/`G`/`B`/`H`/`E`/`Z`/`V`/`N` log fields. Existing command-level checks: `SkirmishTests.OrdersToForeignUnitsAreIgnoredAndMovesSpreadTheBlock` (foreign units ignore `Move`, 9 selected units end spread), `TheHumanBuildsATownCentreAndTrainsFromIt`, `BuildersStandOnDistinctPointsRoundTheFoundation`; `SquadTests.SlotsFillFromTheLastRowAndOfficersTakeTheOCells`, `SquadBonusesAddDamageAndShield`, `HoldModeNeedsStandGroundAndEndsOnAMove`. No automated test drives Unity key/mouse input itself. [measured in repo tests]
- Camera: `tools/camera_demo.sh` runs scripted input and checks the `RtsCameraModel` maths (frame-rate independence, zoom limits, pitch curve, bounds) in `Editor/CameraDemo.cs`; the trackpad plugin has not been tried with a real trackpad (`docs/camera.md`).
- Click picking preferring units over buildings and the building ring radius are checked in the editor only (`docs/ui/unitpanel.md`). Nothing has been compared with the original's mouse timing or cursor behaviour.

## Open questions

- Drag threshold in pixels: the script compares world coordinates (`epsilon = 0.005` tiles, 0.25 in attackpoint/guard); the pixel equivalent depends on camera height and is engine/observer data. [open]
- Double-click time window and max pixel movement for `bDouble` (engine GUI); `GetGUIShiftStateDouble` is also used for shortcuts (`onshortcut.inc` 135-140) — whether a double-tapped key repeats an action is engine-side. [open]
- What rectangle/criterion the engine's `spmRunTime` / `spmAdd` selection brush uses (screen rectangle, AABB of units, whether only own units, whether buildings are included when dragging) — `GameManager*Selection` is engine code, not in the scripts. [open]
- The stretch-brush formation solver (`SLogicFrmRotate*`, `ProcessPlayerSLogicFrmRotate`, `GetStretchBrushGroupTargetPositionX/Angle`, `_group_GetShiftByDir`): spacing, facing of each group, how `bDoFirst`, `i = 0` and `bRebuild` behave per group, and the collision fallback (`GetGroupUncollidedPositionByHandle`). Only the input calls are scripted. [open]
- Cursor art and hotspot per `cr*` name (`crScroll*`, `crAttack`, `crGather*`, ...) and the colour of the `movearrow` object; `crAttackPoint` branch is dead code (flag set and checked together with attackpoint mode) — confirm the real cursor name used. [open]
- Script defaults for `keyscrollspeed`, `mousescrollspeed`, `middlemousescrollspeed`, `wheelspeed` (all 0.5), `igamespeed` (1), `binfiniteonleftclick` (false), `bselectallunitsonz` (false), `bfreezoom` (false) and `bCheatNoSpeedLimit` (false) are resolved from `lib/profile.script:7-62` [script]; saved user profiles can override them and the stored engine profile files (`.\data\profiles\profile.cfg`/`profile.dat` path strings [exe]) were not read. [open]
- `baddorder` (`Shift` on right-click): the script passes `GetGUIShiftStateShift` to `_player_SetGroupPosition`; whether it appends to the unit's order list or only skips order clearing is in `WriteMove` (not read). [open]
- Whether `C` (attach camera) is enabled in another state; its only handler is commented out. [script: dead in game mode]
- Whether the panel's build list comes only from the selected building's `fixedproduce` (`onshortcut.inc` `build` branch checks `fixedproduce` of the controlled building) or also from a peasant panel entry; `showunitcontrol.inc` create-button call sites for the build list were not traced fully. [open]
- Key repeat (`spiRepeat`) rate for arrow keys and PgUp/PgDn is engine-side. [open]

## Implementation impact

- `SkirmishInput.cs` (present): click select with own units preferred over own buildings; Shift-add click; Ctrl+click and double-click select every own unit/building of that type on the map (officer/drummer resolve to the squad's soldier type, squads selected whole; Ctrl+Shift adds); clicking empty ground clears unless Shift or Ctrl is held; drag box over own non-buildings; right-click move/attack/gather/build-help/enter-mine with Shift queueing the order behind the current one; Ctrl+RMB or armed A (attack-move mode) orders attack-move; R attack-ground, G guard, P patrol order modes (LMB click target/ground, RMB cancels, Esc clears mode and placing); building placement ghost with Shift keep-placing and Esc; Ctrl+S stops, S stands ground, C clears hold; Pause / Ctrl+Shift+P toggles pause and Space centres on the selection; `=`/`-` speed doubling; minimap-free IMGUI panel with training, research, building and type-list buttons; selection rings; `RtsCameraController` for pan/zoom/rotate. Ferry orders (Phase 3B-2): right-click a friendly ferry with land units selected to board them (when out of range they walk to its landing spot), right-click a walkable shore with a loaded ferry selected to unload there. Order markers reuse the move ring/cross and attack ring/X for move, patrol, queued move, guard target and attack-ground.
- **Wave 3 (right-click/selection/HUD blocking):** right-click with only buildings selected sets rally on the `bcansetrally` ones (`PeasantAbsorber > 0` or non-mill fixedproduce producer; built state not checked, as in the script) and draws the red cross; mixed units+buildings is a unit move for the movable units; port rally on water works through the same ground ray; built damaged own buildings repair through `Help` (`OrderRepair`) and foundations get `OrderBuild`; peasant gather skips unripe fields (ripened-field rule); mixed selections with peasants send the rest to the ground point for build/repair, mine enter and gather; clicking the top resource bar / Game Menu button / population block / idle-peasant button / minimap / bottom unit panel blocks map left/right clicks, placement clicks and drag-select start and shows the default cursor; minimap and panel clicks still work in their own components; opening the game menu or end screen cancels placement and armed modes (`CancelInput`) and `_input.enabled=false` blocks input (menus/end screen unchanged).
- `SkirmishInput.cs` (missing or wrong):
  - Picking is screen-pixel distance (20 px units, 48 px buildings), ignores the original's cursor-priority table (my/wood/food/stone/go-inside/build/enemy) and hover visibility; only used for selection and orders, not cursor.
  - No Z/Shift+Z/Ctrl+Z same-type shortcuts and no Ctrl+A/B/Q/P/M/`` ` `` selects (Ctrl+click/double-click select-all-of-type is done); double-click uses a 0.35 s / 8 px window instead of the engine GUI value.
  - Drag threshold is 6 screen pixels not the script's world-space epsilon; box uses a release-time screen rectangle instead of the live brush; no Ctrl/Shift modifier split of the script.
  - Right-click is immediate, not a press-drag-release formation brush: no preview, no Ctrl static direction, no move arrow. A is an attack-move mode (next RMB orders it); Ctrl+RMB also orders attack-move (original: Ctrl keeps attack mode armed and fixes formation facing). Ferry boarding/unloading is immediate (`World.BoardUnits`/`Unload`, 6-tile ranges) rather than a walk-to-exit `gototransport` order.
  - Right-click target resolution still uses a 3-tile ground search for resources rather than the resource under the cursor (unripe fields are skipped; land-only collision tag is not checked); non-peasants move on own damaged/foundation buildings and mines as an agreed deviation (the script's target branch itself issues no move); right-clicking a full-health own building (not a mine/transport) with peasants moves them to the ground point.
  - `Escape` clears placing and order modes but still does not unpause; Pause/`Ctrl+Shift+P` toggles pause (Space now centres on selection); speed is `×2 / ÷2` in 0.25..16 (original three steps 0.7/1.0/1.4 factors indexed 0..2 with `-`/`=`); S/Tab etc. as camera keys differ from the original's arrow-only script (see `docs/camera.md`).
  - Order modes are plain keys and do not check the panel flags: R (`bartprepare`/artillery-only in the script) works on any selection (projectile types fire at the point, others attack-move there); no per-unit stand ground flags on loose units (S only sets it on squads), enable/disable attack (E/D), Delete kill, F10 menu, F5, PrintScreen, PgUp/PgDn, FOV keys, idle-mine jump (Ctrl+M), all peasants (Ctrl+`). Control groups 0-9 and idle peasants (Ctrl+P, `, the resource-panel button) are done.
  - Panel: no control buttons (attack mode, guard, enable/disable attack, artillery preparation, unload, gate open/close, idle-mine count); no unit icons built from hotkey actions; no `%nat%`/`%com%` build hotkeys; peasant build list is record-driven now (`ProduceSlots`, x/y cells, requirements/price/tooltip, click arms placement, locked/not-enough-resources refusal) with remaining gaps in `docs/ui/unitpanel.md`; mixed list has no squad-first entries/frames/2-row cap and Shift on a list item filters instead of setting the original's shift-selection mode.
  - No cursor change per target (`doupdatecursor.inc`): only default/construct/gather/attack/go-inside are chosen; no rally-point cursor over the map; mode cursors only switch to `crAttack` for attack-move/attack-ground.
  - Shift on a build-panel placement still means keep-placing, not queue; Alt only suppresses S/click while `RtsCameraController` uses Alt+LMB for yaw. Minimap right-click move, minimap double-click jump, and HUD click-blocking real-mouse checks are manual.
- `SkirmishSession.cs` / `World.cs` (present): `Move(..., attackMove, queue)`, `Attack(..., queue)`, `Gather(..., queue)`, `Build(..., queue)`, `Help(..., queue)`, `Enter(..., queue)`, `Guard`, `Patrol`, `AttackGround`, `Train`, `Research`, `Stop`, `Paused`, `Speed`, `World.OrderMove/OrderAttack/OrderGather/OrderBuild/OrderEnter/OrderRepair/OrderGuard/OrderPatrol/OrderAttackGround/Stop`, `World.Order/Attack` (non-queue wrappers), `World.Found`, `World.Gather`, `World.Build`, `World.Enter`, `World.Train`, `World.Research`, `World.FormSquad`, `World.MoveSquad`, `Squad.StandGround/HoldMode`.
- `SkirmishSession.cs` / `World.cs` (missing or wrong):
  - Orders live in `Unit.Pending` (capped at 12, `Orders.cs`) and execute only once the current order is idle; persistent Guard/Patrol/AttackGround modes never finish by themselves, so Shift orders behind them wait until the mode is replaced or Ctrl+S stops the unit (as patrol never removes itself in the script). `Stop` now clears job, goals, target, running and queue to idle, but squads are stopped member by member without the script's re-form (`shortcut:` in session).
  - No per-unit stand-ground / search-enemy flags; guard search radius is not clamped to `gc_gameplay_meleeguardmaxsearchdist` 2.5 tiles; patrol uses attack-move's enemy search instead of `_misc_ForceSearchEnemyUseParams`; attack-ground fires without dispersion and buildings only take direct blast hits (all marked `shortcut:` in `Orders.cs`); no squad formation change / fill / disband / selection-only-squad, no per-selection kill.
  - No quantity handling on production (`Train` always queues one); `Attack` sends every unit and does not check that the selection can attack; `Gather` only filters peasants; `Build` checks only a single blocked point and does not reject a click on top of a unit (footprint/cost/access checks are in `Found`).
  - `Move` spreads units on a fixed 0.8-tile grid ring around the click and has no facing parameter or static direction, versus `_player_SetGroupPosition` / stretch brush. Shift-queued squad moves update the squad marker and queue each member's slot target.
  - Attack-move is still a single bool on one walk order (the A mode is UI-side and clears after the next RMB); orders carry no `static` flag, and the script's order types are approximated by the queue plus the persistent modes.
- No profile store: input and camera values are fixed rather than read from `gProfile` fields (`keyscrollspeed`/`mousescrollspeed`/`middlemousescrollspeed`/`wheelspeed` default 0.5, `igamespeed` default 1, `binfiniteonleftclick`/`bselectallunitsonz`/`bfreezoom` default false) [script]; the original profile storage path strings are `.\data\profiles\`, `profile.cfg`, `profile.dat` [exe] (see [screens.md](screens.md)).

## Wave 3 checks (2026-12-17)

**Working player recipe (verified by the parent for Waves 1-2):** `HUSSARS_MENU=start` + `HUSSARS_LOBBY='2|1;Land;2;0;eng;0;0;5;3;0;00|0;0;0;0;0;0;1;0;0;0;1|1:0:eng:0:0~1:0:eng:0:1'` + `HUSSARS_NATION=eng`. `HUSSARS_SKIRMISH=Land:2:1` did **not** start a game in the player for the parent; the recipes in `docs/ui/unitpanel.md` were written with it. `HUSSARS_MENU=start` starts a fresh game after `exit`, so kill the player after the last shot (parent handles).

**New `HUSSARS_AUTO` ops (`SkirmishGame.Auto`):**

| Op | What it does | Log |
|---|---|---|
| `rally=<dx>,<dz>` / `rallyworld=<x>,<z>` | Right-click rally action (`ScriptRally` → `SkirmishSession.SetRally`) for the current building-only selection, relative to the human map start or absolute | `[Hussars] auto: rally -> N buildings at x,z [sids]` (or `units selected` / `no rally building selected`) |
| `clickbuild=<sid>[:shift]` | Peasant build-list click (`ScriptBuildClick` → `BuildClick`), aliases `cen/mill/house/wall/gate/port`; when armed it also pins the scripted ghost at the first valid spot near the start so a screenshot shows it without a live mouse | `[Hussars] auto: clickbuild <sid> -> armed <sid>; ghost at x,z` / `locked` / `notenoughres` / `not in panel` / `not peasant` |
| `selectall=<sid>[:shift]` | Ctrl+click / double-click select-all-of-type (`ScriptSelectAllOfType`) | `[Hussars] auto: selectall <sid> -> N selected (type:count,...)` |
| `unitpos=<sid>` | Logs own living units of a sid relative to the map start | `[Hussars] auto: unitpos <sid> count N: at dx,dz rel start; ...` |

**Recipes (parent captures shots into `build/references/hussars-phase3c-2026-12-17/`):**

- Rally (red cross + trained units walk to it): `HUSSARS_AUTO="4:built=engbar;5:built=engbla;6:select=engbar;7:rally=8,-4;8:shot=<path>/13_rally_marker.png;9:clickpanel=pikeman;10:unitpos=pikeman;11:clickpanel=pikeman:shift;12:shot=<path>/14_rally_training.png;22:unitpos=pikeman;23:shot=<path>/15_rally_units.png"`. Expected logs: `rally -> 1 buildings at <sx+8>,<sz-4> [engbar]`; after ~4.5 s game time the first pikeman spawns and walks to the rally point, `unitpos pikeman` at 22 s shows units near `8,-4` relative to the start. (`built=engbla` is needed because pikeman requires the blacksmith building via `engbar`'s accesscontrol; `shot` at 8 s shows the red cross because `engbar` stays selected.)
- Peasant build grid: `HUSSARS_AUTO="3:built=cen;4:select=peaeng;5:shot=<path>/16_peasant_build_grid.png;6:clickbuild=house;7:shot=<path>/17_build_house_ghost.png;8:clickbuild=engbar;9:clickbuild=cen;10:clickbuild=gate;11:clickbuild=port;12:clickbuild=mill"`. Expected: `clickbuild enghou -> armed enghou; ghost at ...` (house requires the town hall from `built=cen`, otherwise `locked`); `clickbuild engbar -> locked` without `built=engbla`; `clickbuild engcen -> armed engcen` (needs another valid spot; the scripted ghost pins the first valid spot found); `clickbuild eursga -> not in panel` (the peasant `fixedproduce` records contain no gate; see `docs/ui/unitpanel.md`); `clickbuild eurpor -> locked` (needs `eurmar`); `clickbuild eurmil -> armed eurmil` (no requirements). Only the aliases `cen/mill/house/wall/gate/port` exist in `AutoSid`; other sids are full sids such as `engbar`. The grid for England is 6x3: row 0 house, mill, storehouse, gold mine, temple, port; row 1 market, barracks, blacksmith, stable, artillery depot, academy; row 2 diplo centre, second barracks (`engba2`), town hall, wooden wall (`ukrwwa`), stone wall (`eurswa`), tower.
- Peasant build grid screenshot without clicking: `HUSSARS_AUTO="2:select=peaeng;3:shot=<path>/16_peasant_build_grid.png"` (only mill/mine/town hall are affordable/available at the start: house/barracks/blacksmith/stable/etc. are black-masked until `engcen`/`engbla` stand).
- Selection/context scripted hooks: `select=peaeng;selectall=peaeng` logs `18 selected (peaeng:18)`; `selectall=peaeng:shift` after selecting something else adds. No scripted left/right mouse click op exists; manual checklist below.

**Manual checklist (real mouse, player build):**

1. Right-click with only a built barracks/stable/artillery depot/academy/town hall/port/mine selected: red cross appears at the click, also on water for a port; with a soldier selected in the same selection the right-click is a move (buildings dropped); with only a house/mill selected nothing happens.
2. Right-click a damaged own built building with peasants: they walk to it and hammer it back to full HP (log `H` order, HUD building repaired); an unfinished foundation gets `B` build orders; mixed peasants+soldiers: peasants repair/build, soldiers move to the click.
3. Right-click an unripe field with peasants: no gather order (they stand or move to the ground); right-click a ripe field/tree/stone: gather; right-click own mine: enter; right-click own ferry: board; right-click shore with loaded ferry: unload.
4. Left click: empty ground clears unless Shift/Ctrl; Shift adds; Ctrl+click a pikeman selects all own pikemen (and whole pikeman squads); double-click does the same; Ctrl+Shift adds all of that type; box select unchanged; click priority prefers units over buildings.
5. Mixed selection panel: plain click a type icon filters to that type; Ctrl+click removes that type (whole squads of that type, officer/drummer included); click sound plays; Shift filters like plain click (original shift-selection mode not modelled).
6. Peasant panel: selecting peasants shows the record grid (row 0 house/mill/storehouse/gold mine/temple/port, etc.); click a lit icon (e.g. mill, or house after a town hall stands) → ghost follows mouse; click map places and pays; Shift+click places repeatedly and pays each time; right-click/Esc cancels ghost; invalid spot shows the reason and does not place; unaffordable/locked icons do nothing (not-enough-resources HUD log when unaffordable).
7. HUD blocking: hovering the top resource bar, Game Menu button, population block, idle-peasant button, minimap or bottom panel shows the default cursor; left/right-click there never selects/deselects, orders, starts a box, cancels a ghost or places a building; minimap click/drag still moves the camera; the Game Menu button still opens the menu; clicking the map next to the panel still works.
8. Menu/end screen: F10/Esc opens the menu and cancels any armed ghost/mode; while the menu or end dialog/statistics is open, map clicks/orders do nothing; Continue/Save/Load/Back/Statistics still work.
