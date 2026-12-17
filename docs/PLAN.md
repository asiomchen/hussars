# Native Cossacks 3 engine for macOS (Apple Silicon) — plan

Name: **Hussars Engine** (repo `hussars`). Sister project: the **Hussars AI** mod for the original game (repo `hussars_ai`). The name avoids GSC trademarks.

**Approach:** rebuild the engine from scratch the way C3 Unofficial does, on **the same stack: Unity + DOTS**. The engine ships **no game content**. Every player already owns Cossacks 3, and the engine reads the original files from their own install.

**Priority: single player.** v1 is skirmish against the AI on random maps, plus save/load. Multiplayer is designed for, but built only after v1.

---

## 1. Comparison

Same categories as C3 Unofficial's own comparison page (https://coordinator.c3-game.workers.dev/compare, which compares their Beta 0.4.0). The first two columns paraphrase that page; the third is this plan.

### Platforms

| | Cossacks 3 | C3 Unofficial | Hussars |
|---|---|---|---|
| Windows | ✓ | ✓ native x64 | ✓ later |
| macOS | ✗ | ✓ native Apple silicon | ✓ **native Apple silicon, signed and notarized (primary)** |
| Linux | Partial | ✓ native x64 | ✓ later |
| Getting it | Steam or GOG | Free; launcher finds your Cossacks 3 folder | Free; finds your install, **reads files directly (works from the Mac Steam download, no Windows exe needed)** |

### Engine

| | Cossacks 3 | C3 Unofficial | Hussars |
|---|---|---|---|
| Engine | GSC in-house (Delphi, DWScript game logic) | New engine on **Unity + DOTS**, built for very large battles | **Unity 6 LTS + DOTS** (Entities, Burst, Jobs) |
| Source | Closed | Not published | **Open source** |
| Headless simulation | — | Not stated | ✓ **AI-vs-AI games without graphics, for testing** |

### Single player (our priority)

| | Cossacks 3 | C3 Unofficial | Hussars v1 |
|---|---|---|---|
| AI | 5 difficulty levels; weak on water | 5 levels; plays the whole game incl. naval warfare and island landings | 5 levels; vanilla-like baseline, then **Hussars AI** (water, fleets, landings) |
| Maps | Up to Huge | Adds giant, colossal, titanic; 18th-century ships | Original sizes first; bigger later |
| Match rules | Original | Adds Back to War rules, pre-start pause, hidden names/scores | Original rules first |
| Save / load | ✓ | Breaks between betas | ✓ **versioned saves** |
| Camera | Rotation only via hidden chat command | Free rotation, touchpad support | Free rotation, **trackpad-first (MacBook)** |
| Interface | Original | Optional helpers (badges over buildings and ships) | Original look; optional helpers |
| Campaigns / historical battles | ✓ | Not stated | After v1 |
| Map editor | Limited | Fuller editor (selection tools, mirroring, templates, history) | After v1 |
| Mods | Steam Workshop | Workshop; partial support for original mods; advanced mods planned | Luau mods after v1 |

### Online play (after v1)

| | Cossacks 3 | C3 Unofficial | Hussars (planned) |
|---|---|---|---|
| Network model | Lockstep | **Authoritative server**; each player gets only what they can see | Authoritative server, like C3 |
| Network technology | GSC online server | Valve GameNetworkingSockets, TURN relay fallback | Same (GameNetworkingSockets + TURN) |
| Finding games | Rooms, ranked, quick match | Rooms browser, global chat, Steam/Discord sign-in | Rooms browser |
| Dedicated servers | Community LAN server only | Anyone can host; Docker image | Headless server build (the headless sim is a head start) |
| Match size | Up to 8 players | 16 players, 4 spectators, 8 teams | 8 players first |
| Rejoin / spectate / replays | No rejoin; limited spectating; replays | Rejoin; live/delayed spectating; replays with seek and rewind | Later |

**Why the same stack makes sense:**
- It's **proven for this exact game**: C3 Unofficial (built "extensively" with AI help, by its own disclosure) went from a first demo (Oct 28, 2026) to native Mac, Windows and Linux betas in about six weeks.
- Unity builds natively for Apple silicon and renders with **Metal**; DOTS handles tens of thousands of units.
- Following C3's **authoritative-server** model for later multiplayer means the simulation **doesn't need bit-identical results across ARM and x86**. That removes the hardest constraint of lockstep (fixed-point maths everywhere) and keeps single-player development simple.

**What we do differently:** Mac-first with signed builds; no dependency on the Windows exe; open source; a headless simulation shared with Hussars AI.

**Trade-offs of Unity:** Unity Personal is free up to $200,000 revenue/funding per year, far above a free fan project. The engine is closed and its terms can change, so the game rules live in plain C# (`src/`) and Unity is used for presentation.

---

## 2. Ground rules

1. **Users bring the game:** Steam on macOS, Windows or Linux, and GOG. The importer never runs `cossacks.exe` or the editor.
2. **Nothing from GSC in the repo or builds.** The import cache stays on the user's machine.
3. **Game logic is rewritten, not emulated.** The original scripts in `data/scripts` are the **specification**; unit data is imported from the files.
4. **Close to the original, not bit-exact.**
5. **Reproducible single-player runs:** the same seed on the same machine gives the same game. That's needed for AI testing and saves; cross-machine determinism isn't.

---

## 3. Architecture

```
 user's Cossacks 3 install (read-only)
          │
          ▼
 ┌────────────────┐  first run / after game updates   ~/Library/Application Support/Hussars/cache/
 │ Importer (C#)  │ ───────────────────────────────▶  units, nations, meshes, textures,
 └────────────────┘                                   animations, sounds, locale, generator data
                                                                    │
 ┌──────────────────────────── Hussars (Unity 6 + DOTS) ─────────────┴────────────────────┐
 │ Simulation (C#, Burst, ECS)        │ Presentation                                      │
 │ 32 ticks/s · seeded RNG            │ URP on Metal · Entities Graphics                  │
 │ movement · flow-field pathfinding  │ GPU-instanced units · terrain · water · fog       │
 │ formations · combat · economy      │ UI Toolkit HUD with original textures             │
 │ map generator · save/load          │ audio · input (trackpad-first) · menus            │
 │ AI (vanilla-like + Hussars AI)     │                                                   │
 └────────────────────────────────────┴───────────────────────────────────────────────────┘
   after v1: authoritative server (headless build) · GameNetworkingSockets + TURN · Luau mods
```

### Stack

| Part | Choice |
|---|---|
| Engine | **Unity 6 LTS** (latest LTS at P0), Apple silicon editor |
| Simulation | **DOTS**: Entities, Burst, Jobs; core rules in plain C# so they also run headless |
| Rendering | URP + Entities Graphics, GPU instancing; Metal on macOS |
| UI | UI Toolkit, skinned with the original HUD textures |
| Saves | Versioned binary snapshots of the ECS world |
| Format research | **Python with uv** (as in Hussars AI), ImHex / Kaitai, Blender |
| CI | GitHub Actions, macOS arm64 runner |
| After v1 | GameNetworkingSockets + TURN, authoritative headless server, Luau for mods |

### Repo layout

```
hussars/
├── unity/                    ← Unity project (presentation, UI, audio, input, import UI)
├── src/                      ← plain C# libraries
│   ├── Hussars.Formats/       readers for each original file format
│   ├── Hussars.Importer/      find install, check version, build cache
│   ├── Hussars.Sim/           rules, map generator, save/load
│   ├── Hussars.AI/            AI players
│   └── Hussars.Headless/      AI-vs-AI games without graphics
├── tools/                    ← Python (uv) format research scripts
├── docs/formats/             ← our documentation of every reversed format
└── tests/                    ← unit tests + parity tests vs the original
```

---

## 4. What the importer reads

From `data/` (~7.7 GB). Status as known from the Cossacks 3 Almanac:

| Data | Where | Format | Status |
|---|---|---|---|
| Stats, constants, nations, upgrades | `scripts/`, `objects/*.parser` | Text, cp1251 key-value | Understood |
| Localisation | `locale/` | `.loc` / `.lng` | Understood |
| Animation tracks | `animations/*.aaf` | Text (32 frames = 1 game-second) | Understood |
| Map generator | `gen/` | `generator.cfg`, `.tga`, `.bmp` | Mostly understood |
| Placement stamps | `pattern/*.pattern` | Binary, documented | Understood |
| Textures | `materials/`, `terrain/`, `hud/` | `.dds`, `.mat` | DDS standard; `.mat` to reverse |
| **3D models** | `actors/` (5,220 files) | `.actor`, `.tlf`, `.lib` | **Undocumented: biggest risk** |
| Sounds | `sounds/` | `.ogg` + `.snd` | OGG standard; index to reverse |
| Particles, env, water | `pfx/`, `env/`, `water/` | Mixed | Reverse or recreate |
| Historical maps | `maps/*.map` | Binary | After v1 |
| DLC | `dlcs/*/data` | Same formats | Same importer |

---

## 5. Milestones (single player first)

One person, part-time, with AI coding help. Each phase has an exit check.

**Where things stand (2026-12-16, HEAD `a00d3ae`, 113 commits):**

| Phase | State |
|---|---|
| P0 Foundations | Done; legal advice before a public release still open |
| P1 Importer | Done: 714/714 units match the almanac |
| P2 3D formats | Done: all four test models animate in Unity |
| P3 Rendering | Features in; exit (10,000 units at 60 fps on a MacBook Air) not yet measured on an Air |
| P4 Map generator | Ported, desert included; the 14 `maps.csv` rows still wait for the original's map saves |
| P5 Simulation core | Done, and grown since: towers fire, repair, priests heal, capture, market with price drift, artillery direct hits on buildings, buildings and trees block paths, population cap, peace time, teams, walls/gates, ports and ship production, ferry boarding/landing and fishing. Missing: fire, garrisons, mercenaries, water squads |
| P6 Parity on Windows | `parity-run`: 64 rows inside tolerance, 1 outside (`c_pike_mirror` hp of side B: ours 2693, original 502, over 10 seeds; the 3-seed test passes); 4 combat/timing rows and all 14 map rows unmeasured. The long tail moves into the iteration loops below |
| Rough skirmish (R1) | Every step built (bridge, input, HUD, victory, AI port) and a Windows player builds; the exit (a 20-minute game played to victory) has not been shown |
| Make it a game (R2) | Mostly done, launcher included (`launcher-plan.md`); walls/gates are in (2026-12-16), ports/ships (2026-12-17, `PortNavalTests`), ferries boarding/landing and fishing (2026-12-17, `FerryFishingTests`, visual checks in `build/references/hussars-phase3b-2026-12-17/` and `hussars-phase3b2-2026-12-17/`), controls and building menus in (2026-12-17, Phase 3C: production batch/infinite/cancel with Shift/Ctrl/Alt modifiers, right-click cancel, rally points, peasant build grid from records, selection/context clicks, HUD/menu click blocking; `ProductionQueueTests`, visual checks in `build/references/hussars-phase3c-2026-12-17/`), playtest fixes in (2026-12-17: upgrade icons, desert ore/ore markers/mine pit lift, wheat field visuals/shadows/field2-3, workfood/workstone/construct harvest animation, fresh lobby Thousands 5000, resource bar `value (workers)` without `/m` deltas, no giant wheat at map center, freeze/performance and parallel import/path work; visual checks in `build/references/hussars-fixes-2026-12-17/`), mine/market pass in (2026-12-17, Phase 3D: common mine icon resolves nearest gold/iron/coal deposit, mine stone/field clearance `envRad=0`, mine panel `Gold/Iron/Coal`/`Inside`/`Max. Inside` + inside icons + current-level upgrade filter, original 9-column market layout with sell/buy grids, Supply/Demand, amount/preview, ±10..±10000 buttons Shift×100, accept/clear icons and tooltips, `MinePlacementTests`, visual checks in `build/references/hussars-phase3d-2026-12-17/`); open: water squads, control-grid buttons/build hotkeys and real-mouse verification; sound, health bars, order markers, missing order types and end-game statistics are in |
| World feel (R3) | M2 fog and M3 placement mostly done; M1 visuals (look pass: ground/foliage) and M4 HUD art/fonts progressing (checkboxes below) |
| P7 | Mostly covered by R1/R2; open: playing a game through; sound, order types and end-game statistics are in |
| P8 AI | `ProgressAi` port: economy/build order, towers, trade, unit grades, strategy flags, defenders/guards/5-unit raid and war AI (refill, escorts, squads, endgame targets, land-reachability target filtering) in; still missing diversions/sabotage, topology zones, naval AI/ships |
| P9, P10 | Not started |

**Health (2026-12-16, after N0):** `dotnet test Hussars.slnx` was 234 pass, 1 skipped (map statistics), 0 fail at N0; after the latest N2/N3/Phase 3A/3B-1/3B-2/3C/playtest-fixes/3D batches it is 380 pass, 1 skipped, 0 fail. The AI checksums below changed with the AI batches. Headless, seeds 1 to 3 at N0 (no crash, checksums repeat):
- `--ai 2 --minutes 20` (England): 12 to 17 buildings and 40 to 113 soldiers a bot; food gathered about 180k a bot by 20 minutes (still the overproduction question). Seed 1 checksum `9eb38adae040d7b4`, unchanged by N0.
- `--ai 4 --nations eng,rus,fra,random --teams 1,1,2,2 --minutes 10`: `random` gives `rus`, `ukr`, `swi` on seeds 1 to 3; every bot trains 18 to 41 soldiers; no one is eliminated.
- Every playable nation against England, 10 minutes: every nation trains soldiers. Weakest Spain (12 to 22) and England itself (18 to 36); Poland (142 to 152), Scotland (103 to 112) and Portugal (58 to 104) far ahead of the rest (40 to 90), a balance question for N2.

The core of P4–P5 is checked against the original, measured on Windows (P6); the rest is still our reading of the scripts and is measured when play needs it.

### Next immediate phases (planned 2026-12-16)

R1's parts are built but its exit was never shown, and the audit's blocker "a skirmish can't be won" is only half fixed (artillery now kills buildings, but bots never eliminate each other). So the next steps prove the game is playable to the end, then make the AI's war good enough to lose to, while the Unity side fills the sensory gaps. N2 and N3 own different files (`src/Hussars.AI` vs `unity/Assets`) and can run side by side.

**N0 — Baseline and quick fixes (1–2 days).**
- [x] Ukraine trained no soldiers: the original trains Ukrainian infantry through the musk17 role (serdiuks) and has no infantry17, while the port asked for pikemen. Ported the Ukraine and Algeria branches of `_ai_RequestUnitsProduction`, the nation's own wood/stone split (Ukraine 80/20, Turkey and Algeria 50/50 on Normal resources, Russia 75/25 until 4 barracks) and the Russia/Poland food table; the nation now comes from the centre's sid, because peasants are shared (`peatur` is Algeria's too, `peaspa` Venice's, Portugal's and Piedmont's), which also fixes their upgrade ids. Ukraine: 8 to 18 soldiers at 10 minutes against Turkey, 28 to 37 against England.
- [x] Nation sweep: Spain stalled too (0 soldiers): the role map was first-wins, so Spain's infantry17 was the disabled `pikeman`; the original's `_ai_InitInitialLists` is last-wins (`pikemanspa`). Fixed in `AiNation`. Headless now rejects hidden nations (`tat`, `lit`) up front instead of crashing.
- [x] Random nation and random terrain: the engine LCG gives nearly the same first draw for nearby seeds, so seeds 1, 2, 3 all gave `rus`. `SimRandom.ForChoices` mixes the seed first. Saves with a random slot from before this change re-resolve differently (the load warns).
- [x] `c_pike_mirror`: a real deviation, not a tolerance problem: ours gives side B 9 of 10 fights with 45 men left, the original split 2 to 1 for side A with 25 to 33 left. Kept as a failure (`p6-notes.md`, `sim.md`); the scan-order bias goes to the tuning list.
- [x] Desert: no change needed. `terrain.presets` has only the Summer and Winter sets and the Summer set holds the sand tiles the desert generator writes, so Desert renders through Summer as in the original (Autumn and Spring too).
- [x] Deleted `StarterBot.cs`.

**N1 — Show R1's exit (about 1 week).**
- [ ] Play the Windows player by hand: lobby, 1v1 against Normal, to victory or 30 minutes; write the three worst problems into this plan. Needs a person at the machine: the tool cannot click in the game (next item).
- [~] First hand play (2026-12-16, Poland 1v1 against Normal, about 1:20 of game time; screenshots and log in `build/references/hussars-play-2026-12-16/`, no errors). Problems found: (1) buildings did not open their panels: a click picked a building only within 48 px of one point 3 m above its centre, so at 2560 px most clicks on a hall missed. `SkirmishInput.Pick` now tests the building's screen box (builder-outline footprint, 2.5 radii high). (2) Edge scrolling was off until Tab; the original scrolls from the start with 8 px edge strips (`cameracontrol.inc` `cMargin`), now on at 8 px. The original's 24 px corner squares are not ported. (3) Trees look off: thin, dark, spiky crowns against the original's full leafy ones. The forest kinds are right (`dogenerate.inc` forces conifers, "Ground and tree mix" in `rendering-comparison-2026-12-15.md`); still open are the inherited 0.5 tree scale, alpha thinning in the mip levels, alpha-to-coverage and the hard shadows. Fixes (1) and (2) are built but not yet tried by hand.
- [x] Original reference game (2026-12-16, Poland against a Normal Russia to 17 minutes): `reference-play-2026-12-16.md`, 13 chosen frames in `build/references/c3-poland-2026-12-16/`. New references for selection rings (small; yellow selected, blue unselected group members), the pikemen square with officer and drummer, mixed forests with undergrowth, ore plates and mines, the map edge, the adviser panel, the enemy AI base at 15:46, and burning buildings with health bars (N3).
- [x] Look pass, first step (2026-12-16): alpha to coverage on foliage, HDR, SMAA, soft shadows High at strength 0.7, small soft-edged selection rings and a soft glow under selected buildings (`rendering-comparison-2026-12-15.md` "Look pass"). Frame time with these not measured yet.
- [x] Launcher acceptance through `HUSSARS_AUTO` (2026-12-16): `HUSSARS_MENU=start` with the new `HUSSARS_LOBBY=<SkirmishOptions.Encode text>`, a mixed 2v2 (pol + ukr against tur + swe, Normal), saved at 60 s and loaded: "1941 ticks replayed, state matches", and the game ran on after the load. The step goes save then `load` straight from the game: after `exit` the menu would read `HUSSARS_MENU=start` again and start a new game. The lobby rolls a fresh seed on every start (7 asked, 887812 played), so a scripted run cannot pin the map through the lobby.
- [x] Synthetic mouse (2026-12-16): the tool's input reaches the window (the title-bar right-click opens the system menu, Esc opens the game menu, and one click on the in-game menu's Continue worked), but Unity's client area stops taking the tool's mouse: no clicks on the main menu, and hover froze on New Game while the cursor moved. The original game did the same on 2026-12-14 (input only for a second or two after a real click), so this is the tool's injected mouse, not our code. Tool-driven checks go through `HUSSARS_AUTO` (`move=<dx>,<dz>` added for movement); a real win needs a person. Found on the way: the HUD's top-right "Game Menu" was a label with no click handling; it now opens the menu.
- [x] Visual check against `build/references/c3-poland-2026-12-15/` (scripted Poland 1v1, shots 01–12 under the same numbers): the hall faces as in the original (entrance steps to the bottom-right) and the peasant build grid is 6x3 with the right cells. Three differences left: (1) the arrival after a move is a loose, staggered cluster, not the original's even 3x6 block with rows across the walk direction; (2) selection rings are about twice the original's size and overlap, while the original's sit under the feet; (3) the hall's selection is a thin yellow circle, the original a soft yellow glow on the ground. The start delay is not measurable from 2 s shots, and the mine plate lift was not in frame: both still unchecked.
- Exit: one recorded win against the AI in the player, and the save/load round trip passing.

**N2 — An AI that wins games (P8 core, about 2–3 weeks; `src/Hussars.AI`, `ai.md` backlog).**
- [x] Armies refill after losses and escort artillery with infantry (audit open item 1); target the buildings that end a player (`endgame.md` rule). `WarAi` refills surviving armies (including below the minimum) to `armyMaxCount`, requires/refills an 8-infantry screen for gun armies and targets enemy peasants and finished town centres first; 8 tests in `AiWarTests`.
- [x] Officers, drummers and officer squads (backlog 10), through `World.FormSquad`. Roles 21/22/50/51 imported; `EconomyAi` asks for drummer then officer after infantry; `WarAi` forms officer+drummer squads with the largest fitting formation from the session's `Formations` table (now passed by `SkirmishSession` and headless `GameCommand`).
- [x] Towers (backlog 9) and market trades (backlog 8): the sim parts exist now. Tower demand/placement/upgrade loop and the main initial/famine/surplus/do-not-starve market trades in `EconomyAi` (14 tests in `AiTradeTowerTests`; regional/15-min trade blocks and `_ai_GetTowerPos` remain shortcuts in `ai.md` rows 8–9).
- [ ] Food overproduction: compare the AI's peasant and field counts at 5, 10 and 20 minutes with the original (question for the next Windows visit), then fix the food target or the yield.
- [x] The 2.4 s think interval with a per-player stagger (backlog 1); this changes every checksum, so do it once and record a new baseline. `ProgressAi.ThinkIfDue` runs every 2.4 game seconds with first due `player*0.25 + 2.4`; both session and headless tick callers use it (`AiScheduleTests`; seed 1 20-min baseline `a0b90fa3d166b5c9`).
- Exit: in 40-minute headless games, seeds 1 to 3, a bot eliminates the other in at least two of three, and no nation stalls. Met on 2026-12-16 for England vs England after the scheduler: seed 1 eliminated at 25 min, seed 2 at 20 min, seed 3 had no elimination by 40 min (18 vs 222 units); 40-minute runs finish in 10–16 s after the `PathGrid` field-cache fix. A 40-minute sweep of every nation was not run.

**N3 — Sound and feedback (about 2 weeks; `unity/Assets`, alongside N2).**
- [x] Sound: reverse the `sounds/*.snd` index (the `.ogg` files are standard), then unit acknowledgements, gunfire and cannon, construction, music. `.snd` is struct text; `SndReader` parses all 325 clips, `SkirmishAudio` plays nation music, selection/order acks, weapon shots, construction and build-complete clips (docs/formats/sound.md). Player log shows the index and music decoded with no warnings; real speakers were not listened to in the automated check.
- [x] Health bars on damaged units and buildings, move and attack order markers, resource bar workers counter. Checked in scripted player shots under `build/references/hussars-feedback-2026-12-16/` (damaged house + peasant bars, green move ring/cross, red attack ring/X); the red/green per-minute income deltas were later removed to match the original `value (workers)` bar (2026-12-17).
- [x] Missing orders: attack-ground, guard, patrol, Shift order queue; the original's Pause and Ctrl+S keys. Pause / Ctrl+Shift+P pauses (Space centres selection), Ctrl+S stops, A attack-move, R attack-ground, G guard/cancel, P patrol, Shift queues up to 12 orders with replay/save log ops (`Orders.cs`, `OrderTests`, 7 tests; shortcuts in `docs/ui/input.md`/`docs/sim.md`). Visual markers checked in `build/references/hussars-wave1-2026-12-16/` (attack-ground red ring/X, guard/patrol/queued green markers).
- [x] Port, Wall and Gate build slots: disable them with a reason until the sim has the rules. Darkened cells in the peasant 6x3 grid with a hover reason; visual shot `05_panel_slots.png` shows the greyed cells (tooltip hover needs a real mouse).
- [x] End-game box with the original statistics and score (`ui/endgame.md`). Original win/lose paper box, Esc -> Statistics, Backspace -> spectator, Game Menu Statistics entry; `ObjProp.score` imported and tracked (spawn/capture/loss/kill), 5 s population/score samples, spend/market/produced/lost stats and the three-page Statistics flow: Population and upgrades graph, Score Dynamics graph, Statistics tables, Prev/Next, upgrade completion timestamps (`EndGameScreen`, `EndGameTests`, `HUSSARS_END_PAGE` screenshot hook). Visual check under `build/references/hussars-endgame-2026-12-16/` (dialog/stats/spectator) and `hussars-wave2-2026-12-16/` (pages 0/1/2). Shortcut: upgrade markers are labelled cells not icons, no replay/save-replay buttons.
- Exit: a game played in the player has sound and the original's in-world feedback.

**N4 — Next Windows visit (when about ten questions are open).** Checklist and empty results tables: [n4-notes.md](n4-notes.md). Open: the 14 `maps.csv` rows, `c_pike_line` and `c_pike_hold`, `v_mortar_building`, the original AI's timeline (peasants, fields, soldiers and buildings at 5, 10 and 20 minutes) for N2, and the movement start delay and arrival block. Walk speed: the five plan rows (`walk_pikeman`, `walk_peasant`, `walk_cuirassier`, `walk_hussar`, `walk_cannon`) are already recorded in `tests/parity/timing.csv` (`p6-notes.md` "pikeman only" is stale); only optional distinct-step families (swordsman, mortar, multicannon, other ships) remain listed in the checklist. Also listed there: the difficulty-gate/famine/rebellion questions and AI log checks (section 7).

After N1–N3, the plan continues with the iteration loops below, then walls and gates, ports and naval (P9).

### Plan change (2026-12-14): a rough skirmish first, then iterate

P6 has measured the core numbers (single units, land and sea fights, gathering, mills and fields, mines, build and train times, prices, upkeep, famine, five academy upgrades) and the sim passes them. The rest of P6 (other mechanics, maps, visual references) is a long tail, and nothing in it blocks a first playable game. So the order changes: **get to a rough skirmish in Unity, then iterate** with parity, AI and polish in short loops, each loop ending in a game that still runs.

1. **R1 — Rough skirmish (the next milestone).** One land map from the generator, you against one AI, in the Unity app on the Mac. Only what a game needs: camera, box select, move, attack, gather, build (a few buildings, placed on a grid), train, a research button, resource bar, simple victory and defeat (all buildings and units gone). The AI is the existing placeholder bot grown just enough to gather, build and attack in waves. Placeholder UI, no lobby, no sound, no save. Exit: a 20-minute game from first peasants to victory, started with one command, without a crash. Steps, in order:
   - [x] Unity bridge: `Hussars.Skirmish` (session, bot, commands, victory; tested headless) and `SkirmishGame` in Unity, which steps it in real time and draws every unit, building and tree with the P3 renderer. Runs in the editor (menu Hussars/Play skirmish, `SkirmishRun.Batch`) and as a Windows player (`tools/build_win.ps1` → `build/Hussars-win64.zip`); unit facing, scale and construction stages were fixed from batch screenshots (`HUSSARS_SHOTS`).
   - [x] Input (`SkirmishInput.cs`): select, move, gather, build, train, research, rally, repair, capture, market trade, idle-peasant select, control groups, squad keys. Missing against `ui/input.md`: attack-ground, guard, patrol and attack-point orders, Shift order queue, the original's Pause and Ctrl+S keys.
   - [x] HUD (`Hud.cs`): resource bar with the original icons and worker counts, population, clock, event log, the original-layout selection panel, minimap. Original art and fonts are R3 M4.
   - [x] Victory and defeat (original elimination rule, `CheckEnd`); end box with a Main Menu button, no statistics or score; restart goes through the lobby.
   - [ ] **Exit not yet shown:** nobody has played a whole game to victory in the player. The tool cannot click in the game (its injected mouse is ignored, as with the original; N1), and headless bots do not eliminate each other in 40 minutes (`audit-2026-12-15.md`).
   - [~] Port the original AI instead of growing the placeholder: `progresseconomicai.inc` and `progresswarai.inc` (8,200 lines) in `data/scripts/units/global.inc/`, run each second per player (`ProgressAi` in `Hussars.AI`). **Ported so far:** the peasant job split and the food table (`_ai_GainResourcesByPeasants`: an absolute count of food peasants, 12/21/27/36/45 x 1.3 by peasant count, then 60/40 wood/stone); food from the mill's fields; the build order of `_ai_BuildHouses` as `_ai_TryUnit` ideas worked through last to first (12 foundations at most; roles and requirements from the nation's `members`, `membersairole`, `accesscontrol`, `fixedproduce`); mines on the map's ore deposits with peasants sent in; the ungated economy upgrades (`_ai_MakeUpgrades`: food140, reaper, whead1-3, bricks, fort), which also gate unit production exactly as in the original; unit production (`_ai_RequestUnitsProduction`: peasants, priest, pikemen then musketeers, reiters, artillery from two depots); and a reduced war (`WarAi`: an army forms when 36 pikemen, 16 musketeers, 16 horse or 1 cannon are free, and marches to the nearest enemy building). Headless, two bots build up, mine, train 40 to 110 soldiers each and fight to a standstill in 30 minutes. **Not yet (checked in code 2026-12-16):** officers, drummers and squads (so no formations), the upgrades gated by unit upgrade levels (fields, wood, horse, stone, armour, artillery), `_ai_TryUnitUpgrade`, trade (the sim market exists now), towers (the sim towers fire now), defenders (`_ai_ProgressDefenders`), the topology zones and the target choice of `_ai_ArmyMakeLandBattleLink`, walls, ships, diversions, the 2.4 s think interval. Each bot uses its own nation's roles and upgrades; the common upgrade prefix (`eur`/`rus`/`tur`) is resolved per nation, which got Russia training soldiers (a00d3ae); Ukraine and Algeria now train their own infantry and every nation uses its own wood/stone and food shares (N0); the Ukraine, Turkey and Algeria branches of the build order (mines, barracks counts) are still the European one. Difficulty: each bot plays its lobby level (lobby Normal..Impossible = internal 0..3), with the original training-speed factor 0.3/0.5/0.75/1.0 and the bricks1, fort and easy-artillery gates; the other difficulty gates (unit upgrade caps, towers, mercenaries, divers, famine and rebellion odds) wait for the parts they gate. Wood shortage fixed (mines no longer take the wood and stone peasants below 60 % of the non-food peasants): 20 buildings and 80 to 90 soldiers per bot at 20 minutes. Known oddity: food is hugely overproduced (160k gathered by 20 minutes), so the sim's farm yield is worth checking against the original. Details in the class headers and `ai.md` (ordered backlog). `StarterBot` is deleted.
2. **R2 — Make it a game.** Fill the gaps found by playing R1: fog of war, walls and towers if missing, squads and formations on the keyboard, control groups, pause and speed, save and load, lobby, sound. Done: control groups, pause and speed, save and load, lobby with AI difficulty, rally points, idle peasants, and squads (an officer forms one of nearby soldiers with a drummer; cavalry and artillery form squads without officers; J/K/L change infantry or cavalry formation; squads move as a block). Squads also fill (F), disband, stand ground (S, C; hold mode after 37.5 s) and break up below a quarter. Loose units can also hold position; original per-type default stances remain to be imported. Also done since: fog of war for the human (R3 M2), towers that shoot, repair, priest healing, capture, market trade with a panel, artillery damage to buildings, paths around buildings and trees, and the full launcher (`launcher-plan.md`: per-slot nation, team and colour, game rules, surrender, autosave, quicksave). Still open: walls and gates (empty build slots, no sim rule), ports (the icon does nothing), **sound and music (no audio code at all)**, health bars over damaged units and buildings, move and attack order markers.
3. **Iteration loops** (repeat; each is a week or two):
   - Play, write down what is wrong or boring, fix the worst three.
   - Batch the Windows measurements: keep a list of questions the play turned up; do one Windows visit when it holds about ten, not one visit a question. The remaining P6 rows below are that list's first entries.
   - AI (P8) grows from the `ProgressAi` port, measured by AI-vs-AI batches (seeds 1 to 3).
   - Naval and depth (P9) when land play is good.
   - Visual parity passes when a screen looks wrong, not as a block.

P6's exit changes to match: it needs the rows marked done below and the parity test passing; everything unticked in P6 moves into the iteration loops above, to be measured when play needs it. P7 is split: R1 and R2 above are its first two steps. Release (P10) does not move.

### Phase R3 — World Feel: visuals, fog and building placement (starts after R1/R2; ~6 weeks)

Benchmark: C3 Unofficial gameplay video (Cossacks 3 remake, Islands 2x, Autumn, New Terrain mod, 2026-12-14 review). What makes it read as Cossacks 3: a grounded, shadowed, lush world (dense mixed forests, textured grass with patches, detailed shores and dark-to-turquoise water, building/unit shadows, warm lighting); soft white cloud fog around the revealed area with a black minimap; original HUD art, fonts and `value (workers)` resource bar; visible construction stages and world feedback. Building placement ghost frames were not in the sampled video; its target is the documented original placement rules plus remake-level readability. Reuse `docs/ui/hud.md`, `docs/ui/unitpanel.md`, `docs/ui/minimap.md`, `docs/behavior/buildings.md`, `docs/behavior/vision.md`. Scope excludes AI, naval/siege/fire gameplay, saves and lobby.

**Exit:** fixed-camera reference frames close at the normal RTS camera; fog works in skirmish with per-player visibility and cloud rendering; every England building places with ghost, footprint and validation matching the original rules; 10k-unit + city benchmark keeps its frame budget.

1. **M1 — Grounded world (~2 weeks).**
   - [~] Terrain material (`HussarsTerrainBlend.shader` / `MapLandscape.cs`): done: dark dirt tiles softened toward grass (`HUSSARS_DIRTSOFT`), mip bias, 16x anisotropic; to do: keep 4-corner tile blend, add large-scale noise/macro variation against tiling, slope darkening/rock tint, detail normal/specular if the install's normal maps can be wired, filtering fixes.
   - [~] Lighting and post (`GameLook.cs`): done: sun direction matched to the original's shadows, soft 4096 shadows, saturation and vignette fitted to reference frames; to do: SSAO, LUT; originally: warm sun + sky ambient, terrain/unit/building/tree shadows, contact/AO, filmic contrast and saturation tuned against reference frames.
   - [~] Scenery load and variety: forest mix checked faithful to `dogenerate.inc`, foliage lit both sides; to do: forest/rock/field densities from the map, scale/tint variation, subtle wind sway, coast/rock blending, no chunk popping.
   - [~] Water and shore (`HussarsWater.shader`, gradient, ripples and foam in; no wake particles): deep-to-shallow colour gradient, underwater terrain visibility, animated foam line, wave normal, ship wake/foam particles.
   - [~] Buildings and units (construction stages, scale, facing, attach models, ground plates done; no rubble or death stages, no health bars): verify construction scaffold stages, rubble/death stages, dust/smoke, unit shadows, scale and facing; selection/health-bar visibility per original.
   - [x] Season presets: Winter from the lobby renders its tile set; Desert, Autumn and Spring use the Summer set, as in the original (`terrain.presets` has only Summer and Winter; the desert generator writes sand tiles of the Summer set).
   - [~] Reference frames in `build/references/` (taken with `HUSSARS_SHOTS`; no compare script yet) at low/mid/high camera and a side-by-side compare script; measure fog+shadow frame cost.
2. **M2 — Fog and minimap quality (~1–1.5 weeks).**
   - [~] Expose `Prop["vision"]` in `UnitType` (`Vision = raw vision`, `VisionRadius = 20 + 4 * vision`, measured with `run-sight.ps1`); `SkirmishGame` now attaches `FogOfWar` with the human player's living built units/buildings as sources and hides unseen enemies (and their minimap dots). Still to do: team sharing in skirmish, health bars/effects under fog, balloon disables fog, geology mines dimmed, unit tests for radius/sources.
   - [~] Cloud fog in `HussarsFog.hlsl` + `FogOfWar.cs`: visibility/explored map with a 5-tap soft edge, domain-warped rotated fbm cloud bank (no lattice squares), opaque cloud over unexplored/out-of-sight, dimmer remembered ground; actors/scenery deep under cloud are clipped so no silhouettes show through. Screenshot `build/skirmish17/skirmish_0.png` shows the cloud-ringed visible island with the flora hidden under the cloud. Still to do: wispier scalloped edge, drift speed/contrast tuning, overlay effects/sprites consistency, reference-frame comparison.
   - [~] `Minimap.cs`: 240x240 at 8 px margin, 2 px player-colour border, camera frustum, black unexplored / dim explored / clear visible via `_HussarsMinimapView`, per-unit player-colour dots only in current sight; still to do: building dot size, selected dots, alarm pings, explored look check.
   - [~] Fog tests: `FogGrid.IsVisible` covered in `FogGridTests`; vision radii covered in `SkirmishTests` (`drummer` 44, `pikeman` 24, `hussar` 32).
3. **M3 — Building placement experience (~1–1.5 weeks).**
   - [~] Build menu from nation `fixedproduce` (now a fixed 6x3 grid with dimmed unmet slots, Church and Port; slot order is from play, not from data; Mine, Wall, Gate slots empty) (record order, x/y grid cells, icons, hotkeys, requirement/affordability dimming, active frame); Esc/right-click cancels, Shift keeps placing.
   - [x] Building placement preview: footprint mask cells are drawn on the terrain in green (valid) or red (invalid) with an invalid-reason label, the ghost model follows the snapped cursor and half-tile/mine snapping is in `SkirmishSession`. The ghost is translucent with a pulsing alpha, red when blocked (`SkirmishGame.GhostPrototype`).
   - [~] Shared placement validator in `SkirmishSession.CheckPlacement`: mask cells (`UnitType.Mask` imported from the `.prop`), bounds, water/steep blocks via `PathGrid`, slope delta 0.275, stone 0.95 / field 1.0 distances, units/buildings within 0.26 of a cell centre, ore within 1.5 for mines, wood clearing on placement, used by ghost and `Build`; still to do: coast collision tags, exact even-width offset measurement, original `Found` path for AI.
   - [~] Import `.prop` masks (done: `UnitType.Mask`, builder points); still to do: show builder points with the outward 0.5 shift; builders stay outside the footprint; foundation dust/sound; cost/time tooltip.
   - [ ] Scripted tests placing every England building on valid and invalid spots; editor recording/check.
4. **M4 — HUD parity and polish (~1 week).**
   - [~] Resource bar: original `resourcepanel.background`/baked medallions, order, workers, original population icon and `btn.menu` art done (`HudArt.cs`/`Hud.cs`, checked in `hussars-wave1-2026-12-16/`); the extra red/green `/m` income deltas were removed to match the original `value (workers)` bar (2026-12-17); still open: idle counters, tooltips, exact DPI rules, red-at-cap pulse polish.
   - [~] Original font atlases (`hud/font*.lib`) for the resource bar, population and menu labels done in `HudArt.cs`; selection panel/log/time labels still use IMGUI fonts.
   - [~] Panel (exact cell positions, queues, progress, mixed list done): shrink-to-content width, exact cell origins, mixed list, queue/progress/infinity/cancel, upgrade badge/progress, rich-text tooltips, kills/protection.
   - [~] Selection rings (done, yellow), order/rally markers (rally cross done), damaged-building health bars, event log (built and upgrade lines done), Game Menu button; final screenshots, perf check, docs update.

### P0 — Foundations (2 weeks)
- [x] Unity 6 LTS + DOTS project on the Mac (Unity 6.7); plain C# solution in `src/`; `tools/build_mac.sh` builds and signs the arm64 app. CI builds and tests the .NET solution on macOS and Linux; the Unity app is built locally, because CI has no Unity licence.
- [x] MIT licence; neutral name; "requires your own copy of Cossacks 3" notice (README).
- [ ] Legal basics: EU Software Directive Art. 6 on interoperability; advice before a public release.
- [ ] Optional: contact the C3 Unofficial developer (Discord) about sharing format notes.

**Exit:** an empty signed arm64 `.app` opens on your Mac.
**Done** (ad-hoc signature; a Developer ID signature comes with P10).

### P1 — Importer + game data (3–5 weeks)
- [x] Find installs; fingerprint the game version; import units, nations, upgrades, locale, animations.

**Exit:** imported data matches the almanac's `data.json` for every base-game unit.
**Done:** 714/714 units match; the remaining differences are almanac misreadings of the scripts, listed in [formats/scripts.md](formats/scripts.md). The scripts are run by a small DWScript interpreter rather than parsed as text.

### P2 — 3D formats (6–10 weeks, highest risk)
- [x] Document `.lib`, `.actor`/`.tlf`, `.mat`; C# loader into Unity; skeletal animation tied to `.aaf`. (Research readers export OBJ instead of glTF; enough to check shapes.)
- [x] ~~Placeholders if stuck~~: not needed, the formats were reversed.

**Exit:** a peasant, a musketeer, a horse and a town centre animate correctly in Unity.
**Status:** `tools/preview_models.sh` renders all four from the user's install, with textures and the walk cycle (rider and horse in sync). Since then: morph-animated `.osm` play, building construction/death stages are classified (`docs/formats/buildings.md`), DXT3 decodes, player colour and alpha cutout render via `Hussars/Actor`, and the real unit speed is imported from the `.acl`. Open: the sail texture, using stages in a game view, and the render pipeline choice (P3). Formats: [formats/](formats/).

### P3 — Rendering (6–8 weeks)
- [x] Terrain and seasons, DDS textures (confirm BCn on Apple silicon; transcode if not), instanced skinned units, RTS camera with **trackpad gestures**, selection, fog, minimap, water.

**Exit:** **10,000 animated units at 60 fps** on an M-series MacBook Air.
**Status:** The GPU-skinned Entities Graphics benchmark renders 10,000 units (16,066 mesh instances) at 1920×1080 with hard shadows and 4× MSAA. A 10-second run on an Apple M4 measured 145.4 fps in the RTS view and 137.2 fps in the wide view; this does not yet verify the MacBook Air exit target. With a synthetic city added (300 buildings of 236 real types, 591 mesh instances, `HUSSARS_BENCH_BUILDINGS`) the uncapped run measured 104.9 fps (RTS view) and 101.8 fps (wide view) on average. Its p95 frame time of 35 to 42 ms is not workload hitching: CPU main and render thread times are the same in slow and normal frames, the slow ones cluster at two display refreshes (33 ms), and a 400-unit run has none. They are the CPU running ahead of the GPU and then waiting on the present queue. With vsync on (`HUSSARS_BENCH_VSYNC=1`, a 60 Hz display) the same 10,000 units and city hold 58.4 fps (RTS) and 58.7 fps (wide), p95 17.5 ms, with 8 and 6 frames of 590 at two refreshes; the GPU frame time (FrameTimingManager) is about 12.7 ms of the 16.7 ms budget on an M4, so a slower MacBook Air has little or no headroom and the exit target is not yet shown. The benchmark does not include post-processing, the landscape's fog or effects. The RTS camera has scripted movement checks and a macOS gesture plugin, but real trackpad input still needs hands-on testing. Winter is selectable (see the map test below).
**Map rendering test:** `tools/landscape_demo.sh` renders a saved mission heightfield, blended summer textures, and placed armies, scenery, resources and buildings. It defaults to green `bonmis1.map`, where all 7,306 saved scenery objects now render; `battle1.map` is a larger desert army test. It also has click/box selection of the player's own units (`UnitSelection`; Shift adds, Option+drag rotates) and fog of war (`FogGrid` in `Hussars.Sim` plus `HussarsFog.hlsl`; F toggles): unexplored tiles are black, remembered tiles dim, and enemy units are not yet hidden under fog. A corner minimap (`Minimap`, a top-down render so it shows fog too; click or drag moves the camera) appears in every shot. The run writes `fog.png` and `selection.png`. Water is our own shader modelled on the look of `data/shaders/water` (depth-based colour and transparency from a terrain-height texture, ripples, sun glint, shore foam); it ignores `water.lib`'s per-map presets and the game's wave textures. Lighting and post-effects use the numbers from the install's `env/lights/light.cfg` and `posteffects/posteffects.lib` (`GameLook.cs`: warm sun and ambient, bloom, contrast, vignette; SSAO is off in the original's default). Selected units get yellow ground discs (`UnitSelection`, a generated ring texture on a mesh of quads, shader `Hussars/Sprite`). `BattleEffects` fires musket flashes (the install's `pfx/textures/musketflash.dds`, additive) and soft smoke puffs (generated: the game's `musketsmoke.dds` is packed per colour channel for its own shader); the demo fires a few shots now and then. `Hud` draws a resource bar, population, menu button, match time and a selection panel in IMGUI with flat colours (the game's HUD atlases are not mapped); its numbers are placeholders except the unit count and selection. The minimap sits bottom-right and shows the camera's ground footprint as a trapezoid. `HUSSARS_LANDSCAPE_SHOWCASE=dencen,denaca` puts those buildings, at their `.prop` default scale and facing, beside your army and writes `focus.png`, for comparing with reference frames. Post-processing (bloom, tonemapping, contrast, vignette) did not render until now: the URP renderer asset had no `postProcessData`, which `HussarsSetup.EnsureSsao` now sets (it costs about 1.7 ms per frame at 1080p on an M4). Colour grading was then tuned against the reference frames by whole-frame statistics (brightness, saturation, bright-end level). URP SSAO is wired (`HUSSARS_SSAO=1`, off by default) but produced no visible change in tests, cause not found; a depth pass tried on the actor shader for it made the 10,000-unit benchmark hang and was removed. Terrain textures are sampled in world space (8 tiles per repeat) to avoid a visible tile lattice. `HUSSARS_LANDSCAPE_SEASON=Winter` swaps in the winter terrain tile set and each object's winter material (`UseableWinterMaterials`, matched by index to its summer default) and lowers contrast; Autumn and Spring use Summer's tiles in `terrain.lib`, so they look like summer. Season is chosen at startup, not yet a map or game setting. This is a P3 visual test; decals, real HUD art, building status badges and P4 visual parity remain open.

### P4 — Random map generator (6–8 weeks)
- [x] Port the generator using `generator.cfg`, terrainmasks and `.pattern`; every terrain type including Islands.
- [x] Desert season (`desert_*` groups, `_misc_SetDesert`, lake water fields): `mapgen --desert`.
- [ ] Side-by-side check against maps the original generates: done in P6.

**Exit:** maps recognisably match the original for the same settings (measured in P6).

**Status:** `src/Hussars.Sim/MapGen/` ports `DoGenerate` from the game's scripts for all nine terrain types, four map sizes, relief, mine density, 1–8 players, winter and desert. `hussars-headless mapgen --terrain Islands --players 4 --seed 42 --out map.png` writes a top-down preview in under a second (plus about 3 s to load the install). `HUSSARS_LANDSCAPE_MAP=random:Islands:4:42 tools/landscape_demo.sh` renders a generated map in Unity. The game's random number generator is not public, so the same seed does not give the original's map; ours is repeatable per seed. How the engine stands a pattern (heights, smoothing) is reconstructed. Formats: [pattern.md](formats/pattern.md), pipeline and open questions: [mapgen.md](formats/mapgen.md).

### P5 — Simulation core (3–4 months)
- [x] 32 ticks/s, seeded RNG; land movement with flow-field paths on the map's collision grid.
- [x] Combat, first slice: enemy search, weapon choice, attack timing from the acl cycles, reload pauses, `_misc_DoDamage`; `hussars-headless battle`.
- [x] Combat, the rest: flying projectiles (arrows, cannon, mortars), target ranking (`_unit_SearchEnemy`), turning, weapon costs.
- [x] Formations and squads (their shield and damage bonuses, hold mode); regrouping and the AI's squads come with orders in P7.
- [x] Economy: gathering, building, training, upkeep, with formulas from the scripts (fields, mills and building footprints wait for P7).
- [x] Water movement and pathfinding (ships on a hull-clearance water grid, broadside aim); ferries, fishing and ports in P9.
- [x] `Hussars.Headless`: `hussars-headless game --seed 42 --map islands --ai 2 --minutes 30` (bots run the `ProgressAi` port of the original AI; `--nations` and `--teams` set up mixed games).

**Exit:** the P6 scenarios run headless (combat, gathering rates, build and train times). The same seed on the same machine replays identically. Matching the original is P6's exit.

**Status:** in `src/Hussars.Sim/Core/`. It has a 32-tick world with a seeded RNG, and unit types read from the imported script records. Combat covers the scan-cell target ranking, turning, attack timing from the acl cycles, reload pauses and shot costs. It also has `_misc_DoDamage` (armour, shield, head shots), flying projectiles with explosions and shrapnel, and flow-field paths on the map's collision grid. Ships sail a water grid and fire broadside. Squads take formations from `formations.cfg`, with their damage and shield bonuses and hold mode. The economy covers gathering, building, training, mine income and upkeep. `hussars-headless battle --a 100 pikeman --b 100 musketeer` plays a fight in under 0.2 s. `hussars-headless economy` prints gathering rates and build and train times. `hussars-headless game --seed 42 --map islands --ai 2 --minutes 30` plays a whole 30-minute game on a generated map in about 5 s (plus 9 s of loading), with the `ProgressAi` port for each player. The same seed gives the same checksum. The core numbers are compared with the original in P6. Details and simplifications: [sim.md](sim.md).

### P6 — Parity on Windows (about 5 weeks: 1 on the Mac, 2 on Windows, 2 tuning)
The original only runs on Windows: there is no Mac executable, and the Mac Steam download carries only the data. This phase measures the original on a Windows PC, so that P4 and P5 are checked against the game rather than against our reading of the scripts. Windows time is the scarce part, so everything that can be built without the game is built on the Mac first, and one visit captures every number the later phases need.

Each measurement below names the guess it settles: a `shortcut:` comment in the code, an open question in [sim.md](sim.md), [acl.md](formats/acl.md) or [mapgen.md](formats/mapgen.md).

**Step 1: harness on the Mac (1 week)**
- [x] `tests/parity/`: one CSV per area (`timing.csv`, `combat.csv`, `naval.csv`, `economy.csv`, `maps.csv`). Each row holds a scenario id, its settings, one run of the original, and the measured values. Only numbers and notes are committed: no game files, no screenshots. Done as templates with empty rows to fill: 10 runs for fights, 3 to 5 for the slow economy ones, 1 for single units, prices and maps.
- [x] `hussars-headless parity-run [--area combat]`: plays our side of every scenario in the CSVs, with 10 seeds each, and prints ours against the original's mean and spread. It reuses `battle`, `economy` and `mapgen` (the commands and the runner share `BattleRunner` and `EconomyScenarios`). The existing `parity` command (almanac check) keeps its name. `--ours` prints our baseline for scenarios with no original run; `map-stats file.map` fills a `maps.csv` row.
- [x] A parity test in `Hussars.Tests` (`ParityAgainstOriginalTests`) that runs the same comparison on the committed numbers within the tolerances below. It is skipped while a CSV has no runs, and without a game install, so CI stays green; it plays 3 seeds where `parity-run` plays 10. `ParityHarnessTests` covers the CSV reader, the tolerances and the map statistics on made-up numbers.
- [ ] The measuring mod (`tools/parity_mod/`) loads in the Windows editor. The unattended land-combat pilot logs end to end. Economy measurements and `ParitySaveMap` validation still need coverage.
- [x] A one-page run sheet (`tests/parity/README.md`): game settings (speed normal, no peace time, resources and start units by scenario), how to start each scenario, and where the log lands.

**Step 2: setup on Windows (first days of the visit)**
- [x] Verified the Windows x64 Steam install against the Mac reference. Steam build `3154226` and the import fingerprint prefix `dda4fdce9aac8e14` match.
- [x] Windows Steam discovery and import passed with the .NET 10 SDK bundled in the local Unity installation. The baseline suite passed 110 tests and skipped five original-game comparisons before measurements were added. `parity-run --ours` completed all five areas with 10 seeds per scenario.
- [x] The 100-pikemen vs. 100-musketeers pilot logs end to end on a flat editor map with built topology. The editor needs the regular player slots before its service player can process paths. [The unattended runner](../tools/parity_mod/README.md) verifies starting headings and order counts.

**Step 3: measure the original (10 runs a scenario unless noted)**

Single units, mostly one run each, from screen recordings at 60 fps:
- [ ] Walk speed over 20 tiles for infantry, peasant, hard horse, fast horse, cannon. Settles the 25 ms move step and 1 world unit = 1 tile (acl.md "likely").
- [x] Melee hit interval and reload for a pikeman, a swordsman and a musketeer, and the frame on which damage lands (start of the attack clip, or its `OnAclAnimationReachedAttack` point).
- [x] Turning: a musketeer told to fire at a target behind it. Turn rate, and how far off its facing it still fires (the 5° epsilon, `World.cs`; walking turns at once).
- [ ] A unit without an attack clip, if any fights (the 0.5 s fallback, `UnitType.cs`).
- Recorded the pikeman walk and three hit sequences each for pikemen and musketeers in [timing.csv](../tests/parity/timing.csv). All of them now pass: the script plays attack clips at interval factor 0.8 (`ontagstates.inc`), which explains the original's slower pikeman loop (0.611 s) and musket first shot (1.07 s).

Land combat (`combat.csv`):
- [x] 100 pikemen vs 100 musketeers; 100 hussars vs 100 musketeers; 100 hussars vs 100 pikemen; 100 archers vs 100 pikemen; 5 cannon vs 100 pikemen. Duration, survivors, total hit points left. Ours, for reference: 88–90 pikemen left in 23–25 s, no hussars lost, 94 hussars left, archers win with 13 left in 54 s, cannon kill all.
  - `c_pike_musk` has 10 original runs in [combat.csv](../tests/parity/combat.csv). Original duration averaged 50.525 s (44.101–55.027 s). Hussars first averaged 23.038 s (no retreat, clips too fast). Adding the original's `_unit_DoRunAway` (shooters back off 3.5 tiles from an enemy inside their minimum range) and the 0.8 attack clip factor brings it to 54.2 s, with duration, survivors and HP all passing. Unity replays with the original's per-unit positions overlaid (Hussars → Parity Battle Replay, or `ParityReplayWindow.RenderBatch`) and `tools/parity_mod/compare-*.ps1` show what is left: musketeers die 2 to 4 s later from 24 s to 36 s, and some units trail their army.
- [x] The same fight with sides swapped (120 vs 120 pikemen). Ours always lets side B win, because of the script's scan order. Mirror it to see whether the original does too.
- [ ] 120 vs 120 pikemen with B in a LINE120 squad, then in hold mode. Ours: 97–102 left, and 120–122 in hold. Also note which side of a formation faces the enemy (the front-rank row guess, `Squads.cs`) and how long hold mode takes to appear.
- [ ] A cannon and a mortar firing at a block from fixed distances: hits and kills per shot (our ballistic solution and fragments, `Projectiles.cs`).

Ships (`naval.csv`):
- [x] 5 galleys vs 5 frigates, 5 frigates vs 5 yachts, 3 battleships vs 5 frigates. Ours: galleys win with no losses in 125 s; frigates win in 111 s; the last hits the time limit.
  - Four original galley–frigate runs averaged 65.276 s, with 2 to 4 frigates surviving. After making ships fire on entering the attack state and reload from the weapon's pause, Hussars averages 50.000 s with 4.2 frigates surviving across 10 seeds. Duration, survivors, and surviving HP now pass the naval tolerances.
- [x] Frigate speed and turn timing. Three original runs averaged 35.541 s over 40 tiles and 4.099 s to turn within 10° of the ordered bearing. Hussars took 35.563 s and 3.906 s, both within 5%.
- [x] A frigate stayed at its starting point for 120 game seconds with a 1-tile channel and crossed the 12-tile control channel. Hussars also blocks the 1-tile crossing.

Economy (`economy.csv`, game speed normal):
- [x] 10 peasants gathering each of food (a mill's fields), wood and stone, 6 tiles from the storehouse, over 5 minutes. Ours: 1197 food, 958 wood and 1208 stone a minute.
- [x] A gold mine with 1, 3 and 5 peasants inside (ours: 499 gold a minute with 5). Income over 5 minutes, to see the step size (`Economy.cs`, income run once per player progress).
- [x] Build times: a house with 1 and 10 peasants (ours: 35.3 s and 3.7 s), a barracks, a mill. Train time of a peasant and a musketeer, and the price of the 1st, 10th and 50th unit (costpercent).
- [x] Upkeep: food used by 100 musketeers in 5 minutes. Famine: food at 0 with 100 units, count deaths over 5 minutes (no one dies in ours, `Economy.cs`).
- [ ] How long a field lasts and how sowing works, for P7 (not modelled yet).

Other mechanics, to measure after the rows above (each gets a row id in the CSVs and a `shortcut:` or "Open" line it settles; at most 3 runs each, 2 where the value is fixed; most need no screen recording, only a hook like `run-train.ps1`):
- [ ] **Fire** (`f_*`): a fire arrow's burn on a building (damage a second, how long, which materials burn, whether fire spreads to neighbours), the same on a unit; whether archers choose fire arrows against buildings (the script check) and the cost of an arrow. Settles the "no fire arrows" shortcut in sim.md.
- [ ] **Siege** (`v_*`, `s_*`): cannon and mortar shots at a building from fixed distances: damage a hit, splash radius and falloff, building hit points at collapse; repair speed per peasant and its price. `v_mortar_building` is the first, still manual.
- [ ] **Garrisons, towers, walls** (`g_*`): musketeers inside a tower or house (range, fire rate, how many fire), tower range and damage, wall and gate hit points, how long units take to leave a building.
- [ ] **Cavalry** (`h_*`): hard and fast horse top speed and how long they take to reach it, turn rate at speed, charge damage (if any), hussars against pikes in a LINE squad.
- [ ] **Squad effects** (`c_*`): drummer and officer bonuses (damage, shield, speed) with and without them, squad speed against a single unit, how long a squad takes to form up and to enter hold mode.
- [ ] **Vision** (`o_*`): sight radius per unit type, whether buildings and trees block it, how fast fog of war reveals and covers again.
- [ ] **Terrain and paths** (`t_*`): walking speed on a slope and on shallow water, whether trees, rocks and buildings block a 1-tile gap, the path around a lake, how a crowd squeezes through a gate (unit collision radius against the 0.6 tile spacing).
- [ ] **Market and upgrades** (`m_*`, `u_*`): the trade rate for each pair of resources and how it moves with trades (`_res_MarketCalculateBuyAmount`); each academy upgrade's effect on gathering, damage, hit points and speed, and its price and time.
- [ ] **Population** (`p_*`): the unit cap from houses (the `farm` counter), what happens to a queue when a house is lost, mercenaries (price, time, cap).
- [ ] **Healing and death**: how long a corpse lies, healing inside a building, what a dying unit drops (arrows, resources carried).
- [ ] **Naval depth** (`n_*`): transport capacity and load time, shore bombardment range, ship repair, a harbour's training queue (P9, but measure while here).

Random maps (`maps.csv`, one run a setting):
- [ ] Each of the nine terrain types at 4 players, size normal, relief and mines default, plus Islands at each size, and one winter and one desert map. Save `.map` and a top-down screenshot. Compare statistics with ours through `MapTerrainReader`, since our random numbers differ: water share, height spread, forest objects per 100 tiles, mine distances from start points, start-point spacing.
- [ ] Desert: do big forests stand, given `generator.cfg` names patterns that don't exist (mapgen.md)? Do lakes hold water at about −0.83?
- [ ] Do the straight ridges at pattern edges appear in the original (mapgen.md, "Edge ridges")?

**Visual parity (`build/references/`, gitignored, one frame set per item; the references can only be made on this Windows PC, so they are taken in the same visit):** the same fixed camera, resolution and time of day in the original (editor, hidden UI) and in the Unity player, shown side by side first and compared with an image-difference score (SSIM per tile) once the first pass looks right. Only the notes and scores are committed, never the frames.
- [ ] **Terrain**: a saved summer map and a desert map from a high, a middle and a low camera (texture blend, scale of the detail textures, relief shading, horizon); winter and autumn; the same spot on a shore (water colour, depth fade, shore foam, waves, reflections).
- [ ] **Scenery**: each tree, rock and bush type (size, variation, shadow, wind sway), a field at each growth stage, a mine, dense forest next to open land.
- [ ] **Buildings**: every nation's house, barracks, mill, storehouse, tower at four stages of construction (scaffold, half, nearly done, finished), their damage states (cracks, smoke, ruin), and the construction dust.
- [ ] **Units**: each model standing, walking, attacking, dying, with team colour, shadow and selection circle; the same 100 in a block, a column and a LINE squad.
- [ ] **Battles**: muzzle flash and smoke after a musket volley, cannon and mortar blasts, arrow and ball paths, hit and blood effects, falling men and corpses over time, the sound of a volley (start and decay).
- [ ] **Fire and burning**: a building set alight at the start, middle and end of the burn, the smoke column, glow at night, collapse and rubble, fire arrows in flight, a burning unit.
- [ ] **Water and ships**: bow wave and wake, sails, cannon fire at sea, a sinking ship, a harbour.
- [ ] **Interface in the world**: health bars, selection boxes, order markers, fog of war edge and the colour of explored but hidden ground, minimap.
- [ ] **Lighting and weather**: sun angle and shadows, the day and night glow, rain and snow, if the original has them.
- [ ] **Animation timing**: 60 fps recordings of one unit of each family walking and attacking, to confirm the clip speeds against the frame counts in acl.md (also settles the "one extra frame per swing" shortcut in sim.md).

**Step 4: tune on the Mac (2 weeks)**
- [ ] Run `parity-run` and work down the list, largest difference first. Each fix names its CSV row in the commit and drops or rewrites the `shortcut:` comment it settles.
- [ ] Update acl.md, sim.md and mapgen.md: "likely" becomes "confirmed" or is corrected; questions answered move out of "Open".
- [ ] What is still off after two weeks goes in sim.md with the numbers, and the parity test's tolerance for it is noted there.

**Tolerances:**
- Single-unit timings within 5%.
- Combat and naval: our mean survivors and duration fall inside the original's range over its 10 runs, widened by 10%.
- Economy rates and build and train times within 5% (rows with more than one peasant at work: inside the original's range, widened by 10%).
- Visual parity: a pass is a side-by-side that a person can't tell apart at the reference camera, then an image-difference score per tile that is written down for each item above (no fixed number yet; set it after the first pass).
- Map statistics within 15% per terrain type.

**Exit:** the parity test passes on the committed numbers, the other mechanics above are measured or listed in sim.md as not yet matched, and the visual reference set is taken and compared once (a second comparison needs no Windows machine). The acl.md timing questions are answered. P4 map statistics are close for every terrain type. No later phase needs the Windows machine, except for the P7 fields and sowing notes, if missed.

### P7 — Playable skirmish (2–3 months; starts with R1 and R2 above)
- [~] Orders, hotkeys, control groups; HUD; lobby with the original map settings and 5 AI difficulties; pause and game speed; victory/defeat; sound and music; end-game statistics; missing order types (attack-ground, guard, patrol, Shift queue). All in; remaining is a human playthrough of the full flow.
- [~] **Save and load** (versioned v2 options, old saves read as all-England FFA; autosave and F5). Saves are replays, so a sim rule change breaks old saves (the load warns); a snapshot format is still to do.

**Exit:** a full land skirmish from lobby to victory, saved and resumed halfway, on your MacBook Air.

### P8 — AI (2–3 months)
- [ ] Baseline: the port of `progresseconomicai.inc` / `progresswarai.inc` starts in R1; P8 finishes it (five difficulty levels).
- [ ] Hussars AI ideas: water detection, early ports, fleets, transports, landings, targeting.
- [ ] Overnight AI-vs-AI batches.

**Exit:** the AI completes land **and** island games, with at least one landing per island game.

### P9 — Naval and depth (2–3 months)
- [ ] All ships, naval formations, shore bombardment; walls/gates are in (2026-12-16), ports, ship production/sailing (2026-12-17) and ferry boarding/landing/fishing (2026-12-17) are in, towers are in the AI/player build path; water squads and naval AI/landings next; mercenaries; all 24 nations; DLC.

### P10 — v1 release: single player (1 month)
- [ ] Signed and notarized `.app` (Apple Developer account, $99/yr); first-run import flow; re-import after game updates.

**v1 ≈ 13–19 months part-time** (P6 adds about a month).

### After v1 (in this order, unless priorities change)
1. Historical battles and campaigns (needs the `.map` format).
2. Map editor.
3. Luau mods.
4. Windows and Linux builds.
5. Multiplayer on C3's model: authoritative headless server, GameNetworkingSockets + TURN, rooms browser; then rejoin, spectating, replays.

---

## 6. Validation

- **Data oracle:** the almanac's extracted data checks the importer.
- **Parity scenarios:** the same tests in the original (on a Windows PC, P6) and in Hussars; measured numbers in `tests/parity/`, checked by the test suite.
- **Headless regression:** every change runs a fixed batch of seeded AI-vs-AI games; win rates and timings stay within bounds.

---

## 7. Risks

| Risk | Impact | Mitigation |
|---|---|---|
| `.actor`/`.tlf` too hard to reverse | No original models | Time-box P2; placeholders; share notes with modders |
| Legal | Takedown | No shipped content; user-side import; neutral name; advice before release |
| Unity terms change | Cost or lock-in | Rules in plain C#; Unity for presentation |
| Game feel differs | Players reject it | Parity tests; scripts as spec |
| Game updates change formats | Import breaks | Version fingerprints; importer tests |
| Mac and Windows installs on different game builds | Parity numbers measure a different game | Same Steam build on both; compare `hussars-headless info` fingerprints before measuring |
| Overlap with C3 Unofficial | Duplicate effort | Mac-first, open source, headless AI lab; open to collaboration |
| Solo, multi-year scope | Burnout | Each phase ships something usable |

---

## 8. Sources

- C3 Unofficial comparison (Beta 0.4.0): https://coordinator.c3-game.workers.dev/compare
- C3 Unofficial downloads and notes: https://www.moddb.com/mods/c3-unofficial
- No Mac version / "missing executable": Steam discussions for app 333420
- Cossacks 3 Almanac: https://github.com/Avatarchik/cossacks-3-almanac
- Unity pricing (Personal up to $200k): https://unity.com/pricing-updates
- Unity ECS as core packages: https://discussions.unity.com/t/ecs-development-status-for-unity-6-6/1724480
