# Skirmish AI for Cossacks 3

Skirmish AI is an unofficial Windows mod for the original Cossacks 3, Steam build 3154226. It changes computer players in offline skirmishes, with Normal as the first balance target. Units, nations, prices, prerequisites and difficulty multipliers use the game's settings.

## Install

Close Cossacks 3, extract the package and open PowerShell in the extracted folder. Set `$game` to your Cossacks 3 folder. Steam’s **Manage → Browse local files** opens that folder.

```powershell
$game = 'D:\SteamLibrary\steamapps\common\Cossacks 3'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1 -GameFolder $game -OutputFolder (Join-Path $game 'mods')
```

The builder creates `mods\SkirmishAI` from the scripts in your installed copy. Launch the **Mod Manager** from Steam, enable **SkirmishAI**, then start a new single-player random-map skirmish. Enable the mod by itself for the first test because other AI mods can override the same two script files. To revert, untick **SkirmishAI** and restart the game.

To inspect the mod before installing it, omit `-OutputFolder`. The builder writes `output\SkirmishAI` next to `Build.ps1`. The package contains the builder and AI changes. It generates the two game script overrides locally.

## Changes

- The AI begins a small infantry queue once it has a barracks and a working food economy. It queues ranged support earlier and assigns up to 24 melee and 8 ranged infantry to guard its main town centre. The reserve uses the regular guard order and replaces losses from local recruits.
- Peninsulas, Islands, Several Continents, Mediterranean and Coastal can start a single port once the AI has a market, barracks and a shore with a route into deeper water. Its first combat ships use the usual artillery-depot requirement. A second port follows an established fleet.
- Nearby warships of different classes can combine into groups of up to five. A group without a naval target can move into open water off its own port. On island maps the first two warships come before a ferry. Ferries use the original loading and landing AI.

## First playtest

- **Land**. Play Poland against Russia on Normal with Thousands resources and default starts. Attack with the first 36 pikemen, officer and drummer. Record the time of contact and whether that one attack takes the town centre or shuts down the barracks. A stock run formed the brigade at around 9:15.
- **Coastal or Mediterranean**. Record when the AI finishes its first port and launches its first warship. Send ships into the same waters and check if the AI meets them together.
- **Islands**. Record the first port, first group of warships and first successful enemy landing. If ships stall, include the map shape, nation, game time and approximate location.

With game logging enabled, search the latest Cossacks 3 log for `SKIRMISH AI active`, `SKIRMISH AI reserve` and `SKIRMISH AI fleet grouped`.
