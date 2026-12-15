# Documentation index

Conventions used across `docs/ui/`, `docs/behavior/`, `docs/engine/` and the generated references:

- Every topic doc has the headings **Status**, **Source**, **Rules**, **Measured checks**, **Open questions**, **Implementation impact**.
- Confidence tags are inline: `[script]` (read from the shipped Cossacks 3 scripts/configs), `[exe]` (read from `cossacks.exe` via static/binary Ghidra analysis; derived behaviour/constants only, no game code copied), `[measured]` (a row in `tests/parity/*.csv` or a recorded check), `[fitted]` (a guess that matches a measurement), `[open]` (engine-side or not yet checked). Script paths are relative to the game's `data` folder.
- Nothing from the game's files is copied into the repo: docs quote keys, constants, coordinates and derived numbers only.
- `docs/balance.md` is generated: `hussars-headless reference --out docs/balance.md`.

## Plan and overview

- [PLAN.md](PLAN.md) — phases, milestones, what is left.
- [launcher-plan.md](launcher-plan.md) — launcher and skirmish setup plan (lobby, nations, teams, rules, save/load).
- [sim.md](sim.md) — simulation rules as implemented, shortcuts and open parity items.
- [p6-notes.md](p6-notes.md) — Windows parity measurement review and open list.
- [audit-2026-12-15.md](audit-2026-12-15.md) — playability blockers and behaviour deviations found 2026-12-15, with the fix for the first.
- [camera.md](camera.md) — RTS camera model and original camera config.
- [legal.md](legal.md) — using the user's game data.
- [balance.md](balance.md) — generated balance reference (nations, rosters, stats, menus, upgrades).

## UI

- [ui/input.md](ui/input.md) — hotkeys, mouse/selection model, order modes, control groups, camera keys, input→sim contract.
- [ui/hud.md](ui/hud.md) — resource bar, indicators, HUD anchors, announcements, panel summary.
- [ui/unitpanel.md](ui/unitpanel.md) — selection panel: layout, stats, control grid, tooltips, queues, markets, squads.
- [ui/text.md](ui/text.md) — locale tables and keys, name lookup, tooltips, fonts and colours.
- [ui/screens.md](ui/screens.md) — single-player screen map, pause/load/settings flow.
- [ui/lobby.md](ui/lobby.md) — custom game/skirmish lobby settings, options and defaults.
- [ui/endgame.md](ui/endgame.md) — victory/defeat conditions, end-game dialog, statistics and score.
- [ui/minimap.md](ui/minimap.md) — minimap geometry, colours, interaction, config.

## Behavior

- [behavior/orders.md](behavior/orders.md) — order types, queueing, rally points, production queues, movement/formation orders.
- [behavior/buildings.md](behavior/buildings.md) — placement, collision footprint/mask, construction stages, doors/exit points.
- [behavior/vision.md](behavior/vision.md) — sight radius, fog states, reveal, interaction with targeting/AI (sight radius measured in the original).
- [behavior/combat.md](behavior/combat.md) — fire, siege vs buildings, garrisons/towers/walls/gates, cavalry, squad effects, healing/death/drops, stances and capture.
- [behavior/economy.md](behavior/economy.md) — market/trade, population, mercenaries and rebellion, difficulty levels, all upgrade kinds, fields/mines, upkeep and warnings.
- [ai.md](ai.md) — original AI scheduling, difficulty levels, economy and war AI, nation roles, port status and ordered backlog.

## Engine (`engine/`)

- [engine/engine-notes.md](engine/engine-notes.md) — derived `cossacks.exe` engine facts: timers/game speed, profile paths and defaults, native API surface notes, topic-doc pointers.

## Formats (`formats/`)

Original file formats and how they are read: `aaf`, `acl`, `actor`, `buildings`, `locale`, `map`, `mapgen`, `materials`, `osm`, `oss`, `pattern`, `scripts`, `structtext`, `terrain`.

## Tools

- `hussars-headless reference [--out docs/balance.md] [--nation eng]` — regenerate the balance reference.
- `tools/research/gui_inventory.py` — read-only inventory of the shipped GUI scripts (files, hotkeys, shortcuts, locale keys, image names); writes a working report (keep it in `.artifacts/`).
