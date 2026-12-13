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

**Where things stand (2026-12-13):**

| Phase | State |
|---|---|
| P0 Foundations | Done; legal advice before a public release still open |
| P1 Importer | Done: 714/714 units match the almanac |
| P2 3D formats | Done: all four test models animate in Unity |
| P3 Rendering | Features in; exit (10,000 units at 60 fps on a MacBook Air) not yet measured on an Air |
| P4 Map generator | Ported, desert included; comparison with the original waits for P6 |
| P5 Simulation core | Combat (with projectiles), squads, land and water movement, paths, economy, headless game; ready for P6 |
| P6 Parity on Windows | Not started; can start now |
| P7–P10 | Not started |

Everything since P1 has been checked only against our own reading of the scripts. The original game runs only on Windows, so P6 measures it there.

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
- [x] `Hussars.Headless`: `hussars-headless game --seed 42 --map islands --ai 2 --minutes 30` (with a placeholder bot until the P8 AI).

**Exit:** the P6 scenarios run headless (combat, gathering rates, build and train times). The same seed on the same machine replays identically. Matching the original is P6's exit.

**Status:** in `src/Hussars.Sim/Core/`. It has a 32-tick world with a seeded RNG, and unit types read from the imported script records. Combat covers the scan-cell target ranking, turning, attack timing from the acl cycles, reload pauses and shot costs. It also has `_misc_DoDamage` (armour, shield, head shots), flying projectiles with explosions and shrapnel, and flow-field paths on the map's collision grid. Ships sail a water grid and fire broadside. Squads take formations from `formations.cfg`, with their damage and shield bonuses and hold mode. The economy covers gathering, building, training, mine income and upkeep. `hussars-headless battle --a 100 pikeman --b 100 musketeer` plays a fight in under 0.2 s. `hussars-headless economy` prints gathering rates and build and train times. `hussars-headless game --seed 42 --map islands --ai 2 --minutes 30` plays a whole 30-minute game on a generated map in about 5 s (plus 9 s of loading), with a placeholder bot for each player. The same seed gives the same checksum. Nothing has been compared with the original yet. Details and simplifications: [sim.md](sim.md).

### P6 — Parity on Windows (about 1 month, can start now)
The original only runs on Windows: there is no Mac executable, and the Mac Steam download carries only the data. This phase moves to a Windows PC and measures the original game, so that P4 and P5 can be checked against it rather than against our reading of the scripts. It can start before P5 is finished: the combat and timing numbers are needed to tune P5. A single visit should capture the economy numbers too, so later phases don't need the Windows machine again.

Setup:
- [ ] A Windows PC (x64) with Cossacks 3 from Steam at the **same build** as the Mac (Steam build 3154226, or update both). `hussars-headless info` on both machines must show the same import fingerprint.
- [ ] Clone the repo and install the .NET SDK. `dotnet test` passes, and `hussars-headless import` finds the Windows install (`InstallLocator` has the Windows Steam and GOG paths, but they are untested). Unity is not needed on Windows for this phase.
- [ ] A way to script the original: a small DWScript mod (the approach Hussars AI already uses) that spawns two blocks of units, starts the fight, and writes time, survivors and hit points to a log file. Fall back to the scenario editor and a stopwatch where a mod can't reach.

Measure in the original (10 or more runs each, because the original's randomness differs from ours):
- [ ] **Unit timing on single units:** melee hit interval, musket reload, walk speed over a known distance. This settles the "likely" points in [acl.md](formats/acl.md): the 25 ms move step, 1 world unit = 1 tile, and whether the hit lands at the start of the attack clip.
- [ ] **Combat scenarios:** 100 pikemen vs 100 musketeers, 100 hussars vs 100 musketeers, cavalry vs pikemen, archers vs infantry, a cannon against an infantry block. Record duration, survivors and hit points left.
- [ ] **Economy:** gathering rate per resource and the number of peasants, build times, train times, upkeep, all at the default game speed.
- [ ] **Random maps:** for fixed settings (each terrain type, the sizes, relief, mines), save the generated map as `.map` plus a screenshot. Our RNG differs, so compare statistics with our generator through `MapTerrainReader`: water share, relief and forest density, mine distances, start-point spacing.
- [ ] **Rendering:** reference frames from fixed camera positions, to add to `build/references/`.

Storage: only measured numbers and our notes are committed, as CSV/JSON in `tests/parity/`. No game files and no screenshots go into the repo; screenshots stay in the gitignored `build/references/`. Parity tests in `Hussars.Tests` read the committed numbers and check our results against them within tolerances, so they run in CI without the game.

**Exit:** the P5 combat scenarios and economy rates match the original within the agreed tolerances (survivors and duration within the spread of the original's own runs). P4 map statistics are close for every terrain type. The acl.md timing questions are answered.

### P7 — Playable skirmish (2–3 months)
- [ ] Orders, hotkeys, control groups; HUD; lobby with the original map settings and 5 AI difficulties; pause and game speed; victory/defeat; sound and music.
- [ ] **Save and load** (versioned).

**Exit:** a full land skirmish from lobby to victory, saved and resumed halfway, on your MacBook Air.

### P8 — AI (2–3 months)
- [ ] Vanilla-like baseline modelled on `progresseconomicai.inc` / `progresswarai.inc`, five difficulty levels.
- [ ] Hussars AI ideas: water detection, early ports, fleets, transports, landings, targeting.
- [ ] Overnight AI-vs-AI batches.

**Exit:** the AI completes land **and** island games, with at least one landing per island game.

### P9 — Naval and depth (2–3 months)
- [ ] All ships, naval formations, shore bombardment; walls, towers; mercenaries; all 24 nations; DLC.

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
