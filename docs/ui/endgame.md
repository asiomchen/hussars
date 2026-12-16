# End of game: victory, defeat and statistics

**Status:** victory/defeat rules, end-game dialog flow, statistics pages and the score formula are read from the shipped scripts (`scripts/units/global.inc/progress.inc`, `scripts/lib/miscext2.script`, `unit.script`, `res.script`, `player.script`, `scripts/progress/progress.inc/nothing.inc`, `gui/menu.inc/showendgame.inc`, `eventendgame.inc`, `showendgamestatistics.inc`, `eventendgamestatistics.inc`, `doprogress.inc`, `showmenu.inc`). Nothing was timed or compared against a running game; no end-game statistics screen has been rendered in our repo yet. Paths are under the Cossacks 3 `data/` directory.

## Source

- `scripts/units/global.inc/progress.inc` — `Progress` state, elimination check (lines 54-142), `_player_CheckProgressLastTimeAndIncrease` interval; `gc_global_TimeCheckExists = 0.01*200` (`scripts/dmscript.global` 1484). `scripts/progress/progress.inc/nothing.inc` 647 calls `_misc_CheckEndGame`; 716-743 samples statistics; `scripts/common.inc/initmapgen.inc` 256-264 marks spectators lost.
- `scripts/lib/miscext2.script` — `_misc_CheckEndGame` (3770-3845), `_misc_Surrender` (3849-3896), `_misc_DoDamage` kill score (443-464).
- `scripts/lib/player.script` — `_player_InitAllPlayers`/`_player_ResetAllPlayers` (stat zeroing lines 10-64), `_player_ProcessResourceIncome` (240-266), `_player_ProcessResourceConsume` (268-322), `_player_SetupTeams` (2141-2173).
- `scripts/lib/unit.script` — `_unit_AddObjToPlayerCounters` (3787-3865), `_unit_RemoveObjFromPlayerCounters` (3869-3970), `_unit_ApplyCostByID` (5728-5762), `_unit_ApplyUpgradeCostBySID` (5792-5833), `_unit_CancelUpgradePerform` (5837-5889), `_unit_CancelUnitProduction` (5893-5990), `_unit_PeasantAddResToPlayerByIndex` (9565-9570), `_unit_FisherAddResToPlayerByIndex` (11993-11999), score setter `SetObjBaseSearchBuildVisionScore` (571-581) and `SetObjBuildingBaseSettings` (461-505).
- `scripts/lib/res.script` — `_res_MarketTradeResources` (320-344); `scripts/lib/scenario.script` (2996, 3050) for scenario-only win/lose (out of v1 scope).
- `gui/menu.inc/showendgame.inc`, `eventendgame.inc`, `showendgamestatistics.inc`, `eventendgamestatistics.inc`, `doprogress.inc` (524-587), `showmenu.inc`, `eventmenu.inc`.
- `scripts/dmscript.global`: `gc_player_victorystate_none = 0`, `_win = 1`, `_lose = 2` (777-779); `gc_gui_statpage_population = 0`, `gc_gui_statpage_scores = 1`, `gc_gui_statpage_tables = 2` (1128-1130); `gc_ResCount = 7`, resource types 1 food .. 6 coal (791-796).
- Locale: `locale/en/gui.txt` (`text.engame.win`, `text.endgame.lose`, `difficulty.0..4`, `restype.1..6`, `endgamestats.*`), `locale/needloc/misc.txt` (`endgamestatistics.*`, `endgame.campaign.victory`, `loadgame.*`), `locale/needloc/new.txt` (`text.engame.win.mp`, `.lose.mp`).

## Rules

### Victory and defeat conditions in a skirmish

There is **no lobby victory-condition setting** (no conquest/wonder/king/score/time-limit option in `showcustomgame.inc`; grep of scripts finds no wonder/king/time-limit victory logic). The random-map game uses fixed rules: `[script]`

| Rule | Routine / file | Behaviour |
|---|---|---|
| Player elimination | `progress.inc` 54-142, runs per player only when `not gScenario.bactive`, `gamemapstage > waitingloading`, `gamemode` game/spectator, player not surrendered (`not bsurrender`) and not left | Checked every `addtime = 0.125*plInd + gc_global_TimeCheckExists*4` = **8 s + 0.125 s x player index** (8 s for player 0, 8.875 s for player 7); non-existing players every 24 s. It reads `counter.farmused` (living non-building objects): if `farmused` is 0 or (`1..99` and no living essential non-building object, no human unit inside a building, and no built building with `usage = gc_obj_usage_center (3)`) then `gPlayer[pl].bexists := False`, remaining objects are killed (`_misc_KillPlayerUnits`), and if the player existed before, `victorystate := lose`, `victorystategametime := GetGameTime`, `_misc_LanServerSendResults`. If `farmused >= 100` existence is kept. `gMap.bbattle` (historical) forces `bexists := True` and skips elimination. |
| Last team standing | `_misc_CheckEndGame` (`miscext2.script` 3770-3845), called at end of `nothing.inc` progress 647 and from `_misc_Surrender` | Only if at least two distinct `gPlayer[i].team` values exist among existing players. When all existing, non-leaving players share one team, every such player gets `victorystate := win` and `victorystategametime` (if 0). Online: human players on the winning team with `lanid > 0` are upgraded from lose to win; other online humans get lose. Offline: remaining players are already set to win by the first loop; eliminated players keep lose. If all existing players are on one team, `bSecondTeamExist` is false and nothing ends. |
| Surrender | `_misc_Surrender(blanterminate)` (`miscext2.script` 3849-3896) | Sets `gMap.players[plInd].bleave := True`; offline sets `victorystate := lose`, `victorystategametime`, calls `_misc_CheckEndGame` (which awards the remaining team the win); online sends leave/surrender to the server. Called from Game Menu Surrender confirmation `cTagSurrenderApprove` and from Exit to Main Menu / Exit Statistics to Menu with `blanterminate = True`. |
| Scenario win/lose | `scripts/lib/scenario.script` 2996, 3050 | Campaign/historical triggers set the human's `victorystate` to win/lose and `victorystategametime`; out of v1 scope. |
| Spectator | `initmapgen.inc` 256-264 | Existing players with `cid = gc_spectator_countryid (-2)` become `bexists := False`, `gPlayer.bexists := False`, `bleave := True`, `victorystate := lose`. |

- `victorystategametime` is set once when a state is first assigned; it is the time used by online/end-game bookkeeping (`_misc_LanCloseSessionSetScores`), not shown in the offline statistics screen. `[script]`
- A team of one player still counts as a team; team 0 from the lobby is converted to unique pseudo-teams (`_misc_SetClLanTeamByIndex`, see [lobby.md](lobby.md)) and `_player_SetupTeams` assigns distinct `gPlayer[i].team` values to team-0 players, so FFA players each have their own team. `[script]`
- No draft/time-limit/hold-objectives win exists in these scripts; the "Limit of population" lobby option is only a unit cap (population). `[script]`

### End-game dialog flow

1. **Detection:** `doprogress.inc` 539-587 runs each GUI progress tick in game mode with `map.gamestage > waitingloading`. If the human player's `victorystate <> none`: offline it sets `SetProgressingPauseMode(True)`, calls `_player_UpdateFOW(plInd)` and `ExecuteState('ShowEndGame')` once (guard `gint_gui_achwinlose`). If `victorystate` becomes `none` again while the dialog is visible it re-runs `ShowEndGame` (which hides itself). `[script]`
2. **`ShowEndGame`** (`showendgame.inc`): full-screen active black mask alpha 0.65 + centred paper window (width `max(textWidth, 200)+6*2` margin padding; min height 140), text colour `0x321900`, serif 21, plus a `btn.close` button at the window's top-right tagged `gc_gui_hotkey_btnEscape`. Text chosen by state/context: `[script]`

| Situation | Locale key (English text) |
|---|---|
| Offline custom game, win | `gui\|text.engame.win` = "VICTORY! Press ESC to exit.\nor BACKSPACE to close this message." |
| Offline custom game, lose | `gui\|text.endgame.lose` = "DEFEAT! Press ESC to exit.\nor BACKSPACE to close this message." |
| Campaign/scenario active, win | `misc\|endgame.campaign.victory` = "VICTORY! Press ESC to exit." |
| Online or historical battle, win/lose | `new\|text.engame.win.mp` / `new\|text.engame.lose.mp` = "...Press ESC to close this message.\nor BACKSPACE to exit." |

3. **`EventEndGame`** (`eventendgame.inc`): `[script]`
   - **Close button / Escape** (`gc_gui_hotkey_btnEscape`): offline and not a scenario (normal skirmish) -> `gInterface.gamemode := gc_gamemode_endgamestatistics`, `statpage := gc_gui_statpage_population (0)`, `statplayer := GetPlayerIndexByHandle(GetPlayerHandleInterfaceIO)`, `ExecuteState('ShowEndGameStatistics')`, minimap hidden, end-game dialog hidden. Campaign/scenario: returns to main menu instead. Online: hides dialog and opens statistics in `endgamestatistics` mode.
   - **Backspace** (`gc_gui_hotkey_btnBackSpace` / `tagHide`): online -> end-game statistics; campaign/scenario -> main menu; offline skirmish -> hides dialog, sets `gamemode := gc_gamemode_spectator`, shows minimap, `SetProgressingPauseMode(False)`, executes `ShowPause` (map visible again as spectator, no dialog).
4. **Game Menu after end:** `ShowMenu` shows `bstatistics` ("Statistics", tag 109) instead of `bsurrender` when the player's `victorystate <> none`. `EventMenu` `cTagStatistics` -> `ExecuteState('ShowEndGameStatistics')` and (offline) pauses the game. `cTagContinue`/Escape/F10 closes the menu and, offline, if the player is win/lose, re-opens `ShowEndGame`; otherwise `ShowPause`. `[script]`
5. **`ShowEndGameStatistics` / `EventEndGameStatistics`:** full-screen 0.65-alpha mask over a 1238 x 750 parent, title `misc|endgamestatistics.header` = "Statistics". Bottom buttons: **Back to game** (tag 101 -> `gamemode := spectator`, hides statistics, shows minimap when Game Menu is not visible, re-shows `ShowPause` if paused), **Replay the game** (tag 102, disabled online/editor -> resets players, sets `gbool_gui_donewgamerestart`, runs `DoNewGame` again with the same map/settings), **Save replay** (tag 103 -> `ShowLoadGame` mode `savereplay`), **Exit to Menu** (tag 104 / close) -> hides, `_misc_Surrender(True)`, initialises main menu, resets players, clears game, `NewMap(128,128,0)`; prev/next arrow buttons (tags 105/106) cycle `gInterface.statpage` 0 -> 1 -> 2. `[script]`

### Statistics screen: three pages

Players included on any page (`plcount`): players where `gPlayer[i].bexists` or (`gMap.players[i].cid <> spectator` and `victorystate <> none`). Display name: `gMap.players[i].name` if non-empty, else `gui|difficulty.<aidifficulty+1>` for AI players, else `new|mods.unknown`. `[script]`

| Page (`statpage`) | Title key | Content |
|---|---|---|
| 0 Population and upgrades | `misc\|endgamestatistics.population` ("Population and upgrades") | Line chart of `gPlayer[pl].stat.population` per included player, line colour `icons.keycolor.<gMap.players[pl].color+1>`. Grid has 7 steps (`maxvalue` = max sample of any included player, min 1); y labels integer values. Below the chart: one row per included player, name + colour swatch, and 46 px icons for completed upgrades with `timedone > 0`, upgrade `level <= 2`, and `itype` not damage/protection; icons are sorted by completion time and placed at `x = 100 + round((width-100-46) * (timedone / GetGameTime))` with white tooltip = upgrade name with `%value%` replaced. |
| 1 Score Dynamics | `misc\|endgamestatistics.scores` ("Score Dynamics") | Same chart and same upgrades band, but plotting `gPlayer[pl].stat.scores`. Y-axis labels are drawn as `value div 100` (`bpseudofloat`), while grid values are raw multiples of `maxvalue/7`; the intended display unit is `[open]`. |
| 2 Statistics tables | main title "Statistics" | Left: `Players` list (24 px rows, `cPlayersListRowHeight = 25`, max 8 rows) with colour swatch + name; clicking selects `gInterface.statplayer` (initial value = human player index, set in `EventEndGame`) and redraws. Right: economy table (6 resource columns) above two scrollable columns: **List of units produced** (left) and **List of units lost** (right), each 11 rows high. |

- **Sampling:** `nothing.inc` 716-743 appends a sample to `stat.population` and `stat.scores` every **5 game seconds** from game time 0 (catch-up loop `enum = delta div 5`): `population = gPlayer[i].counter.farmused` (living non-building objects, i.e. all units/ships/artillery, no buildings); `score = gPlayer[i].counter.scores`. Graph x axis is the sample index spread across the paper width (`fstep = count/paperwidth`), interpolated by `Lerp`. `[script]`

#### Economy table rows (`ShowEndGameStatistics` / `ShowResources`, showendgamestatistics.inc 403-469)

Columns are the six resources in the order rendered: `i=1..6` with index swap `1<->2`, so **Wood (2), Food (1), Stone (3), Gold (4), Iron (5), Coal (6)** as headers and values. Cells with value 0 are hidden; positive integers show `.` as thousands separator (`1234567` -> `1.234.567`). `[script]`

| Row label key (English) | Field (`gPlayer[statplayer].stat`) | What increments it |
|---|---|---|
| `misc\|endgamestatistics.restotal` (Total amount of resources produced) | `restotal[res]` | Every resource gained by production: `_player_ProcessResourceIncome` adds banked income (`player.script` 260), `_unit_PeasantAddResToPlayerByIndex` adds delivered peasant loads (9569), `_unit_FisherAddResToPlayerByIndex` adds fish (11997); `readtraderesources.inc` adds ally transfers. Starting resources and market purchases do not go through it. |
| `endgamestatistics.resupgrades` (Resources spent on upgrades) | `resonupgrade[res]` | `_unit_ApplyUpgradeCostBySID` adds upgrade costs when an upgrade starts, except upgrades with `itype = gc_upg_type_single_inside_mine`; refunded (subtracted) by `_unit_CancelUpgradePerform`. |
| `endgamestatistics.resmines` (Resources spent on upgrading the mines) | `resonmines[res]` | Same routine, only upgrades with `itype = gc_upg_type_single_inside_mine`; subtracted on cancel. |
| `endgamestatistics.rescreateunits` (Resources spent on unit production) | `resonunits[res]` | `_unit_ApplyCostByID` adds the computed price (with `costpercent` scaling) for any non-building object ordered/placed; subtracted by `_unit_CancelUnitProduction` refunds (5971). |
| `endgamestatistics.rescraetebuildings` (Resources spent on buildings; key has typo `rescraetebuildings`) | `resonbuildings[res]` | `_unit_ApplyCostByID` adds the price when `gObjProp[cid][id].bbuilding` is true. |
| `endgamestatistics.resmaintain` (Resources spent on unit upkeep) | `resonlife[res]` | `_player_ProcessResourceConsume` adds consumed food/gold actually deducted each progress (value, or available stock when short; lines 292, 301). |
| `endgamestatistics.resmarketbuy` (Resources purchased on the market) | `resbuy[res]` | `_res_MarketTradeResources` adds `buyamount` to the bought resource (line 335). |
| `endgamestatistics.resmarketsell` (Resources sold on the market) | `ressell[res]` | `_res_MarketTradeResources` adds `sellamount` to the sold resource (line 336). |

- `endgamestatistics.rescurrent` ("Resources at the end of the game") is fetched into `cTextEconomyResCurrent` but no row is drawn for it in this version. `[script]`

#### Produced / lost lists

- **Produced** (`stat.produced[cid][id]`): `_unit_AddObjToPlayerCounters` increments it when an object is added without `bcaptured` and without `bcustom`; units increment at spawn, buildings only when built (`bbuilt`), so unbuilt foundations and captured objects are not counted as produced. **Lost** (`stat.killed[cid][id]`): `_unit_RemoveObjFromPlayerCounters` increments it for the owner when an object is removed and `not bcaptured`, including non-building units and built buildings; captured objects are excluded. Despite the field name, it counts the player's **losses**, not kills made (kills made are tracked per unit in `TObj.kill`, `_misc_DoDamage` line 463). `[script]`
- Each list groups entries by category in this order: 0 `listunits` Units (not building, not water, not artillery), 1 `listships` Fleet (`media = water`), 2 `listartillery` Artillery (`bartillery`), 3 `listbuildings` Buildings (`bbuilding`). A category header is inserted when its first item with count > 0 appears; each row shows nation name (`units|<csid>`), unit display name (`_misc_GetUnitNameBySID`) and count. Scrollable, 11 rows visible. `[script]`

### Score calculation

`counter.scores` starts at 0 (`_player_InitAllPlayers`, player.script 64; reset again at 3162). `ObjProp.score` is assigned per unit/building by the object definitions in `scripts/lib/unit.script` (`SetObjBaseSearchBuildVisionScore`, `SetObjBuildingBaseSettings`; e.g. calls at lines 636-975 pass 10, 3, 1, 7, 20, 25, 35, 12, ...). `[script]`

| Event | Routine / line | Score change |
|---|---|---|
| Object created / placed / built, not captured | `_unit_AddObjToPlayerCounters` (3836-3841) | `+ ObjProp.score * 1` |
| Object captured from another player | Same routine, `bcaptured` | `+ ObjProp.score * 5` for the new owner (old owner loses `5*score`, see next row) |
| Object removed/lost, not captured | `_unit_RemoveObjFromPlayerCounters` (3940-3950) | `- ObjProp.score * 2`; if the player has `brebellion` and the object is a mercenary (`bmercenary`) `- score * 3`; if `bcaptured` `- score * 5`; result clamped to `>= 0` |
| Enemy unit/building killed | `_misc_DoDamage` (443-464) when target `hp <= 0` | Attacker `+ ObjProp.score(victim) * 2`; additionally `+ score * 3` for every object inside the victim (`_misc_GetObjectArgData(trgHnd, gc_argunit_inside)`, e.g. crew in a captured/occupied building or transport) |
| Time sampling | `nothing.inc` 716-743 | Every 5 game seconds `stat.scores.Add(counter.scores)`; the score graph plots these values, and the minimap `Scores:` readout uses current score |

So a player's current score is a running sum: `+1x` score of own surviving/created objects (`+5x` when captured), `-2x` score for each own object lost (`-3x` rebelling mercenary, `-5x` captured, floored at 0 per loss), `+2x` victim's score for each kill made (`+3x` for each unit inside it). It is reset at game start, not recalculated from surviving objects. Score is **not** a victory condition; only the graph and readout use it. `[script]`

## Measured checks

- Static reading only: constants and branches were cross-checked between the GUI and engine scripts (`doprogress.inc` 539-587, `eventendgame.inc`, `eventendgamestatistics.inc`, `showendgamestatistics.inc`, `progress.inc` 54-142, `miscext2.script` 3770-3846/3849-3896, `unit.script` 3787-3970/443-464, `nothing.inc` 716-743). No original game was run, no screenshots, no timing. `[script]`
- Repo tests that touch the R1 end-game path (read, not yet run for this doc): `tests/Hussars.Tests/SkirmishTests.cs` `ResigningLosesAndEliminatingTheOtherPlayerWins` (checks `Resign` gives Lost/Won and `IsOut`) and `TheBotPlaysAndTheGameIsDeterministic`; there are no tests for statistics, score or original elimination parity. `[script]`

## Open questions

- Exact rendering and column widths of the statistics pages (including why score graph axis labels are divided by 100) need a screenshot from the original `[open]`.
- Whether `stat.killed` counts a unit dying inside a destroyed transport/building once or per unit and how `_misc_KillPlayerUnits` updates the statistics counters at elimination are not traced to the last call site `[open]`.
- Whether `_unit_ApplyCostByID` is also called for custom/placed units in normal skirmish (affects `resonunits`) and how building repair costs are recorded are not checked `[open]`.
- Offline end-game dialog remains paused until Esc/statistics/Backspace; whether the game counts as finished for autosave/Exit rules after Backspace (spectator mode) is not verified in a running game `[open]`.
- `stat.restotal` for resources received through ally transfers (`readtraderesources.inc`) and market purchases is included/not included respectively; verify in original `[open]`.

## Implementation impact

Compared with `src/Hussars.Skirmish/SkirmishSession.cs`, `unity/Assets/Hussars/Scripts/Game/SkirmishInput.cs`, `SkirmishGame.cs` and [sim.md](../sim.md): `[script]`

| Piece | Original (scripts) | R1 in repo | Gap |
|---|---|---|---|
| Victory / defeat | Per-player elimination every ~8 s (`progress.inc` 54-142): `farmused` 0 is out; 1..99 is out unless a peasant (visual and essential tags none), a human unit inside a building or a built centre exists; 100 or more always stays; an eliminated player's units are killed; last-team-standing via `_misc_CheckEndGame`; surrender; no lobby victory conditions | `SkirmishSession.CheckEnd()` every 1 s of game time (called in `Tick`): since 2026-12-15 the same rule (`Exists`: `PlayerState.FarmUsed`, living peasant, built usage-3 centre; the out player's units are killed); `Lost` if human out, `Won` if all other players out; `Resign(player)` kills all that player's units and calls `CheckEnd` | No teams (allies win together): all other players must be out; peasants need no tag check; 1 s not 8 s plus 0.125 s per player index; no surrender UI binding (Esc only cancels placing); no `victorystategametime`. A player with 100 or more units stays in the game however many buildings it has lost |
| End-game flow | `ShowEndGame` overlay with exact win/lose text, Esc -> statistics, Backspace -> spectator; Game Menu switches Surrender to Statistics; `ShowEndGameStatistics` pages 0/1/2, Back to game, Replay, Save replay, Exit to Menu | `SkirmishGame.Update`/`OnGUI` pauses and opens `EndGameScreen.DrawDialog` with the original win/lose text, 0.65 black mask, centred paper window, close button, Esc -> Statistics and Backspace -> spectator; Game Menu shows Statistics after the end (and Continue re-opens the dialog); `EndGameScreen.DrawStatistics` draws a single compact page with Back to game / Exit to Menu. `HUSSARS_AUTO` has `endstats`, `endspec`/`endclose` and `score` for visual checks | Statistics is one page instead of pages 0/1/2 (no population/score graphs or upgrade timeline); no Replay or Save replay; no update of map/world on Back to game beyond spectator |
| Statistics counters | `TPlayer.stat`: restotal, resonupgrade, resonmines, resonunits, resonbuildings, resonlife, resbuy, ressell, produced[cid][id], killed[cid][id], population/scores samples every 5 s, upgrade `timedone` | `World.PlayerState` has `Gathered` (restotal), `SpentOnUnits`/`SpentOnBuildings`/`SpentOnUpgrades`/`SpentOnMines`/`SpentOnUpkeep`, `MarketBought`/`MarketSold`, `Produced`/`Lost` by sid, `Score`, and `PopulationSamples`/`ScoreSamples` appended every 5 game seconds from time 0; `Register` adds/removes counters, `Found`/`Train`/`Research` record spend, `StepEconomy` records upkeep actually deducted; saves replay orders so stats replay deterministically | No cancel/refund paths (`_unit_CancelUnitProduction`/`_unit_CancelUpgradePerform` have no equivalent yet); ally transfers not tracked; no upgrade completion timestamps (`timedone`) for the chart band |
| Score | Running `counter.scores` updated at add/remove/kill/capture/mercenary rebellion and sampled to `stat.scores`; `ObjProp.score` imported per unit | `UnitType.Score`/`Mercenary` read from `ObjProp.score`/`bmercenary`; `PlayerState.Score` changes on spawn/built (+1x), capture (+5x new, -5x old clamped), loss (-2x, -3x rebelling mercenary, -5x captured, clamped at 0 per loss) and kill (+2x victim score + 3x each unit inside); 5 s samples in `ScoreSamples`; shown in statistics | Mercenary rebellion only while the starvation `Rebellion` flag is set; no kill score for capture/check-capture deaths (only `_misc_DoDamage` -> `Apply`); no score in HUD yet |
| Produced/lost | Incremented in `_unit_AddObjToPlayerCounters` / `_unit_RemoveObjFromPlayerCounters`, lists grouped by Units/Fleet/Artillery/Buildings | `PlayerState.Produced`/`Lost` count by sid on spawn/built and loss (not capture); the statistics screen groups entries into Units, Fleet, Artillery, Buildings by `UnitType` and shows display names with counts | Counts by sid rather than `[cid][id]`; rows scrolled as one list (11-row viewport shortcut); place/capture edge cases follow `Register` (foundations count only when built) |
| Economy table | Six resource columns, eight rows, hidden zero cells, dot grouping | `EndGameScreen.DrawEconomy` shows Wood, Food, Stone, Gold, Iron, Coal with Total gathered, spent on units/buildings/upgrades/mines/upkeep, Total spent, Bought/Sold on market; zero cells blank and thousands grouped with dots | Single selected player table (players list picks who); no Resources-at-end row (as in the original) |
| Upgrade timeline | `upgstate[cid][j].done` + `timedone`; icons positioned by `timedone/GameTime`; level <= 2, excludes damage/protection types | `UpgradeTable`/`PlayerState.UpgradesDone` and `UpgradesBusy` sets; no completion timestamps or icons in sim (`UiIcons` maps unit/building/resource icons; upgrade icon lookup exists in `showunitcontrol` docs but not wired for statistics) | Not drawn: statistics page is the compact single-page shortcut; upgrade spend is tracked, upgrade completion times are still missing |
