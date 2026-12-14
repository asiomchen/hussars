# Hussars Engine

A from-scratch, open-source engine that plays **Cossacks 3** natively on macOS (Apple silicon), built with Unity 6.7 LTS + DOTS. It uses the game data from **your own copy** of Cossacks 3; no game content is included here.

> Not affiliated with or endorsed by GSC Game World. "Cossacks" is a trademark of its owner. You need a legally installed copy of Cossacks 3 (Steam or GOG) to use this.

**Status:** Importer (P1), 3D formats (P2), rendering (P3), map generator (P4), simulation core (P5) and the core parity measurements (P6) are in; the rough Unity skirmish (R1) — skirmish session, input, unit panel and a first port of the original AI — is the current focus, with the full roadmap and open items in [docs/PLAN.md](docs/PLAN.md) and the documentation index in [docs/README.md](docs/README.md). The current focus is **single player**.

## Layout

```
hussars/
├── Hussars.slnx              ← .NET solution (engine code outside Unity)
├── Directory.Build.props    ← shared C# settings (C# 9, nullable, output to .artifacts/)
├── Directory.Build.targets  ← copies engine DLLs into the Unity project
├── src/
│   ├── Hussars.Formats/      ← readers for the original formats, incl. a DWScript interpreter for the game scripts
│   ├── Hussars.Importer/     ← finds your Cossacks 3 install, imports its data
│   ├── Hussars.Sim/          ← game rules (plain C#, no Unity)
│   ├── Hussars.AI/           ← AI players
│   └── Hussars.Headless/     ← command-line runner (no graphics)
├── tests/Hussars.Tests/      ← xUnit tests
├── unity/                   ← Unity 6.7 project (presentation)
├── tools/
│   ├── build_mac.sh         ← builds, signs and checks the macOS app
│   └── research/            ← Python (uv) scripts for reverse-engineering formats
└── docs/                    ← plan, legal notes, format docs (docs/formats/)
```

Engine libraries target **.NET Standard 2.1** so Unity can load them; they're built with `dotnet` and copied to `unity/Assets/Plugins/Hussars/` automatically.

## Setup on your Mac (once)

1. **.NET SDK 10:** `brew install --cask dotnet-sdk`, then check with `dotnet --version`.
2. **Unity Hub + Unity 6.7 LTS** (Apple silicon editor) from unity.com. In the Hub's install options, keep **Mac Build Support (Mono)**. You'll need a free Unity account (Unity Personal).
3. **uv** (for the research tools): `brew install uv`.

## Phase 0 checklist

```bash
cd ~/Documents/projects/hussars
dotnet test Hussars.slnx                           # 1. builds the engine libraries and runs tests
dotnet run --project src/Hussars.Headless -- info  # 2. should print arm64 and find your game
```

3. **Unity setup (headless, one command).** Make sure you're signed in to Unity Hub with a Personal licence, and the project isn't open in Unity:
   ```bash
   bash tools/setup_unity.sh      # installs DOTS + URP packages, creates the boot scene (first run: several minutes)
   ```
   Prefer clicking? Unity Hub → Add → *Add project from disk* → `hussars/unity`, then use the **Hussars** menu: **1. Install packages**, **2. Create boot scene**.
4. **Build, sign and verify the app:**
   ```bash
   bash tools/build_mac.sh
   open build/mac/Hussars.app
   ```

**Phase 0 is done when** `Hussars.app` opens, shows the engine title (e.g. "Hussars Engine 0.1.0 · P1"), the architecture **Arm64**, and the path of your Cossacks 3 install, and `build_mac.sh` reports `arm64` and a valid signature.

### About signing

By default `build_mac.sh` signs **ad-hoc** (fine on your own Mac). For builds other people can open without warnings, you need an Apple Developer account ($99/yr). Set `HUSSARS_SIGN_IDENTITY="Developer ID Application: Your Name (TEAMID)"` and the script signs with the hardened runtime. Notarization comes at release time (P10).

## CI

The GitHub Actions workflow in `.github/workflows/ci.yml` builds and tests the .NET solution on macOS and Linux. The Unity player build still runs locally because CI has no Unity licence configured.

## Importing your game data (P1)

```bash
dotnet run -c Release --project src/Hussars.Headless -- import   # ~2 s
```

This runs the game's own setup scripts (unit stats, nations, upgrades), reads the locale and animation tracks, and writes the import cache to `~/Library/Application Support/Hussars/cache/gamedata.json`. It stays on your machine. `info` tells you if the cache is out of date after a game update. How it works: [docs/formats/scripts.md](docs/formats/scripts.md).

**Checking it against the Cossacks 3 Almanac** (the P1 exit test): download the almanac's `data.json` from https://github.com/Avatarchik/cossacks-3-almanac (keep it outside this repo), then

```bash
dotnet run -c Release --project src/Hussars.Headless -- parity ~/Downloads/data.json
```

It should end with `PARITY OK` (714/714 units). Known places where the almanac misreads the scripts are listed with their reasons.

## Commands

```bash
dotnet build Hussars.slnx                            # build engine libs (+ copy into Unity)
dotnet test Hussars.slnx                             # run tests
dotnet run --project src/Hussars.Headless -- info    # environment, install detection, cache status
dotnet run --project src/Hussars.Headless -- import  # build the import cache (add --out file.json to write elsewhere)
dotnet run --project src/Hussars.Headless -- parity <almanac data.json>   # P1 exit check
dotnet run --project src/Hussars.Headless -- reference --out docs/balance.md   # regenerate the balance reference from your install
bash tools/preview_models.sh                          # P2 check: Unity renders units + town centre to build/preview/
bash tools/bench_units.sh                              # P3 check: 10,000 animated units, frame times and screenshots
bash tools/camera_demo.sh                              # P3 camera movement checks and screenshots
bash tools/landscape_demo.sh                           # P3: original mission terrain and saved armies, screenshots and frame times
bash tools/setup_unity.sh                           # one-time Unity setup (packages, boot scene)
bash tools/build_mac.sh                             # full macOS app build
powershell -ExecutionPolicy Bypass -File tools\build_win.ps1   # Windows player + build\Hussars-win64.zip (unzip, run Install.cmd); close the Unity editor first
cd tools/research && uv run inventory.py            # list file types in your game data
```

Set `COSSACKS3_PATH` if your game is somewhere unusual.
