# The unit panel (selection dialog)

**Status:** read from the shipped GUI script `data/gui/menu.inc/showunitcontrol.inc` (2,033 lines, builds the panel every progress tick) and `data/hud/hud.mat` (atlas rectangles). Layout numbers are the script's constants; confirmed by reading, not yet compared with a screenshot of the original. Implemented in `unity/Assets/Hussars/Scripts/Game/SkirmishInput.cs` (`DrawPanel`) with `UiIcons`.

## Frame and art

- One parent at the bottom left: width = viewer width - 289 (the minimap's width), height 151, 9 px below the screen edge. Inside it `params` (209 x 142) holds two images: `unitpanel.leftbackground` (209 x 142, the info side) and, to its right, `unitpanel.rightbackground` stretched in width (the control side: a grid of 3 rows of 46 px cells with the frames baked in). Atlas `tex03.bmp` (2048 x 512): left background (0,27), right background (209,27) 1663 wide, top frame (0,18) 1872 x 15, bottom frame (0,163) 1872 x 15, right frame (1873,18) 35 x 160, name plate `unitpanel.unitname.background` (0,178) 380 x 39. The top frame sits 9 px above the backgrounds, the bottom frame 136 px below their top.
- `hud.mat` entries without `ImageW` use the default 2048 (`data/hud/ref/reflibmat.mat`). All icon names: `icons.unit.<sid>` (iconsunits.bmp), `icons.bld.<sid without nation>`, `icons.upg.%nat%<id>` / `%com%`, `icons.weapon.<kind>`, `icons.defence.<0 shield, 1..9 protection kinds>`, `icons.kills`, `icons.progress.frame|background|meter`, `sign.infinity`, `icons.control.*` (rally point, idle peasants/mines, hold position, formations, gates), `icons.control.frame.active.1..3` (the "on" frame of a toggle), `hud.res.1..6`.
- Fonts: serif 13 for the name and numbers, serif 12 for small text; text colour (255, 225, 185).

## Info side (one selected type, or a building)

- Name plate above the panel at (-16, -48) from the panel's top left; text "<unit name> - <nation>" at x + 27, near the bottom of the plate.
- Portrait: the unit's icon, 46 x 46, in a `btn.56x56.frame` at (14, 7). Under it a hit point bar 4 px high, width = hp / maxhp x 46 (at least 2), colour from green through yellow to red (`perc = hp / maxhp * 1.2 - 0.2`; at or above 0.66: red falls from 1 to 0; below: green rises from 0 to 1), and the hit point number centred below. A count of the selected units of that type is drawn on the portrait.
- Built buildings and units show the stats: weapon icons (up to 2 weapons with damage != 0, not disabled) at x = 66 per weapon + 81 (-> 81, 147), a 24 px icon with its damage right of it (a squad's bonus as "+n"); the shield icon (`icons.defence.0`, dimmed to 12.5 % when shield is 0) on the next row (24 + 5 px lower) at x 81; kills at x 147; protection icons (`icons.defence.<kind>`) in rows below, three per row 66 px apart. Mines show what is inside, with the units' icons in a row.
- An unbuilt building shows only the portrait and hit points.

## Control side

- Icons are 46 x 46, three rows (row pitch 47 px: 46 + 1), as many columns as fit: `min((viewer width - 270 - 220 - 2) / 46, 35)`; the first icon at x = 8 (+3 inside the frame) from the control side's left. They fill column by column.
- A building shows what it produces (`fixedproduce`), then its upgrades. Each producing icon: the unit icon; faded to alpha 0.4 when the price is not payable; a black mask at alpha 0.75 when the access requirements are not met; the queue count as shadowed text; for the unit being made a progress frame (42 x 6) with the meter (40 x 4) filling; "infinity" sign for endless production. An upgrade being researched shows `icons.control.frame.active.3` over it. Hover text gives name, damage and protection of the unit, price and time.
- Selecting more than one type shows a list: one icon per type with its count (clicking selects that type), no info side. Squads show their formation buttons (line, column, square, fill, disband, hold position, patrol, guard, attack mode); peasants show the building list; markets show buy and sell resource rows with number buttons; gates open and close; transports unload all.
- Always shown with a building: rally point; idle peasants and idle mines buttons (with counts) when there are some.

## Not done here

Squad and formation buttons, market, rally point, idle buttons, hover text with damage and time, the kills counter, protection rows (data not in the sim for every kind), unit names in the nation's language (the panel shows the sid), the 56 px portrait frame (its atlas rectangle is inconsistent in `hud.mat`: `tex03` is listed as 1024 x 1024 there but the file is 2048 x 512).

## Selection marks (on the map)

Not a box: `selectionproperty` in `data/objects/ref/refunit.prop` and `refbuilding.prop` (no unit or building overrides it): `SelectionOption = stoCircle`, `SelectionSize` 0.5 for units and 1 for buildings with `SelectionAutoScale = True` (scaled to the object), `SelectionTerrainCollide = True` (the ring follows the ground), `SelectionWidth = 0.1`, colour white. So a selected unit gets a white circle on the ground at its feet; a building one round its footprint. No script touches it (nothing in `data/scripts` names it), so the colour per side, if any, is the engine's (not verified). `SkirmishInput.DrawRings`: radius 0.5 for units; for buildings just outside the farthest builder point. The count of a selected type is drawn at the portrait's top left (`_txt_name3`, offset (2, 0), left and top aligned).

## Checked in the editor (state of R1 panel)

- Own town centre selected shows the building panel (portrait with hp, grid with the peasant icon). Gaps: name shows the sid (`engcen`) because the English `units` table has no entry under the building sid (find the original key before fixing), no price/queue/progress text or tooltip on the training grid yet.
- Click picking prefers units over buildings within their radius (as in the original); click the upper part of a building to select it near its base crowd.
- Building selection ring (`SkirmishInput.DrawRings`): radius 3 tiles or the farthest builder point + 0.4, alpha 0.7; units radius 0.5, alpha 0.4. Not yet confirmed visible in the editor, check against the original's `SelectionAutoScale` footprint ring.
