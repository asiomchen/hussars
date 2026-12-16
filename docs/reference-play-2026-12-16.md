# Original Cossacks 3 skirmish: one game to 17 minutes, observed (2026-12-16)

One 1v1 random-map game in the original (Steam, Russian locale, Windows, 2560x1440), played by hand, to add references our build is compared against.
Lobby: me (Poland) vs one AI "Нормальный" (Russia); Summer, Land, relief random, starting resources "Тысячи", minerals "Много", map size Normal, start options default.
Observed facts are marked [seen]; guesses [guess].

## Screenshots (local only, the game's art, not committed)

`build/references/c3-poland-2026-12-16/` holds the 13 chosen frames, numbered with game time and subject:
01 lobby, 02 loading screen, 03 start (0:14), 04 adviser panel and first field (2:14), 05 pikemen square (9:15), 06 mixed forest and mountains (12:26), 07 selected pikemen (12:50), 08 map corner (13:24), 09 mines and officers (13:59), 10 base overview (14:29), 11 enemy base (15:46), 12 burning buildings (17:16), 13 army by a mountain (12:16).
The raw capture, a frame every 30 s plus five on request, stays in `build/references/c3-play-2026-12-16/`.

## Start and economy (03, 04, 10)

- [seen] 0:14: the town hall under construction is drawn as the whole model in a translucent green tint on its stone plate, not as a scaffold (03).
- [seen] Ore deposits are flat dark cracked plates sunk into the ground with a ring of grass tufts round them, each with a round resource icon floating above (gold, iron, stone) (03, 09, 10). A built mine sits on the plate with its own wooden shaft or ramp and a flag (09, 10).
- [seen] 2:14: the first mill stands in a square ripe-yellow field about 4x its own width, with a gap of bare ground round the mill (04). Message "У вас заканчивается еда! Производство некоторых войск приостановлено." (food is running out, some troops' production is paused) at 37 pikemen queued in the barracks.
- [seen] The adviser panel ("Помощник", opened from the small tab under the menu button) lists: give the Burgomaster full powers (with "Расширенные"), the Town builder's advice, the Scientific adviser (show unavailable upgrades), the Quartermaster (put guards at buildings, hire officers and drummers) (04).
- [seen] Harvested patches inside a field turn back to green grass squares while the rest stays ripe (10).
- [seen] 14:29: Poland's base (10): town hall, two barracks, smithy, market with stalls, a large building with an outside staircase, the diplomatic centre with red banners, three mines. Peasant panel: 6x3 grid, 15 cells in use.

## Units and selection (03, 05, 06, 07, 09)

- [seen] Selection rings are small, under the feet, and never overlap in a block (05, 07). Selected units have yellow rings.
- [seen] Unselected soldiers of a formed army show blue rings (06, 09); at the start, the peasants not selected showed blue rings too while the selected half had yellow (03). [guess] Blue marks the player's own units that belong to a selectable group, or every own unit while another group is selected; check which.
- [seen] 9:15: 36 pikemen stand as a tight square with the officer and drummer beside it, all with yellow rings (05).
- [seen] New recruits leave the barracks one at a time and walk in single file to the gathering point (09).
- [seen] Unit panel of a 17th-century pikeman: portrait with count, hp 90, attack 11+2 (later 13+2 and 15+2 after upgrades), defence 0+2, the six formation and order buttons on the right (05, 07). Officer: hp 125, attack 30 (09).

## Map and scenery (06, 07, 08, 13)

- [seen] Forests on Summer Land are mixed: full conifers, leafy broadleaf trees, dead bare trunks and fallen logs, over dense ferns and bushes; loose clumps of flowers and cut wood piles in the open (06, 07). Ours has thin conifers on open grass (`PLAN.md` N1).
- [seen] Large rocky mountains as objects in the middle of the map (06, 13).
- [seen] The map's edge is a straight line with a faint olive glow; outside it is plain black, and the unexplored land inside is black too. The camera can go right to the corner (08).
- [seen] Barracks panel: hp 40000, training queue count on the unit cell (31), unit cells, upgrade cells with Roman numerals (08).

## Enemy and combat (11, 12)

- [seen] 15:46: the Russian AI base is wooden buildings with blue trim, mills in L-shaped fields, two gold mines, cavalry, and a mass of peasants and soldiers (11). Message "Не хватает жилых мест!" (not enough housing) at 400 of 400.
- [seen] 17:16: burning buildings show flames in the windows, grey smoke and a red health bar above the building (12). Message "Построено здание: Городской центр" (building built: town centre).
