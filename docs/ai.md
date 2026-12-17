# AI of the original game

**Status:** specification read from the shipped Cossacks 3 scripts (Steam build 3154226) and compared statically with the current port (`src/Hussars.AI`, `src/Hussars.Skirmish`).
No part of the original AI was run and no new measurements were taken for this doc; everything below is `[script]` unless marked `[open]` or `[fitted]`.
The port matches the peasant job split, the land build order for European nations and a reduced 17th-century production/war loop; most of the economy's dynamic decisions and almost all of the war AI are missing (see the ordered backlog).

## Source

Paths are relative to the game's `data/` folder (`data/scripts/...`).

| File | Role |
|---|---|
| `scripts/units/global.inc/progressai.inc` (21 lines) | `ProgressAI`: timer gate; calls `ProgressEconomicAI`, then `ProgressWarAI` |
| `scripts/units/global.inc/progresseconomicai.inc` (3,923 lines) | `ProgressEconomicAI`: unit census, resource balance, production, upgrades, build order, constructions, mines, trade, towers, sow/repair |
| `scripts/units/global.inc/progresswarai.inc` (4,260 lines) | `ProgressWarAI`: squads/officer formation, armies, battles, topology-zone movement, mine settlers, defenders, aggressors, diversions, walls, transports |
| `scripts/lib/ai.script` (2,463 lines) | Shared AI library: role/upgrade/production lists, enemy-army census, army ordering/alignment, archer target grid, ore selection, force/merge checks, brush/landing helpers |
| `scripts/lib/classes.script` | `TAiData` (2556-2694), `TAIBuildingProject` (2217), `TAiProtectedBuilding` (2417), `TAIConst` (4775-4845, min/max army sizes) |
| `scripts/lib/country.script` | Nation members and `membersairole` (2654-2909), `fixedproduce` and `accesscontrol` (3000-3116), common nation prefixes (2646-2652) |
| `scripts/lib/unit.script`, `player.script`, `squad.script` | `_unit_AddToAIData` (3601), `_unit_AIAddDefendingBuilding` (3512), `_unit_AIAddToBuildProjects` (9062), `_player_UpdateAIData` (3380), timer helper (`squad.script:756`) |
| `scripts/units/global.inc/progress.inc`, `scripts/progress/progress.inc/nothing.inc` | Player progress state: victory/existence, income/consume, hold-mode, `ProgressAI` call (`progress.inc:178`), `_ai_CheckProcessEnemyInfo` (`nothing.inc:754`) |
| `scripts/dmscript.global` | `gc_ai_*` constants (roles 341-398, army types 402-418, specs/orders 420-446, limits 461-506, upgrade ids 508-598), difficulty constants (781-786), timer constants (1486-1487) |
| `scripts/units/building.inc/doprogressorders.inc` | AI production build-time multiplier per difficulty (222-230); production stalls while enemy is near (237-238) |
| `scripts/units/unit.inc/nothing.inc` | Difficulty-dependent famine deaths (482) and mercenary rebellion (492) |
| `locale/en/gui.txt` (153-162), `gui/menu.inc/showcustomgame.inc` | Difficulty labels and combo tags |
| Repo: `src/Hussars.AI/*.cs`, `src/Hussars.Skirmish/*.cs`, `tests/Hussars.Tests/SkirmishTests.cs`, `tests/Hussars.Tests/EngineInfoTests.cs`, `unity/Assets/Hussars/Scripts/Game/SkirmishGame.cs` | Current port |

## Rules

### Scheduling and state

**Layers.** `Progress` runs per player in the player's progress state.
- Each tick it handles existence/victory, resource income and consumption (`_player_ProcessResourceIncome/Consume`), squad hold-mode, and calls `ProgressAI` for AI players or human players with the adviser enabled (`progress.inc:174-179`).
- Globally (every progress tick, when AI is processed) it runs `_ai_CheckProcessEnemyInfo` (`nothing.inc:746-755`; `ai.script:1038` recalculates enemy army clusters every `gc_ai_UpdateEnemyInfoTick = 200` ticks, staggered by team) and `_misc_UpdateTopZonesInfo` on `gc_progress_TimeProgressTopZones`.
- `ProgressAI` is gated by `_player_CheckProgressLastTimeAndIncrease(..., 2, gc_global_TimeProgressAI)`: its interval is `gc_global_TimeProgressAI = 0.03*16*5 = 2.4` game seconds (`dmscript.global:1486`), initially offset by `id*0.25 + 2.4` (`player.script:140`).
- Simultaneous triggers are skipped in `squad.script:756-785`.
- The port runs every 2.4 game seconds with first due `player*0.25 + 2.4` (`ProgressAi.ThinkIfDue` called from `SkirmishSession.Tick` and headless `GameCommand` every tick; deterministic from game time).
- A human's adviser can additionally force an immediate economic pass via `gbool_gui_recheckadviseradvice` (`progressai.inc:11-16`).

**One AI step** (`progressai.inc:6-10`): `ProgressEconomicAI`, then `ProgressWarAI`.

*Economic pass* (`progresseconomicai.inc`, main after routine definitions): first call initialises (`centerfound := false`: `_ai_FindCenter` = average of peasant positions, `_misc_CalcPlayerZonesDist`, `_ai_InitInitialLists`, `_ai_SetupDevelopingStrategy`, `inittime := GetGameTime`).
Thereafter, each 2.4 s:
1. `_ai_EnumUnits` — rebuilds all per-player lists/counters; resets squad/army frame counters; counts roles with `unitsamount[country][airole]`; fills `peasantlist`, `freepeasant`, `buildingslist`, `mines`, `storelist`, `milllist`, `unbuildhouses`, `towers`, `damagedBuildings`; records first idle officer/drummer per nation; accumulates squad/army positions, counts and `aiforce`.
2. `_ai_CalculateCurrentResourceCollection` — counts peasants whose first order is `gainres` into `onFood/onWood/onStone`.
3. Picks `maincid` = controlled nation with the most peasants; `_ai_ResourcesDistributionScript` updates `resbalance[6][3]`.
4. For every controlled nation: `_ai_MainConstructionIdeasScript` = `_ai_BuildHouses` → `_ai_MakeUpgrades` → `_ai_RequestUnitsProduction` (only for AI or human, and only when `food140` upgrade is done) → start peasant boost (<25 peasants, first 4 min) → `_ai_DoTrade` (if market exists; millions waits 30 min) → millions-only early trades.
5. `_ai_ProcessIdeas` — executes queued `bestprojects` ideas (buildings → first free of 12 `buildprojects`; units → `_ai_ProduceUnits`).
6. `_ai_ProcessConstruction` — for all 12 sites: place if needed (`_ai_GetConstructionSite`), call peasant crew (`_ai_CallPeasantsToBuildProject`), replenish/validate (`_ai_ControlConstruction`, `_ai_RemoveProjectIfInvalid`).
7. `_ai_GainResourcesByPeasants` — reassign idle peasants to food/wood/stone.
8. AI only: `_ai_ProgressMinesUpgrades`, `_ai_FillMines` (when at least 2 centres and 2 17c barracks); `_ai_ProgressTowersUpgrades`; `_ai_DoSeedWheat` every `gc_global_TimeSeedWheat = 60` s (+3 s per player, `dmscript.global:1487`); `_ai_RepairHouses`.

*War pass* (AI only, `progresswarai.inc` tail): `_ai_TryCreateOfficerSquad` → `_ai_ExecuteArmies` → `_ai_SmartGamer` → `_ai_SendAgressors` → `_ai_ProgressDefenders`.
For a human with adviser, only `_ai_ProgressDefenders` runs if `bsetupguards` is set.

**State fields (`TAiData`, `classes.script:2556-2694`).**
- Identity/start: `basenation`, `centerfound/centerx/centerz`, `inittime`, `controllednations[24]`.
- Lists: `bestprojects` (ideas), `peasantlist`, `freepeasant`, `ailist` (scratch), `buildingslist`, `storelist`, `milllist`, `unbuildhouses`, `mines`, `orelist` (sorted by distance at init), `towers`, `damagedBuildings`, `defenders`, `guards`, `agressors`, `freewarriors`, `armylist`, `defbuildings` (`TAiProtectedBuildingList`: `targetHnd`, `aipriority`, `defenders`).
- Tables: `unitsamount[24][roles]`, `aiunit[24][roles]` (role → member id), `buildlink[24][roles]` (role → producer id), `upgradeid[24][64]`, `unitupg[24][...]`, `uniqupg[24]`, `resbalance[6][3]`, `avUnits[24][maxmembers]` (valid unit for officer squad), `officer17/18[24]`, `drummer17/18[24]`.
- Projects: 12 `TAIBuildingProject` (`used`, `placefound`, `attemptsToStand`, `nearX/Z`, `curRad/curInd`, `gohnd`, `minpeasants/maxpeasants`, `npeasantscalled`, `peasantscalled`, `maxTryDist`).
- Flags: `bFlags[10]` (`SetupDevelopingStrategy` rolls: economic_exp 10%, uniq_inf17 40%, uniq_cav17 30% / drago_cav17 20%, uniq_inf18 40% + Scotland 20% grenadier, hussar 30% / cuirassier 30%), `bhumanai`, `bprogressEconomy/Construction/Produce/Upgrades/War` (debug toggles in `miscext2.script:2889-2992`), `guardsCount/guardsTotal`, `agressorsSent`.
- Stance: `defenceStage := false`, `makeDiversion/landBattle/waterBattle := true` in `Reset`; no live script assignment was found.
- `TAIConst` (`classes.script:4775-4845`): min/max army sizes and `maxDivers = 5, 8, ...`; `gc_ai_max_guards = 120`, `gc_ai_max_construction_sites = 12`, `gc_ai_MergeArmyDist = 3`, `gc_ai_MergeWaterArmyDist = 5`, `gc_ai_ArmyBattleDist = 4`, `gc_ai_GreArmyBattleDist = 2` (scan-grid units), `gc_ai_BitvaInterval = 8` s, `gc_ai_AgressorsCount = 5`, `gc_ai_MaxDiverArmies = 2`, `gc_ai_MinStoreHouseDist = 9`, `gc_ai_dist_mines_lvl1/2 = 30/60`, `gc_ai_dist_mines_expansion = 85` (`dmscript.global:461-506`).

**Per-tick vs timer.**
- Per tick: resource income/consume, existence/surrender, unit order/production progress, squad hold mode.
- Enemy info every 200 ticks; AI economy/war every 2.4 s; seed wheat every 60 s; `_ai_RepairHouses` and `_ai_ProgressDefenders` every AI tick (no event hook).
- Enemy army census builds `TEnemyInfo.armyInfos` from scan-grid clusters (`ai.script:765-962`), including tower map (`_ai_UpdateEnemyInfo`, `_ai_ProcessTower`).
- There is no script callback for "under attack": damage only shows up next census as `damagedBuildings`/repair, guard assignment, or the enemy army list (`_ai_SmartGamer` mobilises `freewarriors`+`defenders` into `agressors` when the nearest enemy army is within `cMobilizationMinDist = 50`, `progresswarai.inc:3013`).
- Unit flight/attack reactions are unit-state-machine rules (see `sim.md`).
- AI production is frozen at progress 0.995 while enemy capturers are near the building (`doprogressorders.inc:235-238`).
- `ProgressWarAI` contains no `difficulty` reference: composition thresholds, attack ranges and army orders are the same at every level; difficulty changes the economy/tech gates, mercenaries, towers, production speed, famine and rebellion (next section).

### Difficulty levels

Lobby labels (`locale/en/gui.txt:153-162`): `difficulty.0 None`, `.1 Normal`, `.2 Hard`, `.3 Very Hard`, `.4 Impossible`.
`FillComboBoxAIs` adds tags 0..4 (`gc_MaxAIDifficultyCount = 4`); tag >0 creates an AI with `aidifficulty = tag-1` (`docs/ui/lobby.md`).
So **selectable AIs are internal 0..3**, displayed as Normal/Hard/Very Hard/Impossible; internal 4 (`impossible`) is only reached through scripts (e.g. `initmaphistoricalbattle.inc:121`) or non-AI fallback (`progresseconomicai.inc:41-45` uses impossible for the adviser view).
`gc_player_difficulty_easy/normal/hard/veryhard/impossible = 0..4` (`dmscript.global:781-786`).
Quirk to verify on a running lobby: the "Impossible" button currently lands on internal 3 (`veryhard`), so production multiplier 1.0 instead of 1.25 and same AI gates as Very Hard.

| Internal | Lobby label | AI production/build time × (`doprogressorders.inc:222-230`) | Famine death chance/check (`unit.inc/nothing.inc:482`) | Merc rebellion chance (`nothing.inc:492`) | AI gate changes (`progresseconomicai.inc`) |
|---|---|---|---|---|---|
| 0 | Normal | 0.30 | <5/32768 | <100/32768 | Unit upgrade caps 0/0 in production and 1/2 in upgrades (`2204-2216`, `2398-2409`); no towers (`2926`); no howitzers/mortars, cannon halved (`2349-2358`); no horse-swords, armorer (except Poland after ba18), artillery upgrades, fort (`2437-2493`); tower upgrade max 2 (`3653-3662`); divers 0 (`2322-2327`) |
| 1 | Hard | 0.50 | <12/32768 | <200/32768 | Towers, howitzer/mortar, horse-swords, armorer, artillery upgrades, fort (except Ukraine) enabled; tower upgrade max 3; unit caps 2/3 in production and upgrades; divers 0; no `dragundip`, no `bricks1` (`2306`, `2450-2453`) |
| 2 | Very Hard | 0.75 | <50/32768 | <6000/32768 | Unit caps 7/7; `bricks1` (`2452`); `dragundip` 32 (`2306-2313`); divers 2 (`2324`); tower upgrade max 4 (`3656`) |
| 3 | Impossible (lobby) | 1.00 | <50/32768 | <6000/32768 | Divers 4 (`2325`); tower upgrade max 5 (`3657`); otherwise same gates as internal 2 |
| 4 | not in lobby; script-only | 1.25 | <50/32768 | <6000/32768 | Same gates as 3; divers 4; tower max 5 |

Notes:
- There are **no AI resource cheats or starting-resource bonuses per difficulty** in these scripts; starting resources come from the map setting `resourcestart` (`normal=1000`, `thousands`, `millions`), which alters `_ai_BuildMines`, trade and resource balance.
- AI pays a surcharge on unit upgrades (`food +1100`, `gold +150`, `_ai_TryUnitUpgradeEx:1463`).
- AI production orders run at the table's multiplier (`doprogressorders.inc` applies when `bai and not bhumanai`).
- Unit upgrade caps: production (`RequestUnitsProduction` `2204-2216`) easy 0/0, normal 2/3, hard+ 7/7; `MakeUpgrades` (`2398-2409`) easy 1/2, normal 2/3, hard+ 7/7.
- Tower upgrades: easy 2, normal 3, hard 4, veryhard/impossible 5, capped at 2 unless `stone200` is done (`3636-3686`).
- Famine deaths apply to hungry units (not buildings, `bnohungry`); rebellion switches mercenary units to player `gc_player_mercenaryind = gc_MaxPlayerCount-1` (`dmscript.global:776`).

### Economy AI (jobs, build order, upgrades, market, defense)

**Role model.**
- Every unit/building carries `gObjProp[country][id].airole` (`gc_ai_unit_*`).
- AI obtains `aiunit[cid][role]` → `sid`, `buildlink` from `fixedproduce` (last entry listing the produced sid wins, `ai.script:395-412`), and `accesscontrol` requirements (required buildings to build/use, `country.script:479-526`).
- `_ai_TryUnit` (`1366`) for buildings requires `_unit_CanApplyCostByID` and accesscontrol and `count < target` (houses: in-progress `< 3`); mines are diverted to `_ai_TryMine`.
- For non-buildings it requires `_unit_CanApplyCountCostByID(…, count)` (whole batch affordable) and queues an idea.
- `_ai_ProcessIdeas` executes ideas from last added to first (i.e. lowest-priority last call first), max 12 sites via `_ai_GetFreeBuildingIndex`.
- Unit ideas go to `_ai_ProduceUnits` (`3242`): selects producer buildings by `buildlink`, ignores those already holding a finite produce order, computes already-queued count with `_ai_GetUnitCountInProduce`, and orders the remainder across producers.

**Peasant job split (`_ai_ResourcesDistributionScript:1951`, `_ai_GainResourcesByPeasants:968`, `_ai_SendFreePeasantsToGainFood:707`, `_ai_FindResourceToExtract:806`).**
- `resbalance` per resource has three slots. For food slot 0 is an **absolute target count**; wood/stone slot 0 is a **percentage share**; for gold/iron/coal the three slots are **mine upgrade levels by distance** (≤30: slot 0, >30: slot 1, >60: slot 2; `ProgressMinesUpgradeByResId:993`).
- Required food = `resbalance[food][0] + (farmused div 350)*5`.
- Food target table (wood era) depends on any-faction peasant count (`_ai_GetUnitCountAnyFaction(plind, peasant)`):
  - Other nations (not Russia/Poland): `<30 → 12`, `<45 → 21`, `<85 → 27`, `<120 → 36`, else `45`.
  - Russia/Poland: `16 / 24 / 31 / 40 / 49` for the same bands.
  - Multiplier: `modifier = 1.3` for AI unless `bPikemanUpgraded` (`produced(pike)>20` and attack level ≥3 and defence level ≥3); `1` for human. `round(base*modifier)`.
  - Port's `FoodShare` uses ×1.3 until `Produced(pike)>20` with attack and defence levels ≥3 (the AI `bPikemanUpgraded` check in `GainResources`), then ×1.0.
- Wood/stone percentages in wood era: default `60/40`; Ukraine `80/20`; Algeria/Turkey at `resourcestart = normal` `50/50`, otherwise `75/25`; Russia flips from 75/25 to `60/40` once it has ≥4 17c barracks and not millions.
- Later `resbalance` changes when `centres ≥ 3` and `ba17 ≥ 2` and not millions (`peacount > 150` → food 65, wood 50, stone 50; gold/iron/coal set to 1/1/0 or 7/1/1 or 7/7/1 depending on century/18c barracks/Ukraine-Turkey-Algeria horse upgrades); with >3 centres `peacount > 250` → food 85 (and 7/1/1-style resource keys if century upgrades done); at millions: food 60, wood 15, stone 25.
- Gold/iron/coal values are only mine upgrade thresholds; peasants never gather them directly.
- `_ai_SendFreePeasantsToGainFood`: takes a mill on the player's island, finds ripe (`brised`) fields within 30 of the mill, picks one at random per batch, orders up to `count` free peasants to it.
  - If famine (`bfamine`), also pulls nearby (25 of center) non-food peasants (not in a squad) until count > `onFood*1.1`.
  - If still short and AI, pulls more non-food peasants within 25 until count > `onFood*1.1`, then leaves 4 for wood/stone and sends the rest to the same field.
- Free wood/stone split: `newWood = (onWood+onStone+free)*woodShare/100`, same for stone; sends `min(delta,10)` each, then any remaining free peasants (up to 2) to wood.
- `_ai_FindResourceToExtract`: scans the resource grid within 40 cells of center (25 in scenarios), same island, cells with `woodcount+stonecount > 4` (count × `gc_gameplay_resource_maxattackers_*`), player worker counts, score `dstfactor/(1+(freeWood/2+freeStone/2)/40)` where `dstfactor = 2+round(distance)` (human workers discounted ×2/3); then picks a random node in the best cell matching the filter (or weighted wood/stone if none).
  - This concentrates peasants and avoids overloading nodes; the port replaces it with nearest-node-to-start, a major behavioural difference.
- `_ai_SetupDevelopingStrategy` sets nation unit-choice flags once at init (see Nation roles).

**Mines and ore (`_ai_BuildMines:350`, `_ai_TryMine:1122`, `_ai_GetClosestOrePlaceWithRes` `ai.script:1954`, `_ai_ProgressMineBuilders:3143`, `_ai_FillMines:1303`, `_ai_ProgressMinesUpgradeByResId:993`, `_ai_ProgressMinesUpgrades:1035`).**
- `_ai_BuildMines` gate: `(millions and time > 10 min) or (not millions and food140 upgrade done and onFood > 11 and (onWood+onStone) > reqCount and onWood > 0 and onStone > 0)`. `reqCount` is declared but never assigned in the shipped text — likely 0, verify in DWScript `[open]`.
- `_ai_BuildHouses` requests mines in stages:
  - when `onFood>20`, centres≥2 and not Ukraine → gold 2, iron 1;
  - once `ba17≥1` → gold 2 (Europe) or 1, iron 1, coal 1 (accepting coal only if ≥300 stored, iron if ≥300, else maybe more iron when ≥1000);
  - Ukraine at total peasants >45 → 1/1/1;
  - once centres≥3: gold 7/iron 6/coal 6 if >1 stable, else 5/4/4;
  - else with academy and wood+stone>25 → 3/3/3 (AI branch; human adviser uses map mine setting rounds).
  - Ukraine adds artillery depot 3/4 when iron ≤8200/≤10000.
- `_ai_TryMine` allows only **one in-progress mine of each resource type** (`inProgressMines < 1`), checks cost, picks `_ai_GetClosestOrePlaceWithRes`: scans `orelist` (sorted by distance to center) on own island, skips ore with a building within 0.5, requires distance < `gc_ai_dist_mines_expansion` (85) from center and, if a zone path exists, top-zone track danger ≤1.
- If ore distance from center >30, AI sends a **mine settler army**:
  - takes 5 peasants within 50 of center (spiral search, includes food peasants) and up to 2 free warriors from `freewarriors`, builds a `gc_ai_armytype_peasant` squad/army with order `gc_ai_armyorder_buildmine`, stores `cid/id` in order tags.
  - `_ai_ProgressMineBuilders` walks it to the ore, finds a free construction slot, validates `_misc_CanPlaceBuilding` at the ore position, orders the peasants to build (5/5 crew), assigns non-mercenary soldiers in the squad as guards of the new mine (`_player_OrderUnitsToGuard`), disbands the army, and turns the site into a normal building project (5/5 peasants).
  - If placement is blocked it orders nearby own units to run away and retries; if the ore is occupied/target lost it finds another ore or disbands.
  - If ore is within 30 of center it places the mine immediately via the building-project path with 5/5 peasants.
- Mine upgrades: ensures no owned building is currently upgrading (`performupgrade` in order[0]); for each controlled nation tries gold, then iron, then coal: sorts mines by distance to center; required level from `resbalance[resid][0..2]`; upgrades via unique upgrade sid `eur/rus/tur + gol/iro/coa.level` (mine upgrade names have hardcoded `eur` comment in `ai.script:166-175`), one at a time.
- `_ai_FillMines`: idle mines where `inside + insidereserved < peasantabsorber + addpeasantabsorber`; fills from `freepeasant` first, then non-food gatherers (usage peasant, gainres not food, squad = -1, essential none) within 25 of center; orders all inside. There is no explicit “keep 60 %” cap in the script; port's 60 % cap is a shortcut to stop wood starvation.

**Build order and construction (`_ai_BuildHouses:2677`, `_ai_GetConstructionSite:3357`, `_ai_CallPeasantsToBuildProject:3481`, `_ai_ProcessConstruction:3553`).**
Development era starts at `food`, switches permanently to `wood` once a mill is owned.
`_ai_BuildHouses` adds ideas in this order (each `_ai_TryUnit(..., count)` is gated by cost/accesscontrol/current+in-progress count):
- Millions: store 1 first.
- Era `food`: mill 1 (if none); centre 1 if none else 2. (The same pass can run the wood block too once a mill exists.)
- Era `wood` opening: mill 1; centre 1/2; market 1; mill 1; smith 1; (Turkey/Algeria normal resources special early house); mine ideas above (no mines for Ukraine in first gold/iron block).
- Barracks 17: 3 if centres≥3, 2 if centres≥2, else 2 if cannot afford another centre else 1; centre 5 if centres≥2.
- Barracks 17 up to 8 if centres≥2 (Ukraine/Russia/Turkey/Algeria: 3 if water map and no port else 8; Russia not millions: 6); extra centre 5 for Ukraine/Algeria/Turkey.
- Scotland: centre 6 when ba18≥3, ba17 3 when ba18≥2; other nations: when ba18≥5, ba17 3 and centre 6.
- Academy 1 if ba17≥2 & centres≥2 (Ukraine/Russia need ba17≥3).
- Water map & ba17≥2 & centres≥2 & academy>0 → stable 1, artdepot 1.
- If ba17≥2 & centres≥2 & academy>0: dipcentre 1 (needs port on water map) and when dipcentre exists or its production disabled: stable 1 (4 for non-Russia Europe, 3 for Russia), artdepot 2, temple 1 (port required on water map).
- Ukraine/Turkey/Algeria with ba17≥2 & stable≥2 → artdepot 2.
- Stores: target `min(25, (onWood+onStone)/25)` (human adviser capped 10), one store order at a time, else store 1.
- Houses: after 3 minutes with a centre, if `min(population-limit, farm) - farmused < 20` → house up to 400 (only 3 sites in progress).
- If artdepot>0 → mill 2; famine → market 1 and store 1.
- Towers: AI, difficulty > easy, academy exists, `bprogressWar`, peasant count 50-75 → 1 tower, else `min(3, peasants div 75)` (never more than count+1 ordered).
- Artillery depots scale with iron: <200k & ≥7 depots → 8; <150k & ≥6 → 7; <100k & ≥5 → 6; <50k & ≥4 → 5; <20k → 4; <9k → 3.
- Ports on water maps (`bIsWaterMap: true`, scenarios `scemis10/netmis2/netmis5` force it) when artdepot>0: millions → 8, else artdepot 1→1, 2→3, 3→5, else 8.
- With port & artdepot: ferries (port+2 for artdepot 1-2, else 6), yachts (port×3 or port×2), galleys (port×2), frigates (artdepot or port), lineships (port div 2), fishboats port×6 after `boats` upgrade.
- **No walls are ever built by the AI.**

**Construction placement and crews.**
- `_ai_ProcessIdeas` converts building ideas to project slots (centre/store use `_ai_FindBestPlaceForStorehouse` scoring resource-grid cells by workers/resource count near existing stores, with `gc_ai_MinStoreHouseDist=9`; towers use `_ai_GetTowerPos`: random enemy, point on line center→enemy start at `min(60, 25 + towers*7)`; ports use `_ai_GetNewPortPos`).
- `_ai_GetConstructionSite` tries 11 random offsets around `nearX/nearZ` within increasing radius (`attemptsToStand` + 10 per pass); must be inside map, `_misc_IsCorrectIslandPosition`, `TopologyGetZoneIndex` valid, zone danger `< 1`, not on enemy territory at the exit point, `_misc_CanPlaceBuilding`.
- On success it creates the building with `_player_ConstructBuildingList` (no payment here; cost/idea already checked) and sets crew bounds: farm 2…3; others `minpeasants = builderPoints/2`, `maxpeasants = builderPoints` (if buildtime <1000 and fewer than 5 free peasants, max ×2/3).
- If no spot after 11 tries it increments `attemptsToStand` by 10 (capped map width) and retries next tick.
- `_ai_CallPeasantsToBuildProject`: takes free peasants first; if short, spiral-searches peasants near the site (or near center if site >30 from center) within 50, allowing food peasants only when wood+stone gatherers are fewer than needed; orders them to build.
- `_ai_ControlConstruction` resets when complete or when fewer workers than max on the build list.
- `_ai_RepairHouses` separately reassigns up to `max(5, builderPoints/3) - current` nearby non-food peasants to damaged buildings (own island, within 150 of center, non-wall; AI processes all damaged buildings; human adviser skips manually deleted walls).
- No fire-specific AI logic was found.

**Market/trade (`_ai_DoTrade:3006`).**
Runs only when a market exists, and at millions only after 30 min.
Uses `_res_MarketTradeResources(plHnd, from, to, amount)` per call (actual exchange rates are in `res.script`, not examined here).
- One-time initial trade flagged by `gc_ai_flag_trade_coal_once` (reset only at AI init):
  - thousands resources → Russia/Algeria coal→wood 3000, coal→stone 1500, gold→food 1500; other non-Ukraine coal→wood 3000, coal→stone 1500; Ukraine gold→wood 2500.
  - normal resources → non-Ukraine coal→food 1000; Ukraine coal→food 500.
- Recurring late-game trades (each AI tick when condition holds):
  - stone→gold 220k when stone ≤220k and gold ≥100k (non-Ukraine);
  - if gold ≥50k: wood→gold 200k when wood ≤300k, food→gold 200k when food ≤300k;
  - Europe before century: stone→gold 30k/65k on water when stone ≤ that, wood→gold 35k when wood ≤35k;
  - famine: wood→food 5000, stone→food 5000 when below 5000;
  - Ukraine/Turkey/Algeria resource trades for gold/coal/iron/food/stone to fund upgrades;
  - after 15 min: gold/iron/coal reserve targets of `(minutes div 10)*1000+1000` and stone/wood→gold/iron/coal 5000 trades; if stone ≤200k, random weighted (gold×2, iron, coal) stone→missing resource 150k, requirements up to 65k;
  - “do not starve”: when food ≥100, trades one third of the most plentiful non-food resource for food (loop from wood to coal).
- Early millions block (AI, Europe, first 10 min, market): iron→gold 600k, coal→gold 600k, stone→gold 400k when reserves <900k/500k and conditions.

**Upgrades (`_ai_MakeUpgrades:2383`, `_ai_TryUpgrade:1436`, `_ai_TryUnitUpgradeEx:1463`, `_ai_TryUnitUpgrade:1509`, `_ai_TestPowderUpgradeCondition:413`, `_ai_GetCommonNationName` `ai.script:122`).**
- Upgrade sids: `food140/food250` use common prefix `eur` (most), `rus` (Russia/Ukraine), `tur` (Turkey/Algeria); all other base sids use the nation's own sid prefix (e.g. `eng`/`aca/bla/mil/cen/sta/art/bar/ba2`).
- A single `_ai_TryUpgrade` selects buildings matching the base sid's role (`_ai_GetBuildingIdByBaseSID:1062`: aca→academy, bla→smith, mil→mill, cen→centre, sta→stable, art→artdepot, bar→ba17, ba2→ba18), checks accesscontrol and cost, and calls `_unit_MakeUpgrade` for AI; for a human adviser it fills advice lists instead of acting.
- Order in `_ai_MakeUpgrades`: builders (millions only) → food140 → reaper (if ba17≥1 and food140 done) → with academy>0:

1. whead1; AI branch:
   - if (horse upgrade not done) and Europe & ba17≥2 → stone100;
   - fields/wood/horse once pikeman attack and defence levels are ≥ `min(3,maxLevelAtt)` (or Ukraine);
   - horse done → horse-swords if difficulty>easy, stone200/stone100 if ba17≥2;
   - Europe with ba17≥2 and no horse yet → stone100.
2. bricks: for non-Ukraine AI or (difficulty>easy, horse done, Ukraine): bricks1 only if difficulty>normal; bricks2 always in that branch (so easy AI tries bricks2; port tries both regardless).
3. whead2/whead3: whead3 if whead2 done and (Europe or Ukraine), else whead2; Turkey/Algeria also whead2, and whead3 once dipcentre>0 and centres≥3.
4. fort if difficulty>easy and not Ukraine (repeated unconditionally for AI later).
5. newsteel if musk18 or grenadier attack level ≥6 and ba18>4.
6. armor1 if difficulty>easy and horse done and `_ai_DoArmor(cid)`; Poland armor1 after ba18≥1.
7. artillery: accuracy1 + artillery life if difficulty>easy and (cannon+howitzer)≥5; if century done or Ukraine/Turkey/Algeria: art5/art10 sequence (art10 then art5).
8. AI artillery unit upgrades (howitzer/cannon defence to 2) if horse done and (stone200 or stone100) and artdepot>0 (Ukraine similar).
9. Ukraine/Scotland food250; AI fort again.
10. century (`cen.1`): if century done or Scotland, and centres≥2: food250, cheapmusk, ba18 4/5/10 and stable 7/10 (Scotland has its own small counts; after 25 min 10/10), builders, armor2+baginet if ba18>2, inf18; always if centres≥2 try century itself.
11. powder upgrades if `_ai_TestPowderUpgradeCondition` (Ukraine musk17 attack≥5; Turkey/Scotland musk17 attack≥3 & count≥50; Europe with century: unique inf18/dragoon18 attack≥6 or ba18≥3; Prussia/Denmark ba18≥2): powder30→20→15→10 chained.
12. Unit grade upgrades (attack node 1, defence node 2, levels from unit upgrade lists):
    - pikemen once produced>10 (to min(max,2)); pike≥40 (20 for Algeria/Turkey) and non-Ukraine: if officer17 produced>1 to max levels, else capped 3;
    - musk17 count>20 (or millions) attack 4 / defence 3;
    - quickshot1+2 if musk17/18/dragoon17/18 produced>20;
    - archer attack if produced>35 and pike levels≥min(3,max) (defence commented out as too expensive);
    - cavalry17/18 upgrades capped by difficulty maxLevelAtt/Def and horse/food250/ba18 grade conditions (`RequestUnitsProduction:2198-2297`).
13. Naval: with port≥1: shipbuild, shipspeed if artdepot≥4, frigate/battleship if artdepot≥3; boats and fish upgrade if >20 fishboats produced.
14. Adviser-only: `CheckHumanUpgradeRecommend` for each combat role (min 36, officers/drummers 6) records upgrades 1..7 in advice list.
15. **Unit grade cost check (port deviation/assumption):** `_ai_TryUnitUpgradeEx` adds +1100 food/+150 gold for AI (only when that base cost is non-zero) and gates on `(not res>=cost)` for **all six resources ANDed**. Read literally this fires only when every resource is below cost, so something is likely a translation bug or a long-standing bug. The port uses the sane reading: every resource must cover the base price plus that AI reserve, and `World.Research` charges the base price (the reserve is a check only); verify on the original `[open]`.

**Houses/population.**
- House target is 400 with at most 3 foundations in progress, requested when after 3 min a centre exists and `min(lobby population limit, farm) - farmused < 20`.
- The lobby limit is read from `gMap.settings.additional.limit` (0→`gc_MaxObjCount`, 1..8→500..8000).
- Farms (mills) sow via `_ai_DoSeedWheat` (all mills every 60 s+3 s/player, `_unit_DoSeedWheat(mill, true)`); sim models field lifecycle already (`sim.md`).

### War AI (armies, formations, attacks, defenders, navy)

**Army types and sizes (`ai.script:489-523`, `classes.script:4775-4845`).**
- Usage → army type: peasant 7, lightinfantry 0, shooter 1, archer 11, grenadier 6, fasthorse 2, hardhorse 3, horseshooter 4, cannon 5, mortar 10, supermortar 9, weak 8, galley 12, frigate/yacht 13, battleship 14, transport 15; none if not a base object.
- `armyMinCount`: light inf 36, shooter 16, fast/hard horse 16, horse shooter 16, cannon 1, grenadier 16, peasant 16, weak 25, supermortar 4, mortar 1, archer 16, ships/transport 1.
- `defArmyMinCount` differs only light infantry = 4 (used when `defenceStage`, which defaults false and is never turned on in scripts).
- `armyMaxCount`: infantry/cav/grenadier/archer/weak/supermortar 256, cannon/mortar 36, peasant 16, ships 1.

**Squads, officers, drummers (`_ai_RequestUnitsProduction` 2104-2195, `_ai_TryCreateOfficerSquad:3756`, `_ai_CreateOfficerSquad:3595`, `_ai_CreateMinimalArmy:581`, `_ai_ArmyAddSquad:660`).**
- Officer demand: `numOfficers = pikeCount div 36` (if 0 and pikeCount>28 → 1), also `numOfficers18 = inf18Count div 36`.
- For AI non-Ukraine with academy>0 and gold not >300: produce drummer17 then officer17 while either count < numOfficers; same for 18c drummer/officer. Produced counts use `_ai_GetCountProduced`. (Human adviser can request 1 of each via its `bproduceofficers` flag.)
- `_ai_CreateMinimalArmy` groups a list of free units of one army type into squads of up to `armyMaxCount[type]`, creates army spec via `_ai_GetUnitArmySpec`, calls `_player_SetSquadFormation`.
- `_ai_ArmyAddSquad` merges squads, re-splits units by type, appends to existing squads under max count, calls `_squad_SetCustomFormation` on full/new squads.
- `_ai_TryCreateOfficerSquad` refreshes `avUnits` (all true), then for each nation with both first-idle `officer17` and `drummer17` (and separately 18) calls `_ai_CreateOfficerSquad`:
  - picks the most compact officer formation type (min width+height among formations with a mask), marks all units listed by the officer as unavailable;
  - counts matching units in `agressors` for that nation, picks the unit type with the largest count, picks the largest formation mask whose `countUnits` fits that count (iterating masks from high to low);
  - takes that many units out of `agressors`, creates an army with `_player_WriteSquadNew(formInd, officer, drummer, units)` (officer and drummer in formation cells), army type from usage, and orders the army to move to the player's centre.
- `gc_ai_OfficerWaitTime = 20` s appears unused in the scripts.

**Production requests (`_ai_RequestUnitsProduction:2085`).**
Runs for each controlled nation when `food140` is done (or for human always). Roles are per-nation; `fixedproduce` determines producer.
- Peasants: if any-faction peasants <400 or own peasants <30: AI with food >700 tries `centerCount*2` (`numpeasants`), otherwise tries 1. Human uses adviser flags.
- Priest: tries 1 if available.
- Officers/drummers as above for non-Ukraine; Ukraine has a separate infantry line: tries `musk17` by `barracksCount*2`, upgrades musk17 attack toward 7, and quickshot1; no officer/drummer production for Ukraine.
- 17c infantry (non-Ukraine): if `pikemanCount ≥ 36*4` or Algeria:
  - Algeria → pikeman by `barCount`, plus archers up to `farmused div 3` on land or `div 5` on water.
  - Else if pike ≥144: if pike ≤ `36*7 + gc_ai_max_guards` (=372) try 1 musk17 and `barCount` pikemen, else musk17 by `barCount`.
  - Else pike by `barCount`. `barCount = ba17Count*2`.
- Officer upgrade: with academy and pike attack/defence≥3 and officer17 count>9, upgrade officer17 attack/defence to 2.
- 17c cavalry: for Europe before century is done, or any non-Europe, try `cav17unit` by `stableCount*2`.
  - Cav17 unit chosen by `_ai_GetCav17Unit` (reiter normally; dragoon17 for Europe with `drag_cav17` flag; unique cav17 for ukr/aus/pol/rus/tur with `uniq_cav17`).
  - Upgrades: if produced>5, dragoon17 attack to min(3,maxLevelAtt); reiter attack/defence to min(3,maxLevelAtt-1); after horse upgrade: dragoon17 attack maxLevelAtt / defence 1; reiter attack/defence to min(3/max-1, min(5/max-1)); unique attack/defence to max; non-Europe 7/7.
- 18c: Scotland always produces inf18 by `ba18Count*2`, upgrades inf18 once count>40.
- Other nations once century done: cav18 by `stableCount*2`, inf18 by `ba18Count*2`; if inf18>40 and food250 done upgrades inf18 (unique inf18 defence capped 1, others max) and cav18 (>40, ba18 count graded, food250) upgrades attack max and defence (dragoon18 2, others max); also drummer18/officer18 while below `numOfficers18`. Unit choices by `_ai_GetInf18Unit`/`_ai_GetCav18Unit`.
- Mercenaries (`gc_ai_unit_*dip`, trained at the diplomatic centre via `fixedproduce` `country.script:3010-3017`):
  - if Ukraine and (guardsCount>0 or guardsTotal>0) and guards<120 → `light_dip` 5;
  - if not millions: difficulty>normal → `dragundip` 32 if gold≤3600 and count=0;
  - if gold≤1000 and grendip<16 (unless Algeria has archers<16) → `archer` 36 and `grendip` 36;
  - if cossackdip<6 → divers count = 0 normal, 2 hard, 4 veryhard, 4 impossible (+ existing diver armies) × 10 `cossackdip` orders;
  - at millions: if dragundip=0 → 200 (Europe), 800 (Ukraine), 600 (others).
  - `round_dip` is unused by AI.
- Artillery: `num_depo` = depots any faction; `cannon_count = clamp(depots*6, 6, 30)`; difficulty>easy adds howitzer clamp(depots*2,2,8) and mortar clamp(depots*8,8,40), else cannon_count halved.
- If depots>1: order mortars `min(myDepots, mortar_target - current - alreadyOrdered)`, cannons `min(myDepots*2, cannon_target - current - ordered)`, howitzers `min(2, howitzer_target - current - ordered)`, tracked per tick with local ordered counters.

**Armies: create, move, battle (`progresswarai.inc`, `ai.script`).**
- `_ai_SmartGamer:3013`: if nearest enemy land army is within `cMobilizationMinDist = 50` (scan-grid distance via `_ai_EnemyDistToCenter:2986`) move every `freewarriors` and `defenders` into `agressors`.
- If `landBattle` (always true): `_ai_CheckMinArmyCreationAbility(agressors, checkMin=true, essential=true, avail=true)` picks the **first army type** (0..15 order) whose count is ≥ its min; `_ai_CreateMinimalArmy` takes up to max; `_ai_ArmyAlign`; `_ai_ArmyMakeBattle` (water → `makewaterbattle`, land → `makebattle`).
- If `waterBattle`: `_ai_CreateWaterArmies` turns each player water squad (not fisher) without an army into an army with spec from its first unit and aligns it.
- If `makeDiversion`: `_ai_CheckDiversants`.
- `_ai_SendAgressors:3560`: once per game (`agressorsSent==0`, not peace mode), if `agressors` count ≥5, creates a 5-unit army with spec `agressor` and order `agressor`; `_ai_ArmyAgressorLink:3462` sends it through nearest enemy zone (`_ai_FindNearestEnemyZone(..., defence=true)`) and fights on arrival.
- `_ai_ExecuteArmies` marks the default order for transport-capable first squad as `transport`, others `makebattle`.

**Officer squad army orders (`_ai_ExecuteArmies:4069`).**
- Default `makebattle` — if enemies exist and not peace mode, `_ai_CheckArmyBitva(pArmy, true, x, z)` checks enemy armies within scan-grid `gc_ai_ArmyBattleDist=4` (2 for grenadier spec) and compares forces (force = sum `gObjProp.aiforce`; if army unit count >200 or force>3800 → force 100000; if enemy near own center <10 scan cells → ×8, <25 → ×2).
- If in range → `_ai_ArmyBitva` sets all units `bSearchEnemy`, order `bitva`, last battle time, and `_ai_ArmyBitvaLinkExt`:
  - non-artillery/non-priest/non-archer/non-grenadier units get victim orders from current target or `_unit_DoSearchVictim`;
  - if any chose a capturable target, mode=1 capture target else mode=0 attack-move to average target position;
  - archers then receive `_ai_ArmyHandleArchers` best-victim orders (weighted grid 20×20 cells of resolution 2, buildings/towers/mines/centres weighted, distance-divided, within graph distance 80 of the army's zone; radius 18×`gc_ai_ArcherGridFactor=0.3`=5.4 initially and 1,000,000 during battle).
- If no enemy in range: check wall attack target (`_ai_ArmyCheckWallAttack`); when all units idle (`moveCount=0`) and not all attacking (`attackCount<unitCount`), run `_ai_ArmyMakeLandBattleLink(..., active=not peace, findWall=true)`.
- `bitva` order: if idle and no attackers, `_ai_ArmyBitvaLinkExt` re-targets; else every `gc_ai_BitvaInterval=8` s `_ai_ArmyBitvaProgress` re-checks battle (`_ai_CheckArmyBitva(..., checkArt=false)`), canceling orders if no enemy.
- `attackwall`: `_ai_ArmyAttackWallLink` (see siege).
- `makewaterbattle`: same idea against water enemy zones.
- `buildmine`: `_ai_ProgressMineBuilders`.
- `sabotage`: `_ai_ArmyDiversiaLink`.
- `agressor`: `_ai_ArmyAgressorLink`.
- `transport`: `_ai_ArmyTransportLink`.
- In peace mode land armies return to the area around own center.

**Land target selection (`_ai_ArmyMakeLandBattleLink:2220`).**
- After archer victim test (`_ai_ArmyHandleArchers`; if target is a non-building → `_ai_ArmyBitva` immediately), classifies squads as cannon/mortar/supermortar.
- Aligns army (`_ai_ArmyAlign` updates `fTopZone` when the army has drifted less than 3 zones or all units attack).
- Attempts merge with same-spec, non-special, non-mine-builder armies within `gc_ai_MergeArmyDist=3` zone-graph distance (or records nearest larger army zone for artillery-only).
- Computes `myForce`; finds enemy army groups within 7 scan cells (3 for grenadier) accumulating `enForce` and remembering strongest.
- If `enForce > myForce` and enemy exists, not artillery-only: **retreat** — mark city center zone and any zones farther from the threat than the army, pick nearest marked zone (prefer own other army, else city), path to it via `_ai_TopZonePathLerp(..., gc_ai_ApproachDist)`, move there.
- Otherwise if active:
  - artillery-only armies head toward the nearest friendly army zone (`nearArmyZone`);
  - grenadier spec: if walls found mark wall target; if no wall, pick `_ai_GetBestVictimForArchers(..., radius 10)` and order all units to attack it locked; if no victim, `_ai_GetNextGreCell` or nearest enemy zone with minForce 30;
  - other armies: destination zone = nearest zone holding an enemy army with force≥30 (or any artillery) that artillery can range-search (`_unit_SearchEnemyLongRangeArtillery`), else fallback scan-grid scan for nearest enemy capturable/unbuilt building/land non-wall unit and path from own zone, else nearest wall reachable through wall clusters (`_ai_FindNearestWall`, checking `_unit_CanKillIncludeAttMask` for weak/hard walls and wall builder points);
  - if still none, army may clear orders and if danger>2 (`_ai_GetArmyDanger` samples enemy tower danger map at 5 points via brush placement) move to safest adjacent zone (`_ai_SendToMostSafePosition`, neighbor within `gc_ai_SafePositionDist=3` with lower danger);
  - otherwise if next zone differs and next-zone danger >2 for non-artillery with 1/8 chance per tick align and wait, else move to next zone center;
  - if danger at current location >1, send to most safe position;
  - in the same zone as a wall, order all units to attack the wall.
- Source comments note a disabled `_ai_GetTopDanger` safety check (a bug made it always false) and a disabled artillery-target routine.

**Topology zones.** They are the core of navigation.
- `_ai_GetNextZone(stZone, endZone, water, reduce)` uses `TopologyGetZonesPath` plus `_misc_TopZonePathLerp(endZone, approachDist, flip=true)` and `gc_ai_ApproachDist = 2 × TopologyGetZoneSize` (water: `2 × 2 × zoneSize`).
- `_ai_GetNextSafeZone` uses per-player topology danger path.
- `_ai_Align` and `_ai_SetArmyPosition` use stretch-brush groups (`ProcessPlayerSLogicFrmRotate`) to place squads in a grid (`gc_ai_army_offsetcol/row = 6`) around the army position (`ai.script:623-761`).

**Walls (`_ai_ArmyAttackWallLink:3961`, `_ai_FindNearestWall:1391`).**
- AI only attacks walls, never builds them.
- If the army is non-artillery or has no artillery, marks `approach=true`; otherwise compares each artillery piece's distance to wall against `minattackradius + (maxR-minR)*artDistFactor`.
- If in range it waits while any gun has attack delay ≤1, and after 3 s without firing moves non-artillery squads to the artillery centroid.
- If approaching, `_ai_CheckArmyWallAttack` checks target still wall and orders wall attack; otherwise step through zones toward wall zone (`_ai_GetNextZone(..., reduce=true)`); `_ai_ArmyAttackWallLink` is invoked from `attackwall` order after `_ai_FindNearestWall` sets order target wall + zone.

**Defenders, guards, aggressors, diversions (`_ai_ProgressDefenders:3351`, `_unit_AddToAIData:3601`, `_ai_CheckDiversants:2953`, `_ai_ArmyDiversiaLink:2781`).**
- On unit creation `_unit_AddToAIData` (non-building, non-peasant, AI or adviser) classifies units:
  - light_dip → defenders;
  - mortar/cannon/fasthorse/archer/supermortar/mcannon → aggressors;
  - hardhorse/shooter/grenadier/horseshooter → defenders if guardsCount>0 and guards<120 else aggressors (AI);
  - priest or (freewarriors>15 and guards>120) → aggressors;
  - other land units: AI random `RandomExt < 1/10000` and freewarriors<20 → freewarriors, else `RandomExt < 1/6000` and guards<120 → defenders, else aggressors.
- Buildings flagged `bCapture` become protected buildings with priorities (centre 3, mill/store/market/smith/mines 2, academy/artdepot/house 1, default 1).
- `_ai_ProgressDefenders` runs every AI tick:
  - counts undefended protected buildings and guardsTotal, picks the building with max `priority*2 - defenders.Count`;
  - assigns `min(priority - defenders.Count, defenders.Count)` from `defenders` (or if none and `freewarriors > 5`, takes freewarriors) with `_player_OrderUnitsToGuard(plHnd, list, building, true)`;
  - guards are removed on death (`_unit_RemoveFromAIData`), new mines get guard orders from their settler army.
  - This is a guard-at-building behaviour, not patrol routes.
- Diversions:
  - `_ai_CheckDiversants` counts existing fast-horse units in `agressors`; if fewer than 2 diver armies and count > `gAIConst.maxDivers[aCount]` (5, 8, 12) creates a fast-horse army, spec `sabotage`, `_ai_ArmyDiversia`.
  - `_ai_ArmyDiversiaLink` avoids enemy armies stronger than itself within 30, looks for a nearby weaker enemy within 400, searches enemy units in a cell radius 4, routes along safe zones, attacks if found; otherwise picks nearest enemy land army >6 within 40 and retreats to the neighbour zone farthest (longest path) from that army.
  - The `_ai_CheckDiversants` `count` variable is uninitialised before increment in the shipped text `[open]`.

**Artillery/siege.**
- Cannon army type 5, mortar 10, supermortar 9; artillery-only armies advance via nearArmyZone.
- Artillery units are excluded from direct victim orders (they pick targets by `_unit_SearchEnemyLongRangeArtillery`/normal search).
- Wall attack logic moves the army into weapon range and lets artillery fire; `_ai_ArmyMakeLandBattleLink` disables retreat checks for cannon/mortar while bombarding.
- `_ai_GetArtilleryEnemyZone` exists but is commented out/unused; `_unit_ResetArtParams` called after wall destruction.

**Naval and landings (`_ai_CreateWaterArmies:844`, `_ai_ArmyMakeWaterBattleLink:2707`, `_ai_ArmyTransportLink:3776`, `_ai_TransportPickArmy:149`, `_ai_TransportLandUnits:97`, `_ai_FindMoorPosition` `ai.script:2507`).**
- Water squads (non-fisher) become armies; water battle merges same-spec water armies within `gc_ai_MergeWaterArmyDist=5` zone distance, otherwise heads to nearest enemy water army zone (force≥30, else any force), following water zone path.
- Transports (ferry has `transport > 0`; spec `transport`): `_ai_ArmyTransportLink` state machine:
  - `findunits`: nearest own port, test landing brush position (`_ai_TestArmyBrushPosition`), moor there or `_ai_FindMoorPosition` (10 random points radius 7);
  - `moor`: avoid another transport already loading within 2 tiles (10 tries radius 10);
  - `loadunits`: when transport has a rally point, empty → `_ai_TransportPickArmy` selects a non-water, non-peasant army on the island of the transport rally point that fits capacity, disbands its squads (officers/drummers/peasants left over to agressors), orders picked units inside; loaded → `_ai_TransportLandUnits(trHnd, island)` chooses the nearest enemy land army position not on the current island whose brush landing test passes, sets it as the destination, state `landunits`;
  - on arrival at destination and idle, unloads units (sets them outside), creates a new army from them with `fActive=false`, then transport state `unloadunits` → when empty schedules `SailToDestroy`, waits in `waitdestroy` (or `destroy` order to sail and die).
- Transport link is only entered when an army's first squad unit has `transport > 0` and default order applies (`_ai_ExecuteArmies` tail).
- AI needs ports (water map + artdepot) to build ferries/ships; ship counts in BuildHouses above.

**Difficulty aggression.** None in war pass; difficulty only changes available techs/units (armor, artillery upgrades, howitzers/mortars, mercenaries, diversions, towers), production speed (0.3..1.25), famine and rebellion.

**Adviser (human assistant).**
- When a player is not a `bai` robot but the human has the adviser enabled (`Progress` executes `ProgressAI` for such players too), the same economic routines run in advice mode.
- `_ai_TryUnit`/`_ai_TryUpgrade`/`_ai_TryUnitUpgradeEx` add building/upgrade ids to `playeradviser.buildings/upgradeseconomy/upgradesmilitary` instead of paying; `_ai_ProcessIdeas` checks build ideas for `bconstruct` flag; `_ai_ProcessConstruction`/`_ai_CallPeasantsToBuildProject`/`_ai_RepairHouses` can order peasants if adviser flags allow; production gates use `bproducepeasants` etc.
- `ProgressWarAI` for non-AI only calls `_ai_ProgressDefenders` when `bquartermaster and bsetupguards`.
- Human-local `difficulty` is forced to impossible (`progresseconomicai.inc:41-45`), and `gbool_gui_recheckadviseradvice` triggers an immediate economy pass.
- The port does not implement the adviser.

### Nation roles and mercenaries

**24 nations** (`country.script`, ids in `progresseconomicai.inc:10-35`): 0 aus Austria, 1 fra France, 2 eng England, 3 spa Spain, 4 rus Russia, 5 ukr Ukraine, 6 pol Poland, 7 swe Sweden, 8 pru Prussia, 9 ven Venice, 10 tur Turkey, 11 alg Algeria, 12 mis (not playable), 13 net Netherlands, 14 den Denmark, 15 por Portugal, 16 pie Piedmont, 17 sax Saxony, 18 bav Bavaria, 19 hun Hungary, 20 swi Switzerland, 21 sco Scotland, 22 tat, 23 lit.

**Role map.**
- Every nation's `members` array is paired with `membersairole` via `_country_AddMember(..., airole)` (`country.script:326-332`); building/unit properties then carry `airole`.
- AI builds `aiunit[cid][role] = member id` in `_ai_InitInitialLists` (`ai.script:428-466`) — note the loop overwrites, so the **last** member with a role wins (the port keeps the first; check duplicates).
- `fixedproduce` gives the producer building; `accesscontrol` gives required buildings.
- Roles (`gc_ai_unit_*`, `dmscript.global:341-398`):
  - 0 none, 1 peasant, 2 boat, 3 centre, 4 mill, 5 ba17, 6 ba18, 7 store, 8 academy, 9 stable, 10 diplomat centre, 11 artillery depot, 12 market, 13 tower, 14 smith, 15 temple, 16 port, 17 house;
  - 18/19/20 gold/iron/coal mine, 21 officer17, 22 drummer17, 23 infantry17, 24 grendip, 25 musk17, 26 reiter, 27 cuirassier, 28 grenadier, 29 musk18, 30 cannon, 31 howitzer, 32 mortar, 33 cossackdip, 34 archer, 35 dragundip, 36 priest, 37 mbarrel (unused), 38 dragoon18, 39 frigate, 40 galley, 41 yacht, 42 lineship, 43 ferry;
  - 44–47 unique infantry/cavalry 17/18c, 48 hussar, 49 dragoon17, 50 officer18, 51 drummer18, 52 light_dip, 53 round_dip, 54 pikeman18.
- Common buildings/units are shared through common sids (`eurmil`, `eursto`, `eurmar`, `eurpor`, `eurgol`, `euriro`, `eurcoa`, `eurtow`, etc.); unique units per nation are assigned to roles 44–47/48/49/etc. in `country.script:2654-2909` (e.g. Austria lightinfantry uniq_inf17, pandur uniq_inf18, croat uniq_cav17; France chasseur/kingmusketeer; England highlander; Poland wingedhussar as reiter + reiterpol as uniq_cav17 + special cav18 fallback; Sweden hackapell; Prussia hussar forced; Russia/Ukraine/Turkey/Algeria exceptions below).
- Mercenary diplomatic units exist on every nation: `lightinfantrydip` (52), `roundshierdip` (53), `grenadierdip` (24), `archerdip` (34; none for Algeria), `cossacksichdip` (33), `dragoon18dip` (35); produced at `csid+'dip'` with access requirements centre+academy (`country.script:3010-3017`).
- `bmercenary` units rebel to the mercenary player when the player is in rebellion (`unit.inc/nothing.inc:487-497`); map option `expensivemercs` multiplies mercenary price ×3 (`docs/ui/lobby.md`).

**Nation predicates and differences (`progresseconomicai.inc:313-438` and elsewhere).**
- `_ai_NationIsEurope`: true except ukr, tur, alg, sco.
- `_ai_DoArmor`: false for ukr, tur, alg, sco, pol (Poland arms later with ba18).
- `_ai_DoTowers`: list aus/fra/eng/spa/rus/swe/pru/ven/pol/tur/alg/den/net — function is defined but no caller was found (`[open]`/dead code); `_ai_EnemyHasNoArmor` likewise unused.
- `_ai_BuildBarracks17`: true for ukr, rus, tur, alg (uses extra barracks thresholds).
- `_ai_GetInf17Unit`: base infantry17; Algeria (flag uniq_inf17 or water map) and Austria/Turkey (flag and not water) substitute uniq_inf17.
- `_ai_GetCav17Unit`: reiter; Europe with `drag_cav17` → dragoon17; ukr/aus/pol/rus/tur with `uniq_cav17` → uniq_cav17.
- `_ai_GetInf18Unit`: musk18; `grenadier` flag → grenadier; aus/fra/eng/sco with `uniq_inf18` → uniq_inf18; Prussia always musk18.
- `_ai_GetCav18Unit`: dragoon18; `cuirassiers` flag → cuirassier; `hussar` flag → hussar; Prussia always hussar; Poland: if cav17 is reiter and hussar/cuirassier flags → reiter.
- `_ai_TestPowderUpgradeCondition`: Ukraine musk17 attack level ≥5; Turkey/Scotland musk17 attack ≥3 and count ≥50; Europe with century done: requires uniq_inf18/dragoon18 attack ≥6 where those units are used, or ba18≥3 otherwise (Prussia/Denmark need ba18≥2).
- **Ukraine**: no mines in the first onFood>20 block; special mines at total peasants>45; no officers/drummers; separate musketeer production + quick-shot upgrade; food250; mine/artillery depot/iron thresholds; market resource trades; powder at attack 5; no 17c cavalry for Europe rule is irrelevant (non-Europe).
- **Turkey/Algeria**: non-Europe; normal-resources wood/stone 50/50 (else 75/25); extra centre 5; stable 5 and artdepot 2 after 2 ba17; early house special; whead3 after diplomatic centre and 3 centres; powder/Turkey special; Algeria archer/pikeman production branch (`pikeman` + archers up to farmused/3 or /5 instead of musketeers); Algeria water-map uniq_inf17 and no archerdip role.
- **Russia/Poland**: separate food table 16/24/31/40/49; Russia wood 60/40 after 4 ba17 (not millions); academy needs 3 ba17; stable 3 not 4; artillery depot thresholds; Poland armor1 only after ba18; special cav18 reiter logic.
- **Scotland**: non-Europe; uniq_inf17/18 roles (archersco musk18 role, swordsman uniq_inf18); no galley; always inf18 line; centre/ba17 timing by ba18; century branch with 4 ba18/7 stable before 25 min; food250; powder condition Turkey-like.
- **Prussia/Denmark**: powder condition via ba18≥2; Prussia fixed hussar/musk18.
- **All**: mercenary roles and common upgrade prefix `eur`/`rus`/`tur` (`_ai_GetCommonNationName`, `ai.script:122-164`; `country.script:2646-2652`). Port implements only the European/British-like path; the common upgrade prefix (`eur`, `rus`, `tur`) is chosen per nation for the mill's food140 (`EconomyAi.CommonName`), which Russia needs to start unit production.

## Port status and ordered backlog

Port files: `src/Hussars.AI/ProgressAi.cs` (wraps EconomyAi+WarAi, `ThinkIfDue(World.Time)` every 2.4 game seconds with per-player stagger), `EconomyAi.cs` (~950 lines), `WarAi.cs`, `AiNation.cs` (strategy flags/roles/ore spots), `AiDifficulty.cs` (internal levels; `ProgressAi` sets `PlayerState.Difficulty`/`ProductionFactor` from them and passes them to `EconomyAi`); `SkirmishSession.cs` creates one `ProgressAi` per non-human with the `AiNation` and upgrade table of that player's nation (2026-12-16, launcher slices), calling `ThinkIfDue(World.Time)` every tick; teams are respected through `World.AreAllies`; `StarterBot.cs` was deleted (2026-12-16); `GameCommand.cs` also uses ProgressAi; the common upgrade prefix (`eur`/`rus`/`tur`, `_ai_GetCommonNationName`) is resolved per nation in `EconomyAi.UpgradeId` for `mil.1/mil.2`; `EconomyAi` takes optional `waterMap`, `seed` (callers `SkirmishSession` and headless `GameCommand` now pass the map water flag and lobby seed through `ProgressAi`; default 0 for direct tests) and optional `AiStrategyFlags` override for tests. Tests: `SkirmishTests.cs`, `EconomyAiTests.cs`, `AiWarTests.cs`, `AiTradeTowerTests.cs`, `AiEconomyDepthTests.cs` (upgrade sequence, nation predicates/build branches/unit choices, remaining trade blocks), `AiUnitUpgradeTests.cs` (unit-grade cost/reserve, difficulty caps, count gates, links/no-spam, fields/wood/horse gate, cav17/18c/officer/Ukraine/artillery grades and production priority), `AiStrategyTests.cs` (deterministic per-player flag rolls and rates, every `Inf17Role`/`Cav17Role`/`Inf18Role`/`Cav18Role` flag/nation/water branch, injected flags in production, mercenary/diver difficulty and Millions gates). Latest port batch (2026-12-16): `_ai_MakeUpgrades` sequence (builders, food140, reaper, whead1-3, fields/wood/horse, stone100/200, horse-swords, bricks1/2, fort, newsteel, armor1/2, artillery accuracy/life/range, cheapmusk, inf18, century, powder chain) plus unit-grade research (`_ai_TryUnitUpgrade`/`_ai_TryUnitUpgradeEx`) deriving the per-nation attack/defence id chains from `UpgradeTable` (`cid+bar/sta/ba2/art.unit.node.level`), starting the next grade on a free finished place building via `CanResearch`; MakeUpgrades pike produced>10 caps, pike ≥40 (20 alg/tur) officer17>1 branch, musk17 >20/non-Ukraine or millions, quickshot1/2 (`aca.31/.33`), archer attack, artillery howitzer/cannon defence; RequestUnitsProduction officer17 grade, Ukraine musk attack + quickshot1, cav17 Reiter/UniqCav17 grades (difficulty 0/0, 2/3, 7/7; horse/food250/count gates), 18c infantry/cavalry grades (Scotland/century/food250/ba18/count); the non-Ukraine fields/wood/horse gate now opens once pike attack/defence reach `min(3, MaxLevelAtt)`; `FoodShare` drops from ×1.3 to ×1.0 after pike produced>20 and grades ≥3; nation predicates and Ukraine/Turkey/Algeria/Russia/Scotland build and unit-choice branches; remaining `_ai_DoTrade` blocks. Strategy flags batch (2026-12-17): `_ai_SetupDevelopingStrategy` rolls are deterministic per (seed, player) via `AiStrategyFlags.Roll` and injected via the optional `EconomyAi` constructor arguments; `Inf17Role`/`Cav17Role`/`Inf18Role`/`Cav18Role` implement the original flag/nation/water predicates; `RequestUnitsProduction` now has the mercenary/diver difficulty gates and Millions dragun-dip demand. Shortcuts are marked `shortcut:` in `EconomyAi.cs`/`AiNation.cs` (unit-grade cost reading deviation from the literal inverted AND, strategy rolls use a private deterministic SimRandom keyed by (map seed, player), Ukraine light_dip guard gate and sabotage-army count omitted, one gold trade per resource per 1 s pass, deterministic weighted stone target instead of `RandomExt`, original's duplicate unconditional AI fort call kept gated, ports/naval upgrades not ported).

| Order | System | Original routines / constants | Current port status | Next step |
|---|---|---|---|---|
| 1 | Scheduler & state | `progressai.inc:6` 2.4 s timer, per-player 0.25 s offset; `TAiData` fields; enemy-info tick 200 | `ProgressAi.ThinkIfDue(World.Time)` runs every 2.4 game seconds (`ThinkInterval`, `gc_global_TimeProgressAI = 0.03*16*5`) with first due `player*0.25 + 2.4` (`FirstThinkTime`, `player.script:140`), deterministic `NextThink` from game time (pause/replay/speed safe, no double think; direct `Think()` kept for tests); `SkirmishSession.Tick` and headless `GameCommand` call it every tick; the 0.25 s stagger keeps players 0..7 distinct so the original's simultaneous-trigger skip is a `shortcut:` no-op; tests `AiScheduleTests` cover interval/stagger, first offset, no double think and two-player determinism; new baseline seed 1 20-min checksum `a0b90fa3d166b5c9` (old recorded baseline `9eb38adae040d7b4`). Still no shared AI state/`TAiData` object, no enemy census, every bot shares seed order | Add shared AI state/difficulty; then add `_ai_CheckProcessEnemyInfo` |
| 2 | Difficulty levels | `dmscript.global:781-786`; `doprogressorders.inc:222-230`; `nothing.inc:482,492`; econ gates 2204-2926, 3636-3686 | Per-bot level in `SkirmishOptions`, production multiplier, bricks1/fort/armor/artillery-upgrade gates and easy-artillery cap in economy upgrades done; unit-grade caps done (MakeUpgrades easy 1/2, normal 2/3, hard+ 7/7; RequestUnitsProduction easy 0/0, normal 2/3, hard+ 7/7; musk fixed 4/3; cav17/18c horse/food250/count gates and artillery defence cap 2); tower/difficulty caps done; mercenary/diver production gates done in `RequestUnitsProduction` (Hard+ dragundip 32 at gold≤3600; gold≤1000 archer/grendip 36 with Algeria archer<16 gate; divers Normal/Easy 0, Hard 2, VeryHard/Impossible 4 ×10 cossackdip; Millions dragundip 200 Europe/800 ukr/600 others; tests `AiStrategyTests.MercenaryProductionFollowsDifficultyAndMillionsGates`); shortcuts: Ukraine light_dip guard gate and existing sabotage-army count omitted. Famine/rebellion odds belong to Sim, not AI (needed World hooks: `World` currently hardcodes famine `FamineChance=5` instead of easy 5 / normal 12 / hard+ 50 out of 32768 using `PlayerState.Difficulty`, and has no mercenary rebellion ownership switch for easy 100 / normal 200 / hard+ 6000) | Apply remaining Ukraine guards hook if defenders/armies are ported; preserve lobby label→internal shift or fix it deliberately |
| 3 | Nation data & roles | `country.script:326-332, 2654-3116`; `ai.script:395-466`; `AiNation.FromScript` | Reads members/membersairole/fixedproduce/accesscontrol per player nation; last member with a role wins, as `_ai_InitInitialLists` (Spain: `pikemanspa`, not the disabled `pikeman`); role constants now cover mercs 24/33/35/52/53, uniq 44-47 and ships 39-43; `EconomyAi` has `NationIsEurope`, `DoArmor`, `BuildBarracks17` and the unit-choice helpers; `WarAi` classifies unique infantry/cavalry roles; `_ai_SetupDevelopingStrategy` flags rolled deterministically per (seed, player) by `AiStrategyFlags.Roll` with the original rates (economic_exp 10%, uniq_inf17 40%, uniq_cav17 30% / drag_cav17 20%, uniq_inf18 40% / Scotland 20% grenadier, hussar 30% / cuirassiers 30%) and overridable for tests; `Inf17Role`/`Cav17Role`/`Inf18Role`/`Cav18Role` map flags/nation/water and Prussia/Poland rules (`AiStrategyTests` covers every branch); default seed/player 1 rolls all flags off so existing callers keep standard roles | Done: last-wins role map, per-nation `AiNation`, nation id from the centre sid, predicates, unique/marine role constants, Ukraine/Turkey/Algeria unit and build branches, 18c production, cavalry-17 post-century stop for Europe, rolled strategy flags and reachable Dragoon17/unique/Scotland/Prussia/Poland unit choices. Next: port remaining mercenary/naval roles and Scotland/Prussia/Denmark details |
| 4 | Peasant split & resource balance | `_ai_ResourcesDistributionScript:1951`, `_ai_GainResourcesByPeasants:968`, `_ai_SendFreePeasantsToGainFood:707`, `_ai_FindResourceToExtract:806`, `_ai_CalculateCurrentResourceCollection:680` | FoodShare with the Rus/Pol table (16/24/31/40/49) and the others (12/21/27/36/45), ×1.3 until pike produced>20 and attack/defence grades ≥3 then ×1.0; wood/stone per nation (ukr 80/20, tur/alg 50/50 on Normal resources else 75/25, rus 75/25 then 60/40 from 4 barracks17 unless Millions, others 60/40); fields within 30 of mill; famine pulls nearby; no dynamic `resbalance` beyond these, no grid congestion search, no exact 4-peasant food keep, no `onFood*1.1` famine rule | Port `ResourcesDistributionScript` tables/triggers and `FindResourceToExtract` cell score; fix food/gold/stone saturation; keep 60 % wood guard only as explicit `shortcut:` until covered |
| 5 | Build order, ideas, construction | `_ai_TryUnit:1366`, `_ai_ProcessIdeas:3268`, `_ai_ProduceUnits:3242`, `_ai_BuildHouses:2677`, `_ai_MainConstructionIdeasScript:3165`, `_ai_GetConstructionSite:3357`, `_ai_CallPeasantsToBuildProject:3481`, `_ai_ProcessConstruction:3553` | Ported wood-era ideas worked last-to-first, 12 sites, spiral placement, CrewSize 4, basic produce affordability, `_ai_RepairHouses` (see 15); now also the nation branches: Ukraine skips the first mines block and gets the >45-peasant 1/1/1 special mines; Turkey/Algeria early house on Normal resources; `BuildBarracks17` block (3 on water with no port else 8, Russia 6 at Millions, stable 5 for ukr/tur/alg); extra academy threshold for ukr/rus; stable targets 4/3 for non-Russia Europe/Russia, artdepot 2 for ukr/tur/alg and Ukraine iron scaling; Scotland/ba18 centre/barracks branches; water-map stable1/artdepot1/dipcentre/temple gates. Still no ports/ship ideas, storehouse placement/topology site checks, crew min-max/farm 2-3, ControlConstruction, and mine gold/iron/coal resource thresholds stay simplified (Europe gold 2 vs non-Europe 1 only) | Port `_ai_GetConstructionSite` placement rules (island/zone danger/CanPlace), crew bounds from builder points (farm 2-3, min builderCount/2, max scaled by buildtime), storehouse placement, ports/ships |
| 6 | Upgrades & unit upgrades | `_ai_MakeUpgrades:2383`, `_ai_TryUpgrade:1436`, `_ai_TryUnitUpgradeEx:1463`, `_ai_TryUnitUpgrade:1509`, `_ai_TestPowderUpgradeCondition:413`, `ai.script:166-393` | `_ai_MakeUpgrades` sequence ported to `World.Research`: builders, food140, reaper, whead1, fields/wood/horse gate (pike levels ≥ min(3, MaxLevelAtt), opens once unit grades exist), horse-swords, stone100/200, bricks1/2, whead2/3, fort, newsteel, armor1, artillery accuracy/life/range + art10/art5, century/post-century food250/cheapmusk/inf18/armor2/baginet, powder30→15→20→10 chain, plus AI artillery howitzer/cannon defence to 2; unit-grade research now ported (`_ai_TryUnitUpgrade`/`_ai_TryUnitUpgradeEx`): derives per-nation attack/defence id chains from `UpgradeTable` (`cid+bar/sta/ba2/art.unit.node.level`), starts the next grade on a free finished place building via `CanResearch`; AI cost check requires all resources to cover base price + reserve (+1100 food/+150 gold when that base cost is non-zero), charges base price via `World.Research` (deliberate deviation from literal all-AND `not res>=cost`; see open questions); MakeUpgrades covers pike produced>10 (caps min max 2), pike≥40 (alg/tur 20) officer17>1 else cap3, musk17 count>20 non-Ukraine or millions max4/3, quickshot1/2 (`aca.31/.33`) produced musk17/18 or dragoon17/18>20, archer attack>35 with pike level gate, artillery def grades with horse+stone100/200+depot; RequestUnitsProduction covers officer17 grade (academy, pike≥3/3, >9 officers, max2), Ukraine musk attack + quickshot1, cav17 Reiter/UniqCav17 by Europe/horse/produced>5 and request difficulty caps easy 0/0, normal 2/3, hard+ 7/7, 18c inf/cav by Scotland/century/food250/ba18/count (Dragoon18 defence cap2); Dragoon17/UniqCav17/UniqInf18/Hussar/Cuirassier selection branches are now reachable via rolled/injected strategy flags and tested (including UniqInf18 defence cap 1); Easy/Normal/Hard caps and no-spam verified by `AiUnitUpgradeTests`; naval upgrades not ported | Verify literal original `_ai_TryUnitUpgradeEx` behaviour on a running bot (log); port remaining naval upgrades |
| 7 | Mines & ore | `_ai_TryMine:1122`, `_ai_GetClosestOrePlaceWithRes` (`ai.script:1954`), `_ai_ProgressMineBuilders:3143`, `_ai_FillMines:1303`, `_ai_ProgressMinesUpgrades:1035`, `_ai_GetIdleMinesList:1277` | Nearest ore to start, direct foundation, 4-peasant crews, 60 % keep shortcut, mine upgrades/mine settler army/mine crew 5/5/topology danger absent | Port ore utility (island, danger, 85-tile limit, 0.5 building radius), settler army (5 peasants + 2 free warriors, 5/5 crew, guards), mine upgrade levels |
| 8 | Market/trade | `_ai_DoTrade:3006`, `_ai_MainConstructionIdeasScript` trade gates | `EconomyAi.DoTrade` + `DoEarlyMillionsTrade` (tests `AiTradeTowerTests`, `AiEconomyDepthTests`): needs a built market, Millions waits 30 min for `DoTrade`; one-time initial trade (Normal coal→food 1000 / Ukraine 500; Thousands `startResources==1` coal→wood 3000, coal→stone 1500, Russia/Algeria gold→food 1500, Ukraine gold→wood 2500) guarded by `_tradeCoalOnce`; surplus trades stone→gold 220k when stone >220k and gold <100k (non-Ukraine), wood/food→gold 200k when wood/food >300k and gold <50k (non-Ukraine); Europe pre-century stone→gold 30k (65k water) when stone > that and wood→gold 35k when wood >35k; famine wood/stone→food 5000 while food <5000; Ukraine/Turkey/Algeria gold→coal/iron, food→gold/iron/coal and stone→gold/iron/coal while horse/horse-swords are missing (surplus-guarded); food→gold 100k when food >150k; Europe stone→gold 400k at >500k and wood→gold 200k at >200k with ba18<3; >15 min thousands-Europe gold→food/iron for century, reserve targets `(minutes div 10)*1000+1000` with stone→wood fallback 5k above 10k, and stone >200k weighted 150k stone→missing target (up to 65k; deterministic largest weighted deficit instead of RandomExt); early-Millions Europe first 10 min iron/coal→gold 600k above 900k and stone→gold 400k above 500k at <7 min; do-not-starve food <100 sells a third of the largest wood..coal. Guardrail: one gold trade per resource per 1 s pass (`shortcut:`) so the old exact-surplus tests stay stable; `startResources` 2 gets no one-time trade; trade runs once per 1 s Think (not 2.4 s) | Verify trade frequency/amount semantics against the original log (the original repeats every 2.4 s and uses RandomExt for the weighted 150k cut); confirm no over-selling in longer headless runs |
| 9 | Towers/walls/defense buildings | `_ai_GetTowerPos:104`, `_ai_BuildHouses` tower block (2926), `_ai_ProgressTowersUpgrades:3636`, `_ai_ArmyAttackWallLink:3961`, `_ai_FindNearestWall:1391` | `EconomyAi` tower block (tests `AiTradeTowerTests`): difficulty > Easy, academy present, peasants 50-75 → 1 tower else min(3, peasants/75), capped at count+1, skipped when the nation has no tower role; placement uses the existing spiral `Place` instead of `_ai_GetTowerPos`; `ProgressTowerUpgrades` researches each built tower's next individual `*.tow.N` upgrade, difficulty cap Easy 2 / Normal 3 / Hard 4 / VeryHard+ 5, capped at 2 unless stone200 (`aca.24`) is done; `MakeUpgrades` now researches stone100/stone200 when the horse/ba17 triggers hold (stone100 eligible for Europe at ba17≥2 even before horse). Not ported: `_ai_GetTowerPos`, walls/wall attack; sim `SingleAttPausePerc` only raises `UpgLevel` and does not yet shorten tower fire pause | Port `_ai_GetTowerPos` and apply tower pause upgrades in sim; walls remain attack-only until sim has wall building |
| 10 | Officers, squads, formations | `_ai_RequestUnitsProduction` officer/drummer lines (2104-2135), `_ai_TryCreateOfficerSquad:3756`, `_ai_CreateOfficerSquad:3595`, `_ai_ArmyAddSquad:660`, `_ai_CreateMinimalArmy:581` | Officer/drummer 17/18 demand in `EconomyAi` (drummer then officer up to `pikeCount/36`, one above 28 pikes; 18c `Pikeman18/36`; non-Ukraine with academy, run after army orders; original gold gate omitted); `WarAi` forms officer+drummer squads with `World.FormSquad` from an optional formation table (largest officer-mask formation fitting the most common free infantry type) and includes squad members in armies/orders; no table keeps plain armies; `SkirmishSession` and headless `GameCommand` pass `Formations`; no `ArmyAddSquad` split/merge, officer-to-unit table restriction (`avUnits`) not shared | Port `ArmyAddSquad` split/merge and squad unit eligibility |
| 11 | Army formation, battle, zones, retreat | `_ai_SmartGamer:3013`, `_ai_CheckMinArmyCreationAbility:537`, `_ai_ArmyMakeLandBattleLink:2220`, `_ai_ArmyBitva*:1102-1193`, `_ai_GetNextZone:1193`, `_ai_FindNearestEnemyZoneExt:1620`, `_ai_GetArmyDanger:1906`, `_ai_SendToMostSafePosition:1990`, `_ai_CalcEnemyArmies` (`ai.script:765`) | Simplified: forms one army per first type meeting min, refills surviving armies (including below min) to MaxCount from free same-type units; artillery armies require an 8-infantry screen, wait/stop without one and refill it; picks enemy peasants and finished usage-3 centres first, then the nearest other enemy unit/built building; orders squads with `MoveSquad`/attack and loose units by walk/attack within 18 tiles; no topology zones, enemy army info, force comparison, retreat, merging, archers/grenadiers, wall/danger targeting | Port enemy info + topology zone map + army mark/merge/align; implement land battle link, bitva orders, force/retreat and danger checks; keep current priority nearest-target as temporary fallback |
| 12 | Defenders, guards, aggressors, diversions | `_unit_AddToAIData:3601`, `_unit_AIAddDefendingBuilding:3512`, `_ai_ProgressDefenders:3351`, `_ai_SendAgressors:3560`, `_ai_ArmyAgressorLink:3462`, `_ai_CheckDiversants:2953`, `_ai_ArmyDiversiaLink:2781`, `_ai_GetDiverArmiesCount` | Missing: every unit goes to WarAi army or stays idle; no guard lists, no 5-unit aggressor raid, no sabotage diversions | Port unit AI-list classification, protected-building priorities and guard orders; then aggressors and diversions (needs `fast horse`/mercenary cossack units) |
| 13 | Naval, ports, transports, landings | `_ai_BuildHouses` port/ship blocks (2950-3000), `_ai_RequestUnitsProduction` ships? (`_ai_TryUnitExt` only), `_ai_CreateWaterArmies:844`, `_ai_ArmyMakeWaterBattleLink:2707`, `_ai_ArmyTransportLink:3776`, `_ai_TransportPickArmy:149`, `_ai_TransportLandUnits:97`, `_ai_FindMoorPosition` (`ai.script:2507`) | Missing completely; sim has ships on water but no ports/ferries/boarding (`sim.md` P9) | P9 after R2: add port/ferry production rules, water army battle, then transport pick/load/land state machine and landing brush validation |
| 14 | Adviser (human) | `ProgressEconomicAI` non-AI branches, `CheckHumanUpgradeRecommend:1573`, `_ai_ProgressDefenders` adviser branch, `progressai.inc:11-16` | Missing; `SkirmishSession` gives bots only and no adviser UI | Defer until HUD/adviser exists; reuse economy routines with advice-list output |
| 15 | Fire / repair / reseed | `_ai_RepairHouses:3700`, `_ai_DoSeedWheat:3688`, `unit.inc` fire logic (none in AI) | `_ai_RepairHouses` ported (`EconomyAi.RepairHouses` after `FillMines`): own built damaged buildings within 150 tiles, crew `max(5, builderPoints/3)` counting build/repair builders, nearest 25-tile wood/stone peasants not in squads, fallback to the same pool near the centre; limits: island check, essential tag, wall/slow-death details and the script's off-by-one extra pick omitted; building points fall back to 0 -> crew 5. Periodic sow absent (sim auto-seeds/regrows fields); fire arrows not modelled (`sim.md`) | Verify sim field regrowth against original reseed; no AI fire logic found so nothing to port there |

## Measured checks

- Static source extraction only (this doc): all rule constants and line references above were read from the installed scripts and repo source; no game binary or lobby was run for this document.
  - Confirms the **2.4 s** AI interval (not 1 s), the **lobby label→internal difficulty shift** (Normal/Hard/Very Hard/Impossible = internal 0/1/2/3; internal 4 unreachable from lobby), the absence of difficulty-based resource cheats in AI scripts, the presence of `difficulty` in `ProgressEconomicAI` only, and the nation/role/mercenary tables. `[script]`
- Existing repository tests (source read, not re-run):
  - `SkirmishTests.TheOriginalEconomyAiBuildsUpAndDoesNotStarve` asserts after 8 game-minutes player 1 has ≥40 peasants, built `engcen`, `eurmil`, `eurmar`, `engbla`, `engbar`, no famine.
  - `TheOriginalAiMinesAndTrainsSoldiers` asserts at 12 minutes `eurgol` built, ≥20 non-peasant units, gold gathered >0.
  - `TheBotPlaysAndTheGameIsDeterministic` asserts determinism of seed 7 at speed 4 for 120 real seconds.
  - `EngineInfoTests` asserts five `AiDifficulty` enum values.
  - These are port invariants, not original-game measurements. `[script]`
- PLAN recorded headless observations (not re-run here):
  - two `ProgressAi` bots build up, mine, train 40–110 soldiers each and fight to a standstill in 30 minutes;
  - after the wood-shortage fix, 20 buildings and 80–90 soldiers per bot at 20 minutes;
  - food is hugely overproduced (~160k gathered by 20 minutes), flagged as a possible farm-yield mismatch (`docs/PLAN.md:179`). `[open]` against original (measure AI-vs-AI logging in the original).
- N2 scheduler (2026-12-16) `[measured]`: `AiScheduleTests` (3 tests) plus the full suite `dotnet test Hussars.slnx` = 294 pass, 1 skipped, 0 fail. Headless `--ai 2 --minutes 20` seed 1 ran twice in 4.6 s sim each with identical checksum `a0b90fa3d166b5c9` (no stall: both players active at 20 min). 40-minute seeds 1-3 checksums: seed 1 `d137f14d9cfb979e` (player 0 alive at 20 min, 0 units at 25 min), seed 2 `9637e22ff531568b` (player 0 alive with 53 units at 15 min, 0 units at 20 min), seed 3 `69dc8cef284ae8ef` (no elimination by 40 min; player 0 18 units, player 1 222 units); elimination times are the 5-minute report checkpoints. Saves are tick+order replays (`SkirmishSave`), so an old save still replays under the new schedule but its stored checksum does not match (existing load warning).
- No AI-related rows exist in `tests/parity/*.csv`; no original AI timings, build orders, army timings or difficulty win-rate measurements exist in this repo. `[open]`
- Unit-grade research (2026-12-16) `[measured]`: `AiUnitUpgradeTests` 14 tests pass (cost/all-resource + AI reserve and base-price charge, MakeUpgrades/request difficulty caps, pike/musk/archer/quickshot/cav17/18c/officer/Ukraine/artillery triggers, links/no-spam while busy or done, fields/wood/horse gate opening at pike levels 3, cavalry production before grade spending); full suite `dotnet test Hussars.slnx --nologo -v q` = 317 pass, 1 skipped, 0 fail (with the concurrent wall/gate tests). Headless `game --seed 1 --ai 2 --minutes 20` ran 38,400 ticks in 15.4 s with checksum `8492f352438f16cc`, both players active at 20 min (P0 22 units, P1 114 units; no stall). This checksum supersedes the older seed-1 baseline above because unit-grade research changes AI behaviour.
- Strategy flags and mercenary difficulty gates (2026-12-17) `[measured]`: `AiStrategyTests` 8 tests pass (deterministic per seed/player rolls, roll rates/exclusivity matching `_ai_SetupDevelopingStrategy`, all `Inf17Role`/`Cav17Role`/`Inf18Role`/`Cav18Role` flag/nation/water/Prussia/Poland branches, injected flags driving production, mercenary/diver difficulty and Millions gates); full suite `dotnet test Hussars.slnx --nologo -v q` = 325 pass, 1 skipped, 0 fail. Headless `game --seed 1 --ai 2 --minutes 20` ran twice: 38,400 ticks in 4.7 s and 4.4 s, both runs checksum `8492f352438f16cc` (unchanged from the unit-grade baseline: default seed 0/player 1 rolls all flags off, player 0's England ignores uniq_inf17 and its hussar flag only matters after century; both players active at 20 min, P0 22 units, P1 114 units; no stall). Strategy-roll note: original uses unseeded global Delphi `random`; port keys a private `SimRandom` to `(map seed, player)`, with `SkirmishSession` and headless `GameCommand` now passing the map seed/water flag through `ProgressAi` to `EconomyAi` (default seed 0/player 1 keeps all flags off in unit tests). Famine/rebellion odds were checked in the original scripts and belong to Sim, not EconomyAi/AiNation: needed World hooks are difficulty-dependent famine death chance (`<5/32768` easy, `<12/32768` normal, `<50/32768` hard+; World currently hardcodes 5) and mercenary rebellion ownership transfer (`<100/32768` easy, `<200/32768` normal, `<6000/32768` hard+ to the mercenary player); not added here to avoid editing Sim files owned elsewhere.

## Open questions

- **Difficulty label mapping:** confirm in a running lobby that choosing `Impossible` yields internal difficulty 3 (`veryhard`, production ×1.0) rather than 4 (×1.25), and whether any other UI/game path assigns internal 4 to a skirmish AI. `[open]`
- **`_ai_TryUnitUpgradeEx` condition (settled in the port by assumption, not tested on the original):** the six ANDed `not res >= cost` checks (with +1100 food/+150 gold surcharge on non-zero costs) look inverted and literally fire only when every resource is below cost. The port deliberately requires all resources to cover base price plus that reserve (`+1100 food` when food costs >0, `+150 gold` when gold costs >0), and charges the base price; record the real original behaviour with an instrumented bot whether it ever upgrades unit attack/defence grades. `[open]` (deviation/assumption documented)
- **Uninitialised/odd variables:** `_ai_BuildMines.reqCount` (never assigned), `_ai_CheckDiversants.count` (incremented before assignment), `_ai_ArmyDiversiaLink` `dist := minDist` assignment direction, `_ai_ProgressDefenders` `minStr` default and `curStr` handling, `_ai_ProcessIdeas`/`_ai_GetConstructionSite` loops. Check DWScript defaults and log actual behaviour. `[open]`
- **Stance booleans:** `defenceStage`, `landBattle`, `waterBattle`, `makeDiversion` are only set in `TAiData.Reset`/serial load; find out whether the engine ever flips them (e.g. defence mode under attack) or whether they are effectively constants in skirmish. `[open]`
- **Under-attack reactions:** no AI event callback was found; measure how the original AI reacts to a raid (guard activation, mobilisation threshold 50 scan-grid, production stall near capturers, repair crews) and how quickly relative to the 2.4 s / 200-tick timers. `[open]`
- **Enemy info timing and cost:** `_ai_CheckProcessEnemyInfo(gProgress.progressTick)` argument, meaning of `progressTick`, and actual cadence of `_ai_CalcEnemyArmies` in game ticks need a trace; also whether `TopologyGetZoneSize`/zone counts vary by map size. `[open]`
- **`_ai_GetBestVictimForArchers` walls TODO and grenadier path:** wall scoring is unfinished; grenadiers use the archer victim grid and lock attacks; measure whether grenadiers behave as ranged targeters or melee in practice. `[open]`
- **Trade frequency/amount semantics:** `_ai_DoTrade` calls `_res_MarketTradeResources` every 2.4 s while conditions hold; clarify whether `amount` is resource sold, bought, or capped by market stock, and what exchange rates `res.script` applies; the port has no market API yet. `[open]`
- **Build order edge cases:** `_ai_BuildHouses` runs food and wood blocks in the same pass when a mill first appears; verify observed original early build order (mill/center/market/smith order) and whether the AI's high-count ideas are throttled by the single-idea-per-tick rules and 12 sites. `[open]`
- ~~**Role duplicate resolution:**~~ answered: `_ai_InitInitialLists` (`ai.script` 428-445) overwrites `aiunit[cid][airole]` member by member, so the last wins; ported 2026-12-16. Was: original `aiunit` overwrite order (last wins) vs port first-wins; check nations with duplicate role assignments (e.g. Turkey/Algeria archers, Poland reiter paths) to see which unit ID is actually selected. `[open]`
- **Food overproduction in the port:** PLAN's ~160k food at 20 min is far beyond expectation; measure original AI peasant/field counts, mill/field lifecycle and gathered resources at 5-minute marks to decide whether farm sowing/yield or AI food target is wrong. `[open]`
- **Wood/stone balance:** original `_ai_FindResourceToExtract` congestion scoring vs port nearest-node assignment; measure gathered rates and building/army timelines at 10/20/30 minutes to tune before replacing the shortcut. `[open]`
- **Officer/drummer/squad behaviour:** `gc_ai_OfficerWaitTime = 20` appears unused; verify when officers/drummers are actually produced, how `avUnits` filtering prevents duplicate squads, and how squads are given battle orders (formations and hold mode). `[open]`
- **Dead helpers:** `_ai_DoTowers`, `_ai_EnemyHasNoArmor`, `_ai_GetArtilleryEnemyZone`, some commented blocks in `_ai_ArmyMakeLandBattleLink`; confirm no external engine calls them before porting/ignoring. `[open]`
- **AI-assist/human adviser scope:** whether R1/R2 needs the adviser path at all, and which `playeradviser` flags exist by default in the lobby (`docs/ui/lobby.md` says adviser forced without DLC). `[open]`
