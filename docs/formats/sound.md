# Sound (`data/sounds/`)

**Status:** reversed and read. Code: `src/Hussars.Formats/SndReader.cs`; Unity playback: `unity/Assets/Hussars/Scripts/Audio/SkirmishAudio.cs`. Tool: `tools/research/snd.py` (`--check`, or a library name for its clip table). Docs: `structtext.md`.

The audio files are standard Ogg Vorbis (`.ogg`) with a plain text **struct-text index** `.snd` beside them. The `.snd` holds no audio and no binary fields.

## Files

| Folder | Files |
|---|---|
| `data/sounds/units/` | `units.snd` + 247 `.ogg`: weapon shots (`musket1..15`, `shotcannon1..4`, `shotcannoncannister1..4`, `shothowitzer`, `shotmulticannon`, `shotmortar`, `shotship`, `arrow1..7`, `firearrow1..8`), impacts and explosions, sabre/bayonet hits, deaths, walking, working (`workwood`, `workstone`, `workconstruct1..12`) |
| `data/sounds/interface/` | `interface.snd` + 51 `.ogg`: UI (`btnhover`, `btnclick`, `cancel`, `construct`), building-finished `bld` + 3-letter tail (`bldmil`, `bldcen`, `bldcentur`, ...), upgrades (`upg*`), selection/ack voices (`selectpeasant1..6`, `selectship`, `drummer`, `bagpiper`, `officer1..2`), `alarm` |
| `data/sounds/ambient/` | `ambient.snd` + 27 `.ogg`: one looping music track per nation (`eng`, `fra`, `rus`, `tur`, ...) and ambient loops (`amb_atmosphere`, `amb_towneur`, `amb_wind`, `amb_windmill`, `amb_sea`) |

`data/sounds/sounds.slc` is also struct text and lists the three libraries (`NameLibrary=` + `FileNameLibrary=.\data\sounds\<lib>\<lib>.snd`). `data/sounds/manager.cfg` has the mixer defaults read by the original engine: `Environment = seDefault`, `MaxChannels = 48`, `OutputFrequency = 44100`, `UpdateFrequency = 60`, distance/roll-off/Doppler/height/scale factors. Neither file is needed by `SndReader` (it scans `data/sounds/**/*.snd`).

## `.snd` structure

Struct text like `.actor`/`.acl` (all values are strings, CRLF):

```
sound : section.begin                 <- base template: Name/Path empty, holds the defaults
   Name =
   Path =
   DefPriority = 100
   DefVolume = 1
   DefMinDistance = 1
   DefMaxDistance = 100
   DefInsideConeAngle = 360
   DefOutsideConeAngle = 360
   DefConeOutsideVolume = 1
   DefNbLoops = 1
   DefFrequency = -1
   DefRandomOffset = 0
   DefKillSndOutOfRad = False
   VolumeGroup = svgSFX
section.end
section.begin {refkey=sound}          <- one clip; inherits the template, overrides what differs
   Name = musket1
   Path = .\data\sounds\units\musket1.ogg
   DefPriority = 1000
section.end
```

- `Path` is a game path relative to the install root (`.\data\sounds\...\x.ogg`), like `.actor` paths; resolve it under the root either way (`/` or `\`).
- Sections with an empty `Name` are templates and not clips. In `ambient.snd` the templates are named `music` and `ambient` and **also are the first clip** (`alg`, `amb_atmosphere`); the following entries copy them with `{refkey=music}` / `{refkey=ambient}`.
- `{refkey=...}` without `refurl` is a same-file reference to the **named section** at section level (the `.snd` files use this, as do `brushes.mat`/`water.mat`/terrain `decals.*`). Inside a `struct.begin` block the same-file ref means the enclosing section as built so far (existing `.prop` pattern). `StructText` handles both.
- Every shipped `Name` is unique within its library and every `Path` exists; `SndReader` reports duplicates/missing `.ogg` as problems instead of throwing.

Fields `SndReader` exposes per clip: `Name`, `Path`, resolved `File`, `Volume` (`DefVolume`, default 1; some interface clips 0.3), `Priority` (`DefPriority`), `VolumeGroup`. Defaults inherited from the template: units `svgSFX` with priority 100 (weapons 1000), interface `svgInterface` priority 10000, nation music `svgMusic` priority 100000 and ambient loops `svgAmbient` priority 90000. The distance/cone/frequency fields exist on the templates (all defaults except `svgAmbient` having `DefFrequency = 0`) and are not used by the Unity mix, which is 2D like the original's isometric sound grid.

## How the scripts use the names

- Weapon fire is `gWeapons[id].sndind` -> units library: `SHOTMUSKET` -> `musket1..15`, `PPOINTT`/`PPOINTTTOW` -> `shotcannon1..4`, `PPOINTTKOR` -> `shotship1..4`, `PSMPOINTTPUS` -> `shotcannoncannister1..4`, `DIMMORT1` -> `shothowitzer1..4`, `DIMMORT2NEW` -> `shotmortar1..4`, `PSMPOINTT` -> `shotmulticannon1..4`, `STRELA` -> `arrow1..7`, `OSTRELA` -> `firearrow1..8` (`lib/weapon.script`).
- Building completes (`units/building.inc/ontagstates.inc`): `bld` + last 3 characters of the building sid, plus `tur` for `turcen`, `algcen`, `turtem`, `algtem` -> interface clip (`engcen` -> `bldcen`, `engmil` -> `bldmil`, `turcen` -> `bldcentur`). The finished-building sound is per building, not per nation.
- Construction work: `workconstruct1..12` in the units library (hammer hits while the build animation runs). Upgrades play interface `upg` + 3-letter tail (`lib/player.script`: `upg` + `SubStr(sid, len-2, 3)`).
- Selection/ack voices live only in the interface library: `selectpeasant1..6`, `selectship`, `drummer`, `bagpiper`, `officer1..2`.
- `gc_snd_ind_*` constants in `dmscript.global` index the script-side `gSoundLibrary` lists built by `lib/sound.script`; the engine plays those names from the loaded `.snd` libraries.

## Unity playback (`SkirmishAudio`)

`unity/Assets/Hussars/Scripts/Audio/SkirmishAudio.cs` (namespace `Hussars.Game`):

```csharp
audio = gameObject.AddComponent<SkirmishAudio>();
audio.Init(install, transform);          // after the camera with its AudioListener exists
audio.PlayMusic(nationSid);              // ambient.snd clip named like the nation (eng, fra, ...), loops
audio.PlayAmbient();                     // map ambience: amb_wind on land, amb_sea + quieter amb_wind on water
audio.PlayAmbient("amb_towneur");        // or one named ambient.snd loop on the primary ambient source
audio.SetAmbientForMap(water: true, winter: false); // stores map flags and applies the ambience above
audio.StopAmbient();
audio.PlayAck(unit.Type);                // or PlayAck(unitSid)
audio.PlayFootstep(unit.Type, walking: true); // walkinfcloth/walkpea/walkcavslow|fast/walkartwheels|mortar/walkboat|ship
audio.PlayImpact("arrow");               // arrow, sabre, bayonet, cannon, ship, mortar, water, burn, explosion
audio.PlayImpact(unit.Type);             // target type: ship/building -> cannonball clip, otherwise arrow default
audio.PlayExplosion();                   // cannonexpl1..3
audio.PlayDeath(unit.Type);              // deathinf/deathcav/deathart/deathbuilding/deathship
audio.PlayWeapon(unit.Type, weapon);     // musket / arrow / cannon / howitzer / mortar / multicannon / ship
audio.PlayShot(cannon: true);            // simple musket vs cannon form
audio.PlayConstruction(false);           // hammer workconstruct
audio.PlayConstruction(true, unit.Type.Sid); // finished building bldXXX
audio.PlayUi("btnclick");                // or "btnhover", "cancel", ...
```

`.ogg` clips load lazily on first use with `UnityWebRequestMultimedia.GetAudioClip(fileUri, AudioType.OGGVORBIS)` and stay cached; a missing clip/entry is logged once and skipped, and no `AudioListener` disables audio at `Init`. The player log shows `[Hussars] audio: <libraries> (<n> clips)`, `[Hussars] audio: volumes music=<v> sfx=<v> ui=<v> ack=<v> ambient=<v>`, `[Hussars] audio: decoded <clip>` once, `[Hussars] audio: music <name>`, `[Hussars] audio: ambient <name>`, and a warning for each missing/undecodable clip (and for an unparseable volume variable). All sounds are 2D (`AudioSource.spatialBlend = 0`): one SFX source for `PlayOneShot` (gunfire, footsteps, impacts, deaths, explosions, construction, ack/UI), one looping music source and two looping ambient sources primary/secondary. Time throttles per family: musket 55 ms, cannon 120 ms, ack 120 ms, UI 40 ms, hammer 120 ms, footsteps 250 ms per walk family, deaths 120–200 ms, explosion 150 ms, impacts 60–200 ms per kind. On destruction all sources are stopped and the audio objects and cached clips are destroyed.

Volume knobs are environment variables read at `Init`, parsed as invariant floats clamped to 0–1; unset or invalid values keep the defaults: `HUSSARS_MUSICVOL` (0.55), `HUSSARS_SFXVOL` (0.55), `HUSSARS_UIVOL` (0.5), `HUSSARS_ACKVOL` (0.55), `HUSSARS_AMBIENTVOL` (0.25). The SFX knob scales the old absolute family levels proportionally so the default mix is unchanged. Ambient loops play at `DefVolume * HUSSARS_AMBIENTVOL * layerScale` (water secondary wind layer 0.6).

Not imported into `GameData`; the component reads the index directly from the install root at runtime. Shortcuts: the index has no snow loop, so `winter` does not change ambience; infantry footsteps use `walkinfcloth` only (`walkinfmetal` and `walkpeastone` have no unit-to-material mapping); unknown impact kinds fall back to `arrowimpact1..8`; ships use `deathship` for both ship and boat deaths; only the index's own voice clips are used (no per-unit voice lines).
