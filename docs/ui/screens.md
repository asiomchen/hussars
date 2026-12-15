# Screens and navigation (single-player)

**Status:** read from the shipped GUI scripts (`gui/menu.inc/*.inc`, `gui/menu.aix`, `gui/menu.cfg`), the script-side profile and map helpers (`scripts/lib/profile.script`, `map.script`, `misc.script`, `miscext2.script`) and English/fallback locale tables. Layout and behaviour are the scripts' values, not yet compared with a running game. The single-player skirmish path is **Main Menu -> Random Map (offline Custom Game) -> game -> pause / Game Menu -> Load/Save -> end game -> statistics**. Multiplayer, chat, clans, tournaments, news, credits, editor, historical battles and campaigns exist in the same GUI but are out of v1 scope. Paths below are under the Cossacks 3 `data/` directory.

## Source

- `gui/menu.inc/showmainmenu.inc`, `eventmainmenu.inc` — main menu buttons and tags (`cTagUnitsStats` 100 ... `cTagCredits` 111).
- `gui/menu.inc/showmenu.inc`, `eventmenu.inc` — in-game Game Menu (called "pause menu" below) and its tags 101–111.
- `gui/menu.inc/showpause.inc`, `writepause.inc`, `readpause.inc`, `writetimespeed.inc`, `readtimespeed.inc` — pause overlay and pause toggle.
- `gui/menu.inc/onshortcut.inc` — `Escape`, `F10`, `Pause`/`Ctrl+Shift+P`, `F5`, `+`/`-` (speed).
- `gui/menu.inc/showcustomgame.inc`, `eventcustomgame.inc`, `donewgame.inc`, `initmapsettings.inc` — lobby and start-game flow (settings detail in [lobby.md](lobby.md)).
- `gui/menu.inc/showloadgame.inc`, `eventloadgame.inc`, `eventmodalmessage.inc`, `doautosave.inc`, `writesave.inc`, `readsave.inc` — Load/Save dialog and save flow.
- `gui/menu.inc/showsettings.inc`, `eventsettings.inc`, `showprofile.inc`, `eventprofile.inc`, `initprofile.inc` — Settings tabs and profile dialog.
- `gui/menu.inc/showendgame.inc`, `eventendgame.inc`, `showendgamestatistics.inc`, `eventendgamestatistics.inc`, `doprogress.inc` — end-game flow (detail in [endgame.md](endgame.md)).
- `scripts/lib/profile.script` (`_profile_SetDefault`, `_profile_ClampProfileValues`), `scripts/dmscript.global` (constants), `scripts/lib/map.script` (`_map_ResetMapSettings`, `_map_ResetMapPlayer`).
- Locale: `locale/en/*.txt`, `locale/en/table.lib` (points `misc` and `new` at `locale/needloc/`), `locale/needloc/misc.txt`, `locale/needloc/new.txt`. `[script]`
- `cossacks.exe` static binary strings `[exe]`: profile storage path `.\data\profiles\`, files `profile.cfg` and `profile.dat`, replay folder `replays\`. Formats are not decoded.

## Rules

### Out of v1 scope (screens exist, not detailed here)

| Area | GUI states / files | Note |
|---|---|---|
| Multiplayer / internet shell / quick play / chat / clans / tournaments / news / login | `ShowInternetShell`, `ShowCreateJoinRoom`, `ShowMultiplayerChat`, `ShowMultiplayerLogin`, `EventClans`, `ShowTournamentsWindow`, `ShowNews`, `ShowConnectStateMessage`, quick-play progress scripts | Same `ShowCustomGame` state becomes "Multiplayer Room" online (`misc\|menu.multiplayerroom`); online columns (Ready, Ping, Rank), chat, rating/quick-play buttons and server dialogs are skipped. `[script]` |
| Campaign and tutorial | `ShowCampaign`, `EventCampaign`, `ShowMissions`, `eventmissions` | Main-menu Campaign/Tutorial buttons enabled by `gbool_gui_isfileexists_campaigns` (`showmainmenu.inc` 126, 135); campaign mission win/lose is trigger-driven (`scripts/lib/scenario.script`). `[script]` |
| Historical battles | `ShowHistoricalBattle`, `EventHistoricalBattle`; `game/var/battles.cfg` (8 `battle*` entries, map paths, team position layouts) | Separate lobby; `gMap.bbattle` path in `DoNewGame`. `[script]` |
| Map editor / scenario tools | `ShowScenarioEditor`, `ShowScenarioHelper`, `ShowScenarioTriggerEditor`, `ShowScenarioUI`; `campaigns.cfg` (campaign `tutcam` + missions) | Editor mode and triggers. `[script]` |
| Credits, encyclopedia, mod manager | `ShowCredits`, `ShowUnitsStats`, `cTagModManager` (opens Steam Workshop URL) | Encyclopedia is a data browser; not a skirmish screen. `[script]` |
| Replays | `ShowLoadGame` modes `gc_gui_saveload_mode_loadreplay` (2), `savereplay` (3) | Same dialog as saves, toggled by the "To Replays"/"To Saves" checkbox; out of v1 scope. `[script]` |

### Main menu (`ShowMainMenu`)

Background image `mainmenu_art` (centred, x offset -90) and a left column `col1` at `xa = floor(0.89*w - 290*dpi/2)`, clamped so at least 58 px remains on the right. Buttons are centred in a `wnewgame` frame with `logo_small` above; text serif 15, colour (255,220,170,255); large buttons use material `btn.large`, others `btn.medium`. `[script]`

| Button element | Locale key (text) | Tag | Action / enabled |
|---|---|---|---|
| `bcampaign` | `gui\|menu.btn.campaign` (Campaign) | 101 | `ShowCampaign`; enabled if campaigns exist |
| `bmultiplayer` | `gui\|menu.btn.multiplayer` (Multiplayer) | 103 | connect/shell; enabled if `IsEngine` |
| `brandommap` | `gui\|menu.btn.randommap` (Random Map) | 102 | resets map settings and opens `ShowCustomGame` (offline = Custom Game) |
| `btutorial` | `btn.tutorial` (Tutorial) | 110 | campaign/tutorial path; enabled if campaigns exist |
| `bloadgame` | `gui\|menu.btn.loadgame` (Load Game) | 105 | `ShowLoadGame`, mode `load` |
| `bloadreplay` | `misc\|loadgame.loadreplay` (Load Replay) | 106 | `ShowLoadGame`, mode `loadreplay` |
| `bencyclopedia` | `menu.encyclopedia` | 100 | `ShowUnitsStats` |
| `bsettings` | `gui\|menu.btn.settings` (Settings) | 104 | `EventSettings` dialog |
| `bmodman` | `mods.workshop` | 108 | opens Workshop URL |
| `beditor` | `gui\|menu.btn.editor` (Editor) | 107 | editor mode |
| `bexit` | `gui\|menu.btn.exit` (Exit) | 109 | `CloseQuery` |

- There is **no "Single Player" button/menu** in this build despite `gui|menu.btn.singleplayer` existing in the locale: "Random Map" (`cTagRandomMap`) opens the offline custom-game lobby directly (`eventmainmenu.inc` 64-77). On the first open it calls `_map_ResetMapSettings(gMap, bSingleplayer=True, bLoadFromProfile=True, ...)`, which restores the last stored `gProfileUserStruct.custommap` if present, otherwise creates the fresh default slot state; then `ShowCustomGame`. `[script]`
- Version string at the frame's bottom-right is `gui|version` with `%ver%`, `%dataver%`, `.svn` (`showmainmenu.inc` 151-173). The mod list and news panel are main-menu decorations; skipped. `[script]`

### Single-player navigation map

```
ShowMainMenu
 ├─ Random Map ─────────────────────────────► ShowCustomGame (offline "Custom Game")
 │                                               │ Start Game (cTagStartGame, Enter)
 │                                               ▼
 │                                           DoNewGame -> InitMapGen game
 │                                               │
Load Game / Load Replay ─► ShowLoadGame ◄──────┤ F10 / Game Menu: Load Game, Save Game
 │                           │ Load              │
 │                           ▼                   ▼
 │                         game ◄──────────── ShowMenu (F10, pauses offline)
 │                                               ├ Continue (Esc/F10)
 │                                               ├ Settings -> ShowSettings
 │                                               ├ Save/Load/Save Replay -> ShowLoadGame
 │                                               ├ Surrender -> modal -> _misc_Surrender
 │                                               ├ Statistics (only after win/lose)
 │                                               └ Exit to Main Menu -> modal -> main menu
 └─ Settings -> ShowSettings (same dialog; no game state)
in game: Esc / Pause -> ShowPause overlay ("Pause"/"Saving...")
victorystate != none -> ShowEndGame overlay -> Esc/close -> ShowEndGameStatistics
```

### Custom game lobby (`ShowCustomGame`, offline)

Title `misc|menu.customgame` = "Custom Game"; main window 1038 x 750. Left: player table (`Player` / `Nation` / `Team` / `Color` heads, up to 8 rows offline: slot 0 profile name, slots 1–7 AI combos). Right: map settings (`settings.text.header`, then rows for Season, Map Shape, Terrain Type, Starting Resources, Minerals, Map Size, Additional Options / value). Bottom: `Start Game` (tag 103), `Main Menu` (tag 101), and a close `btn.close` tagged 101; offline has no third button and no chat. Every control is documented in [lobby.md](lobby.md). `[script]`

### In-game Game Menu (`ShowMenu`) and pause overlay (`ShowPause`)

The Game Menu is a paper window centred over a 0.325-alpha black mask; heading `gui|menu.gamemenu` = "Game Menu" (serif 21, shadowed); buttons `btn.large`, serif 15. `[script]`

| Button | Tag | Condition / action |
|---|---|---|
| `bcontinue` Continue | 101 | Close menu, restore previous pause state |
| `btraderesources` Send resources | 111 | Shown offline/non-replay/non-scenario only while `victorystate=none`. Enabled when an existing human teammate exists (`team` equal and non-zero) and game time > 15 min (`15*60`); otherwise disabled with hint `traderesource.btn.disabled.hint` |
| `bsettings` Settings | 102 | Opens `ShowSettings`; hides the menu's mask first |
| `bsavereplay` Save Replay | 110 | `ShowLoadGame` mode `savereplay`; enabled if recording and not replay/query |
| `bsavegame` Save Game | 103 | `ShowLoadGame` mode `save`; enabled offline, not replay/query, `victorystate=none` |
| `bloadgame` Load Game | 104 | `ShowLoadGame` mode `load`; enabled offline (`not _net_IsOnline`) |
| `bsurrender` Surrender **or** `bstatistics` Statistics | 107 / 109 | Before game end: Surrender, modal confirm (`menu.btn.surrender` / `.approve`), tag 511 -> `_misc_Surrender(False)`. After win/lose: replaced by Statistics -> `ShowEndGameStatistics` (paused offline) |
| `bexittomainmenu` Exit to Main Menu | 105; 106 when `gProfile.bNewMapOnMainMenu` is true | Tag 105 opens confirmation modal `misc\|menu.exittomainmenu` (approve tag 510); tag 106 exits immediately. Either way `_misc_Surrender(True)` is called, then players are reset and `ShowMainMenu` opens |

- **Opening:** `F10` toggles `EventMenu` (`gc_gui_event_tagShow` / `Close`); showing the menu saves the old pause state and, offline, pauses the simulation (`SetProgressingPauseMode(True)`); closing restores it. `Escape` cancels placement modes/selection first, otherwise it calls `WritePause` (not the menu). `WritePause` toggles `GetProgressingPauseMode`, shows `ShowPause` when `gProfile.bShowPause` (default true) and not in screenshot camera. `[script]`
- **Pause overlay:** `ShowPause` is only a 0.325-alpha black mask plus a centred paper window (min 145x68 + padding) with text colour `0x400000`, serif 21. Text is `gui|text.pause` ("Pause"), `gui|text.saving` ("Saving...") while saving, or `gui|internet.waitplayerslist` + player list while waiting for online players. `Pause`/`Break` or `Ctrl+Shift+P` also toggles pause (online has a 120 s pause cooldown and pause count limit, `gc_pause_timelimit`). `[script]`
- **Speed keys:** `+`/`=` and `-` change `gProfile.igamespeed` in game (`_control_SetGameSpeedByMode`); `-` at mode 0 first pauses; at `+` from mode 0 while paused it unpauses. `]`/`Ctrl+Add` doubles the time speed only with the no-speed-limit cheat. `[script]`
- **Exit to menu** also resets speed to `gProfile.igamespeed` if it was changed (`eventmenu.inc` 100-101). `[script]`

### Load / Save dialog (`ShowLoadGame`)

Entered from main menu (`load`), Game Menu (`save`, `load`, `savereplay`), or end-game statistics (`savereplay`). Title is `misc|loadgame.loadgame`/`savegame` or `loadreplayhead`/`savereplayhead`; mode is `gint_gui_saveload_mode` (0 load, 1 save, 2 loadreplay, 3 savereplay). `[script]`

| Field / control | Detail |
|---|---|
| Saves list `saves` | Rows = save name + date, sorted newest first. Date string parsed as `dd.mm.yy hh:mm` from positions 0,4,7,10,13; row text is name (truncated to 230 px with ` ...`) + date |
| Selection | Clicking a row copies its name into the input box and updates `gstring_gui_saveload_name`, `gint_gui_saveload_ind`; the selected row's snapshot is shown |
| Name input `name` | `_gui_CreateInputBox`, 255-char max, prefilled with selected name; typing updates `gstring_gui_saveload_name`; Enter acts as confirm; empty name disables Save/Load (Load also needs a selected existing map) |
| Snapshot | 256 x 160 (height min 160 vs width/aspect) image loaded with `LoadMapSnapShotToMaterial(filepath,'misc.snapshot')` for the selected save/replay |
| Primary button | `Save`/`Load` (tag 101/102) — enabled when name non-empty and (save, or load with a selected map); modal confirm on overwrite/load (`loadgame.savegameapprove` with `%savefilename%`, `loadgame.loadgameapprove`, headers `...approveheader`) |
| Replay button | `Save Replay`/`Load Replay` (tag 104/105) — switches the same dialog's mode |
| `Delete` | Tag 103; modal `loadgame.deletesaveapprove` / `deletegameapproveheader` |
| `Close` / close button | Tag close/Esc; from end-game statistics reopens `ShowEndGameStatistics`; from main menu returns to `ShowMainMenu` + news |
| Checkbox | "To Replays"/"To Saves" (`loadgame.switchtoreplay` / `switchtoload`), disabled for saving in editor or an active scenario |

- Confirmed save calls `UserProfileSaveMap(name)`; load calls `UserProfileLoadMap(name)`; delete calls `UserProfileDeleteMap(name)` + refresh (`eventmodalmessage.inc` 78-130). These `User*` profile routines are native/engine-side (format `[open]`), per profile. `[script]`
- Autosave: `doprogress.inc` 524 — offline, `gProfile.bautosave` (default true), game started, not replay, `GameTime > 10` and `floor(GameTime) mod 450 == 0`, not paused, time factor < 100 -> delayed `DoAutoSave` (3 s), saves as `autosave`; `DoAutoSave` pauses, shows `ShowPause` with "Saving...", saves, unpauses. `F5` quicksaves as `quicksave` (offline, no query window, game not ended). `[script]`
- `writesave.inc` / `readsave.inc` are **not** the offline save format: they only record/read the save name, replay name and map name in an online network packet and call `UserProfileSaveMap` on clients. `[script]`

### Settings (`ShowSettings` / `EventSettings`)

Opened from the main menu or Game Menu (hidden behind the menu when in game); edits `gProfileTmp`/`gSettingsTmp` and applies to `gProfile` on Accept; Cancel/Revert/Default buttons exist (`cTagAccept` 90, `cTagCancel` 91, `cTagDefault` 92). Left tabs: `Video` (also the default tab), `Sound`, `Control`, `Hotkeys` (key binding tab exists but is commented out). `[script]`

Defaults from `_profile_SetDefault` (`scripts/lib/profile.script` 7-62): `[script]`

| Option (profile field) | Default | Notes |
|---|---|---|
| Game speed `igamespeed` | 1 | Values 0 Normal, 1 Fast, 2 Very Fast, -1 Adjustable (tools locale `CFG.VALUE.GAMESPEED.*`); lobby offline offers 0..2 and copies this value; in-game speed factors `gc_settings_gamespeed_0/1/2` = 7/10/14 |
| Autosave `bautosave` | true | Used by autosave rule above |
| Highlight under units `bbrushunderunit` | true | Visual |
| Search enemy in front `bsearchenemyinfront` | true | Gameplay unit target preference |
| Repeating unit production on left-click `binfiniteonleftclick` | false | Gameplay UI |
| `Z` selects all unit types `bselectallunitsonz` | false | Selection |
| Center squads on first row `bcenterfirstrow` | false | Squad placement |
| Mouse / wheel / key / middle-mouse scroll speed | 0.5 each | Sliders on Control tab |
| `bclipmouse` | true | Lock cursor to window |
| `bfreezoom` | false | Video tab, free camera (performance hint) |
| `bShowPause`, `bShowMiniMap` | true, true | Not in the settings panel; drive pause overlay and minimap at game init |
| `bNewMapOnMainMenu` | true | When true, Exit to Main Menu skips the confirmation modal (`_misc_SwitchInt(cTagExitToMainMenuApprove, cTagExitToMainMenu, ...)` -> tag 106) |
| Sound: `sndmute`, `sndmaster`, `sndmusic`, `sndambient`, `sndfx`, `sndvoice`, `sndinterface` | 0, 0.75, 0.75, 0.75, 0.75, 0.75, 0.5 | Sound tab: mute checkbox and volume sliders (clamped 0..1 by `_profile_ClampProfileValues`) |
| Video `displaymode` | `dmWindowFullScreen` | Windowed / Fullscreen / Windowed Fullscreen; preset, resolution, quality, vsync, light preset, free camera. Not detailed here |

### Profile (`ShowProfile`)

`ShowProfile` lists saved profile names, has a 256 px name input, and `Select` / `Delete` / `Create` buttons (event tags `cTagSelectCreate`, `cTagDelete`). Selecting an existing name loads and applies that profile; a new non-empty name creates it with `_profile_SetDefault` defaults and saves it. Default player name is `profile.name=''`, replaced with locale `gui|name.def` = "Cossack" by `_profile_ClampProfileValues` (line 519); empty profile name is invalid. The lobby uses the active profile name for slot 0 (`gMap.players[0].name := UserGetProfileName`, later `gmap.players[i].name<>''` fallback `UserGetProfileName`); saved games are per profile. Engine binary strings give the profile storage `.\data\profiles\` (`profile.cfg`, `profile.dat`) and replay folder `replays\` [exe]. Profile selection itself is not in the single-player v1 flow. `[script]`

## Measured checks

- Static cross-check done for this doc: every main-menu/Game-Menu tag in the `Show*` scripts was matched with its `Event*` handler (`showmainmenu.inc` vs `eventmainmenu.inc`, `showmenu.inc` vs `eventmenu.inc`, `showloadgame.inc` vs `eventloadgame.inc`, labels read from `locale/en/*.txt` + `locale/needloc/*.txt`). No original-game screenshots, timings or runtime measurements were taken; nothing here is `[measured]`.
- Existing repo checks relevant to the R1 end-game path (read, not run for this doc): `tests/Hussars.Tests/SkirmishTests.cs` asserts `ResigningLosesAndEliminatingTheOtherPlayerWins` and the headless bot game; `MapGeneratorTests` covers map settings at generator level. There is no Unity EditMode/PlayMode test for any menu screen. `[script]`

## Open questions

- No "Single Player" menu exists in these scripts; confirm against a running install whether a launcher/store build adds one outside `menu.inc`. `[open]`
- `UserProfileSaveMap` / load / delete, save-file format, snapshot format and the contents of `profile.cfg`/`profile.dat`/replay files are engine-side and not decoded. Binary strings locate profile storage at `.\data\profiles\` (`profile.cfg`, `profile.dat`) and replays at `replays\` [exe]. `[open]`
- Exact settings dialog layout (columns, slider ranges, resolution values) was only skimmed; only gameplay/sound defaults are recorded. `[open]`
- Whether `_gui_CreateInputBox` filters characters in save names/length and whether `ShowProfile` is reachable from a single-player menu button are not traced. `[open]`
- `bShowPause` and `bShowMiniMap` have no visible controls in `showsettings.inc`; where they are edited (if anywhere) is unknown. `[open]`
- Date string format and timezone used by save dates are engine-side. `[open]`

## Implementation impact

First playable shell (rough, `MainMenu.cs`, `GameShell.cs`, `SkirmishGame.cs`, `SkirmishSave.cs`). Based on the scripts above, not compared with the running original menu.

| Original screen / flow | What exists | Missing |
|---|---|---|
| Main menu | `MainMenu`: the original's `mainmenu_art` and `logo_small` pictures, buttons New Game (last lobby settings, new random map), Load Game, Skirmish Editor (the Custom Game lobby), Quit. Asks for the Cossacks 3 folder when it finds none | Campaign, Multiplayer, Tutorial, Encyclopedia, Settings, Profile, version/news strip, original button art (plain IMGUI buttons in the original's text colour) |
| Custom Game lobby ("Skirmish Editor") | Player rows (you + up to 7 AI, None/Normal/Hard/Very Hard/Impossible), Season, Map Shape, Terrain Type, Starting Resources, Minerals, Map Size, seed and "new random map every game"; choices remembered in PlayerPrefs like the profile's `custommap` | Per-slot nation, team and colour (one nation, no teams in the sim), AI difficulty (stored, not used), Additional Options (start options, peace time, population limit ...), game speed list |
| In-game Game Menu | Esc (when not placing) or F10: Continue, Save Game, Load Game, Exit to Main Menu (confirm), Quit to Desktop; pauses the game | Settings, Surrender, Send resources, Statistics; pause overlay text; Space-pause still works without a label |
| Load/Save dialog | Saves in `<persistentDataPath>/saves/*.hsav`: lobby options + tick + every human order (`SkirmishSave`); loading regenerates the map and replays the orders (a checksum tells when the sim rules changed) | Autosave every 450 s, replays list, save screenshots/thumbnails, saves surviving a sim change; original profile/save storage strings are `.\data\profiles\` (`profile.cfg`, `profile.dat`) and `replays\` [exe] (formats open) |
| End-game dialog | "Victory!"/"Defeat" box with a Main Menu button | Statistics pages |

### Update 2026-12-15 (implemented)

`MainMenu`: New Game opens the full Custom Game lobby, Load Game lists saves with map/player/nation/team metadata, Delete confirms; lobby settings (including slots and rules) persist in PlayerPrefs. `SkirmishGame`: per-slot colours, allied fog visibility, Winter terrain, Game Menu with Continue/Save (overwrite confirm)/Load/Surrender (confirm)/Exit (confirm)/Quit, F5 quicksave, autosave every 450 game seconds, and a visible warning when a save replays to a different checksum. New Game no longer bypasses the lobby.
