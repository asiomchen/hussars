# Launcher and skirmish setup plan

**Goal:** a player can start the app, set up any original random-map skirmish (slots, nations, teams, colours, map, rules), start it, save it, return to the menu, load it and finish it. Every option shown either works or is visibly disabled; nothing is silently ignored.

**Scope:** single-player flow only: Main Menu -> New Game (lobby) -> game -> Game Menu -> Save/Load -> end game. Out of scope: campaigns, historical battles, multiplayer, editor, replays, profile/audio/video settings, statistics, full HUD art.

## What exists and what is missing

| Area | Exists now | Missing |
|---|---|---|
| Main menu (`MainMenu.cs`) | New Game (replays last settings), Load Game list with delete, Skirmish Editor lobby, Quit, install picker, original background/logo | New Game skips the lobby; lobby is called "Skirmish Editor"; labels hardcoded; no handling of an unsupported option |
| Lobby | Player rows with AI difficulty, Season, Map Shape, Terrain Type, Resources, Minerals, Map Size, seed | Per-slot nation/team/colour; all "Additional Options"; nation/team/colour are static England/`-`; choices saved as `SkirmishOptions + ai[7]` |
| Options (`SkirmishOptions`) | `Seed, Terrain, Players, MapSize, Nation, Desert, Winter, Relief, Mines, Resources, Difficulty` encoded in 10/11 fields | Slots list, teams, colours, rules/additional options, versioned encoding, deterministic random-nation resolution |
| Simulation | All players one nation (`TypeCatalog`, `AiNation`, `UpgradeTable`); hostility is `a.Player != b.Player`; win is human vs all; `Relief`, `Mines`, `Resources`, difficulty wired; speed is free multiplier | Per-player catalogs and AI nations; teams/diplomacy in World and AI; team elimination/win; fixed game-speed modes; population cap, peace time, capture/cannon/market rule gates, nearby-team starts |
| Rendering | Map, units, buildings, fog, HUD, minimap | `SkirmishGame` always builds landscape with `"Summer"`; player colours fixed by slot |
| Game Menu (`SkirmishGame.cs`) | Pause, Save Game (name), Load Game list, Exit confirm, Quit | Overwrite confirm, delete, Surrender, autosave/quicksave, resulting settings shown on load; load checksum warning only in the log |
| Saves (`SkirmishSave.cs`) | Replay save: options + tick + human orders + checksum | New options in the saved format without breaking old saves; deterministic resolution of random nations; mismatch shown in UI |

Reference rules and constants are already written down: `docs/ui/lobby.md`, `docs/ui/screens.md`, `docs/ui/endgame.md`.

## Target flow

1. **Main menu:** New Game -> lobby, Load Game -> saves list, Quit. (Original's "Random Map" opens the lobby directly; keep `HUSSARS_MENU=lobby|load|start` hooks.)
2. **Lobby ("Custom Game"):** 1038x750 layout from `lobby.md`: left player table (you + 7 AI rows: difficulty, nation, team, colour), right map card, Additional Options list, Start Game / Main Menu.
3. **Game:** starts with the chosen map, season, nations, teams, colours, speed and rules; fog always on.
4. **Game Menu (Esc/F10):** Continue, Save Game, Load Game, Surrender, Exit to Main Menu, Quit. Autosave every 450 game seconds and F5 quicksave (small, matches original).
5. **Load:** from menu or Game Menu; shows name, date, minutes, map, players/nations/teams; old saves still load as all-England FFA.

## Lobby options

Every row matches the original label/value order in `lobby.md`. Values that the sim cannot honour yet are **disabled with a reason tooltip**, not hidden and not accepted silently.

| Option | Wiring |
|---|---|
| Player rows (0 human + 7 AI) | Difficulty `None/Normal/Hard/Very Hard/Impossible` -> internal 0..3 as today; selecting non-None makes the slot exist. Human slot always exists. |
| Nation | `Random` + playable nations derived from imported `NationData` (exclude the missing `mis`; include only those present with a name). Random is resolved once, deterministically from the seed, in `SkirmishSession.Create`. |
| Team | `-`, `1..4`; `-` becomes a unique pseudo-team per player (FFA). Stored explicitly in options. |
| Colour | 0..11, click cycles forward/right-click back, skips colours used by other existing players (as original); drives renderer, minimap, HUD. |
| Season | Summer/Winter/Desert/Random; pass the resolved season to `MapLandscape.Build` (fix hard-coded Summer); desert uses generator's desert data. |
| Map Shape / Terrain Type / Minerals / Starting Resources / Map Size | Already wired through `SkirmishOptions`/`MapGenSettings`; keep tags mapping and labels from locale. |
| Map Seed + new random map checkbox | Already present; preserve. |
| Game Speed | Normal/Fast/Very Fast -> factors 0.7/1.0/1.4 (profile default Fast = 1.0). Replaces nothing in `SkirmishSession.Speed`; in-game `+/-` still works. |
| Population Limit | Off default, 500/750/1000/1500/2200/3000/5000/8000: gate `World.Train` on `farmused < min(Farm, limit)`; show limit in HUD. |
| Peace Time | No peace / 10/15/20/30/45/60/90/120/180/240 min: block hostile orders, auto-targeting and AI attacks until game time reaches it. |
| Capture | Default / No Capturing Peasants / No Capturing Peasants or Centres / Artillery Only: wire the live script gate (Default allows peasants+guns+centres; any non-default = guns/artillery only) or offer only values that match it; test. |
| Cannons | Default / No Cannons, Towers and Walls / Expensive Cannons: disable artillery/tower production and artillery upgrades, or multiply artillery price by 10. No walls exist in the sim; note that in the label/tooltip. |
| Allies | Default / Nearby: implement team-aware adjacent start-point assignment in `MapGenerator` (port `dogenerate.inc` nearby branch or equivalent). |
| Start Options | **Disabled** until `startingsettings.cfg` (14 start ids, masks/legends/resources) is imported and placed; only `Default` works. |
| Balloon, Adviser, 18th Century, Market/Dip | **Disabled** (Market/Dip may enable "Without market" in a later slice if cheap); sim lacks balloons, adviser, 18th-century hook, diplomacy centre/mercenaries. |

No new victory-condition setting: elimination and last-team-standing are fixed rules (`docs/ui/endgame.md`).

## Implementation slices

### 0. Contract (parent, before any parallel work)

- `src/Hussars.Skirmish/SkirmishSession.cs`: add `PlayerSlot` (`AiDifficulty` or empty, `Nation`, `Team`, `Colour`), `Slot[] Slots`, and `Rules` fields to `SkirmishOptions` (`StartUnits`, `PeaceMinutes`, `Cannons`, `Capture`, `MarketDip`, `PopulationLimit`, `GameSpeed`, `AlliesNearby`, plus placeholder fields for disabled options). Keep legacy `Players`/`Nation` readable for old saves. Add versioned `Encode`/`Decode`: v2 marker; old 10/11-field text decodes to all-England FFA.
- Add deterministic resolution method on options/session: fills empty AI slots away, resolves Random nations with a seed-derived RNG, resolves Random season, assigns unique team ids for team `-`. No `System.Random` without seed.
- `src/Hussars.Sim/Core/World.cs`: contract `SetTeams(IReadOnlyList<int>)`, `TeamOf(player)`, `AreAllies(a, b)` (same player or equal non-zero team). Team 0/unique ids mean FFA. Do not use `AreAllies` for ownership/economy checks that mean "my own stuff".
- Tests first in new files so parallel agents do not collide: `OptionsV2Tests.cs`, `DiplomacyTests.cs`.

### 1. Simulation (parallel after contract)

- **Nations:** `SkirmishSession` creates a `TypeCatalog`, `AiNation` and `UpgradeTable` per player; map start peasants use each slot's peasant type; production/spawning resolves through the owner's catalog; `SkirmishSession.Types` remains the human's catalog for HUD/input. `Upgrades.SetUpgrades` per player by nation. Captured foreign units/buildings keep their own `UnitType.Sid`; catalog lookups must not throw (show no production buttons or resolve via type sid when the human catalog lacks it). AI already takes an `AiNation` per bot.
- **Teams:** replace hostility checks with `AreAllies` in `World.cs` targeting, runaway, capture/capturer, protector, nearest enemy, cell enemy lists and `CellCandidate`, plus `Economy.cs` attack target validation and `WarAi.cs` enemy building choice. Keep separation/physical collision as-is. Priests heal teammates too (optional if trivial). `SkirmishSession.CheckEnd` uses last-team-standing: human loses when eliminated; human wins when every existing player is on the human's team; FFA behaves as today. All AI should not attack allies.
- **Map/rules later (Wave 2):** nearby team starts, speed modes, population cap, peace time, capture/cannons/market gates as listed above. Keep default options behaviour identical to today's all-England FFA so existing saves replay to the same checksum.

### 2. Persistence and shell (parallel with simulation)

- `SkirmishSave`: write/read v2 options; keep reading v1 files; deterministic restore with mixed nations/teams/colours; tests round-trip and old-string decode. Surface checksum mismatch in the load UI ("saved by other rules") instead of only `Debug.Log`.
- `GameShell`: save/restore the full lobby state (slots and rules) in PlayerPrefs; keep `Saves()`, `SavePath()`, `SaveDir`; add delete/overwrite-safe save helper and autosave/quicksave naming. `GameShell.Play/Resume/ToMenu` stay the scene handoff.
- `SkirmishGame`: start with resolved season/colours; game menu pages for Save (overwrite confirm), Load, Surrender, Exit confirm; pause; show current game settings on load pages; autosave 450 s / F5 quicksave. Map landscape gets resolved season instead of `"Summer"`.
- **UI shell:** rewrite `MainMenu` pages around the full lobby (player table selectors, colour swatch, Additional Options list with disabled reasons, locale labels via `TypeCatalog.LocaleText` with English fallbacks), Load page with richer metadata and confirmation, keep `HUSSARS_MENU` hooks. Keep IMGUI; extract a small reusable selector/scroll list rather than migrating to UI Toolkit. No new Unity `.meta` surprises: new scripts under `unity/Assets/...` need Unity to generate metas before commit.

### 3. Verification

- `dotnet test Hussars.slnx`: options v2/backcompat, determinism of random nations/seasons, per-player nation catalogs, teams (no friendly fire, no hostile capture, heal/repair, AI target choice), team win/elimination, rules gates, map nearby teams, save round-trip including mixed nations/teams.
- Headless regression: extend `hussars-headless game` with `--nations eng,rus,...` and `--teams 1,1,2,2` (plus rule flags as wired) and verify a deterministic 10–20 minute mixed-nation team game: no friendly fire, team survives together, checksum repeatable.
- Unity acceptance (batch/player build on Windows): script the lobby via env (`HUSSARS_MENU=lobby`, encoded lobby override for `start`), run Start -> save -> menu -> Load -> verify same tick/checksum, capture screenshots of lobby/load menu; then one manual pass: mixed-nation 2v2, winter/islands/large, survival rules, win by eliminating both enemy players. Existing `HUSSARS_AUTO` save/load hooks are the base.
- Update `docs/ui/lobby.md`, `docs/ui/screens.md` implementation-impact tables and `docs/PLAN.md` R2 checkboxes when shipped.

## Subagent execution plan

The parallel work is split on **file ownership**, not just topic, because `SkirmishSession.cs`, `MainMenu.cs` and `World.cs` are the conflict hotspots. Each subagent gets its own worktree/branch, reads this plan plus the relevant `docs/ui/*.md`, runs `dotnet test Hussars.slnx` before handoff, and never edits another agent's files. Parent merges in order and runs integration tests.

| Wave | Agent | Owns (exclusive) | Deliverable |
|---|---|---|---|
| 0 | Parent | `SkirmishOptions`/`PlayerSlot`/rule fields + encode/decode v2 + resolution contract; `World.SetTeams/AreAllies` signatures; `OptionsV2Tests.cs`, `DiplomacyTests.cs` | Shared contract compiles and tests exist (red/green where stubbed) |
| 1 | `sim-nations` | `src/Hussars.Skirmish/SkirmishSession.cs`, `TypeCatalog.cs`; `NationsTests.cs` | Per-player nation catalogs/AI/upgrades/peasants, random nation resolution; no team edits |
| 1 | `sim-teams` | `src/Hussars.Sim/Core/World.cs`, `Economy.cs` (hostile checks only), `src/Hussars.AI/WarAi.cs`; `DiplomacyTests.cs` | `AreAllies` used for all hostility, AI respects teams; no session edits |
| 1 | `map-save` | `MapGenerator.cs`, `SkirmishSave.cs`, `GameShell.cs`; `MapTeamsTests.cs`, `SaveVersionTests.cs` | Nearby team starts, save v2/backcompat, full lobby persistence/save-delete helpers |
| 1 | `lobby-ui` | `unity/.../MainMenu.cs`, new menu UI file(s); no `GameShell`/`SkirmishGame` edits | Full lobby layout, load page metadata, disabled unsupported options, New Game -> lobby |
| 2 | Parent | `SkirmishSession.cs` integration | Call `World.SetTeams`, last-team-standing `CheckEnd`, wire rules fields; resolve any cross-wave conflicts |
| 2 | `rules-sim` | `Economy.cs`, `World` partials for rules (`World.cs` combat files only if `sim-teams` done), `MapGenerator.cs` if needed; `RulesTests.cs` | Speed modes, population cap, peace, capture, cannons, market gate, tests; keep default checksum unchanged |
| 2 | `game-ui` | `SkirmishGame.cs`, `MapLandscape.cs` (season arg if needed), `Hud.cs` only if needed | Season render, resolved colours, game menu Save/Load/Surrender/autosave/quicksave, mismatch notice |
| 2 | `qa-harness` | `src/Hussars.Headless/GameCommand.cs`, `tests` new files, scripted Unity env hooks (if in `MainMenu`/`SkirmishGame`, coordinate with Wave 1 owners or parent merges first) | Headless multi-nation/team flags, deterministic regression, Unity batch flow check |
| 3 | `review` | none (read-only) | Review merged diff for determinism/backcompat, dead controls, conflict regressions; parent fixes |
| 3 | Parent | all | Full `dotnet test`, Unity batch/player smoke run, manual 2v2 check, docs updates |

Rules for subagents:

- Wave 1 only starts after Wave 0 contract is merged; do not invent field names or edit options encoding in your own branch.
- Report exact changed files and test command output; if a shared contract needs a change, stop and tell the parent instead of editing it.
- UI agents cannot click-test IMGUI: keep collect/validate logic in `Hussars.Skirmish` (tested) and expose scripted env hooks; parent owns the Unity run.
- One reviewer pass after Wave 2; default options must behave exactly as before so old saves still load and replay.

## Risks / notes

- Replay saves depend on deterministic sim rules: random nation/season resolution must use the seeded RNG in a fixed order; changing default-option AI/targeting changes checksums for old saves. Keep the default FFA/all-England path byte-for-byte equivalent and test it.
- Foreign-nation captures are the awkward corner: a captured building keeps its original sid/catalog; the human panel may not know its production list. Acceptable first pass: capturable buildings keep working physically but panel hides foreign production (document shortcut).
- Starting Units, Balloon, Adviser, 18th Century and full Market/Dip stay disabled; enabling them is data/mechanics work outside this launcher pass.
- Win-ability against the AI is a separate blocker (`docs/audit-2026-12-15.md`); the launcher makes games configurable and testable, not automatically winnable.

## Status (2026-12-16)

Slices 0 to 2 are in (commit `9500734` and after): lobby with per-slot nation, team and colour, additional options (speed, population limit, peace time, capture, cannons, nearby allies) with the unsupported ones disabled, per-player nation catalogs and AI, teams in targeting and the win rule, v2 options with old saves reading as all-England FFA, game menu with save (overwrite confirm), load, surrender, autosave every 450 s and F5, and a load warning when a save replays to another state.

Headless check (slice 3): `game --seed 1 --ai 4 --nations eng,rus,fra,random --teams 1,1,2,2 --minutes 10` gives checksum `24d243f642c439ad` in two runs, so mixed nations and teams are deterministic. It also found that the Russian bot never leaves its start (25 units, no soldiers, 7 buildings at 10 minutes; `rus,rus` the same, `fra,fra` and England train 46 to 98 soldiers). Cause: the bot researched `eurmil.1` (food140) to unlock unit production, but the mill upgrade's common prefix is `rus` for Russia and Ukraine and `tur` for Turkey and Algeria (`_ai_GetCommonNationName`), so Russia never got it. Fixed in `EconomyAi.UpgradeId`; with it `rus,rus` trains 12 to 48 soldiers a bot by 10 minutes on seeds 1 to 3. Ukraine, Turkey and Algeria get the right prefix too but their other AI differences are still not ported.

Not done: the Unity acceptance run (lobby, Start, save, menu, Load, same tick and checksum; mixed 2v2 by hand) and the review pass.

Re-checked 2026-12-16 (seeds 1 to 3): the 2v2 mixed game is deterministic and every bot trains soldiers; `random` resolved to `rus` on all three seeds and `ukr,tur` left Ukraine with 0 soldiers; both fixed the same day (`PLAN.md`, N0: seed mixing in `SimRandom.ForChoices`, Ukraine's own infantry role).
