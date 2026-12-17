#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Hussars.Formats;
using Hussars.Importer;
using Hussars.Sim;
using UnityEngine;
using UnityEngine.Networking;

namespace Hussars.Game
{
    /// <summary>
    /// Skirmish sound: reads the install's <c>data/sounds/*/*.snd</c> index (<see cref="SndReader"/>) and plays the
    /// standard Ogg Vorbis files through Unity's decoder. Clips load lazily on first use and are cached. Throttled per
    /// family so a volley is one or two shots, not every musket at once. Missing index, clips or AudioListener only log
    /// (once) and stay silent, so scripted and headless runs never fail.
    /// </summary>
    public sealed class SkirmishAudio : MonoBehaviour
    {
        public const float SfxVolume = 0.55f, UiVolume = 0.5f, MusicVolume = 0.55f, AckVolume = 0.55f, AmbientVolume = 0.25f;
        private const float MusketInterval = 0.055f, CannonInterval = 0.12f, AckInterval = 0.12f, UiInterval = 0.04f, BuildInterval = 0.12f;
        private const float FootstepInterval = 0.25f;

        private enum ClipUse { Sfx, Music, AmbientA, AmbientB }

        private readonly Dictionary<string, SoundLibrary> _libraries = new Dictionary<string, SoundLibrary>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _loading = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _nextPlay = new Dictionary<string, float>();
        private readonly HashSet<string> _warned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly System.Random _rng = new System.Random();
        private readonly string?[] _ambientWanted = new string?[2];
        private readonly float[] _ambientScale = new float[2];
        private AudioSource _sfx = null!;
        private AudioSource _music = null!;
        private AudioSource[] _ambient = Array.Empty<AudioSource>();
        private GameObject? _audioRoot;
        private bool _initialized;
        private bool _ready;
        private bool _musicOn;
        private bool _ambientWater;
        private bool _loggedClip;
        private string? _musicWanted;
        private float _musicVolume = MusicVolume, _sfxVolume = SfxVolume, _uiVolume = UiVolume, _ackVolume = AckVolume, _ambientVolume = AmbientVolume;

        /// <summary>True when the index and an AudioListener are present and sounds can play.</summary>
        public bool Ready => _ready;
        public bool MusicPlaying => _music != null && _music.isPlaying;
        public int ClipCount { get; private set; }

        /// <summary>Call once after the camera (with its AudioListener) exists. Reads the index and creates 2D sources for SFX, music and ambience.</summary>
        public void Init(GameInstall install, Transform root)
        {
            if (_initialized) return;
            _initialized = true;
            if (install == null) return;
            if (UnityEngine.Object.FindAnyObjectByType<AudioListener>() == null)
            {
                Debug.Log("[Hussars] audio off: no AudioListener in the scene");
                return;
            }
            var problems = new List<string>();
            try
            {
                foreach (var lib in SndReader.ReadAll(install.Root, problems))
                {
                    _libraries[lib.Name] = lib;
                    ClipCount += lib.Clips.Count;
                }
            }
            catch (Exception e) { problems.Add(e.Message); }
            foreach (var problem in problems) Debug.LogWarning("[Hussars] " + problem);
            if (_libraries.Count == 0)
            {
                Debug.LogWarning("[Hussars] audio: no data/sounds/*.snd libraries found under " + install.Root);
                return;
            }
            _musicVolume = ReadVolume("HUSSARS_MUSICVOL", MusicVolume);
            _sfxVolume = ReadVolume("HUSSARS_SFXVOL", SfxVolume);
            _uiVolume = ReadVolume("HUSSARS_UIVOL", UiVolume);
            _ackVolume = ReadVolume("HUSSARS_ACKVOL", AckVolume);
            _ambientVolume = ReadVolume("HUSSARS_AMBIENTVOL", AmbientVolume);
            var parent = root != null ? root : transform;
            _audioRoot = new GameObject("Skirmish audio");
            _audioRoot.transform.SetParent(parent, false);
            _sfx = _audioRoot.AddComponent<AudioSource>();
            _sfx.playOnAwake = false;
            _sfx.spatialBlend = 0f;   // flat isometric mix, as the original's sound grid
            _music = _audioRoot.AddComponent<AudioSource>();
            _music.playOnAwake = false;
            _music.loop = true;
            _music.spatialBlend = 0f;
            _ambient = new AudioSource[2];
            for (var i = 0; i < _ambient.Length; i++)
            {
                var source = _audioRoot.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.loop = true;
                source.spatialBlend = 0f;
                _ambient[i] = source;
            }
            _ready = true;
            Debug.Log($"[Hussars] audio: {string.Join(", ", _libraries.Keys)} ({ClipCount} clips)");
            Debug.Log($"[Hussars] audio: volumes music={_musicVolume:0.##} sfx={_sfxVolume:0.##} ui={_uiVolume:0.##} ack={_ackVolume:0.##} ambient={_ambientVolume:0.##}");
        }

        /// <summary>Loops the human nation's ambient music entry (e.g. <c>eng</c>); falls back to eng, then any svgMusic clip.</summary>
        public void PlayMusic(string? nationSid = null)
        {
            if (!_ready || !_libraries.TryGetValue("ambient", out var lib)) return;
            SoundClip? clip = null;
            if (!string.IsNullOrEmpty(nationSid) && lib.TryGet(nationSid!, out var native) && IsMusic(native)) clip = native;
            if (clip == null && lib.TryGet("eng", out var eng) && IsMusic(eng)) clip = eng;
            if (clip == null)
                for (var i = 0; i < lib.Clips.Count; i++)
                    if (IsMusic(lib.Clips[i])) { clip = lib.Clips[i]; break; }
            if (clip == null) return;
            _musicWanted = clip.Name;
            _musicOn = true;
            if (_music.clip != null && _music.clip.name == clip.Name)
            {
                if (!_music.isPlaying) { _music.volume = Mathf.Clamp01(clip.Volume * _musicVolume); _music.Play(); }
                return;
            }
            if (_clips.TryGetValue(clip.File!, out var audio)) { StartMusic(audio, clip); return; }
            if (_loading.Add(clip.File!)) StartCoroutine(LoadClip(clip, ClipUse.Music, 1f));
        }

        public void StopMusic()
        {
            _musicOn = false;
            if (_music != null) _music.Stop();
        }

        /// <summary>Loops one ambient clip from ambient.snd by name (e.g. <c>amb_wind</c>); null replays the map ambience.</summary>
        public void PlayAmbient(string? name = null)
        {
            if (!_ready) return;
            if (string.IsNullOrWhiteSpace(name)) { ApplyAmbientForMap(); return; }
            AmbientLayer(1, null, 0f);
            AmbientLayer(0, AmbientClip(name!.Trim(), fallback: false), 1f);
        }

        /// <summary>
        /// Ambience for the map: wind on land, sea plus a quieter wind layer on water. shortcut: the index has no snow
        /// loop, so winter and summer share the same clips.
        /// </summary>
        public void SetAmbientForMap(bool water, bool winter)
        {
            _ambientWater = water;
            if (!_ready) return;
            ApplyAmbientForMap();
        }

        public void StopAmbient()
        {
            _ambientWanted[0] = null;
            _ambientWanted[1] = null;
            foreach (var source in _ambient) if (source != null) source.Stop();
        }

        private void ApplyAmbientForMap()
        {
            if (!_ready) return;
            if (_ambientWater)
            {
                AmbientLayer(0, AmbientClip("amb_sea", fallback: true), 1f);
                AmbientLayer(1, AmbientClip("amb_wind", fallback: false), 0.6f);
            }
            else
            {
                AmbientLayer(0, AmbientClip("amb_wind", fallback: true), 1f);
                AmbientLayer(1, null, 0f);
            }
        }

        private SoundClip? AmbientClip(string name, bool fallback)
        {
            if (_libraries.TryGetValue("ambient", out var lib))
            {
                if (lib.TryGet(name, out var clip) && clip.File != null) return clip;
                WarnOnce("missing ambient/" + name);
                if (fallback)
                {
                    if (lib.TryGet("amb_atmosphere", out var atmosphere) && atmosphere.File != null) return atmosphere;
                    for (var i = 0; i < lib.Clips.Count; i++)
                        if (lib.Clips[i].File != null && lib.Clips[i].VolumeGroup.Equals("svgAmbient", StringComparison.OrdinalIgnoreCase)) return lib.Clips[i];
                }
                return null;
            }
            WarnOnce("missing ambient/" + name);
            return null;
        }

        private void AmbientLayer(int slot, SoundClip? clip, float layerScale)
        {
            _ambientWanted[slot] = clip?.Name;
            _ambientScale[slot] = layerScale;
            var source = _ambient[slot];
            if (clip == null || clip.File == null)
            {
                source.Stop();
                source.clip = null;
                return;
            }
            if (source.clip != null && source.clip.name != clip.Name) source.Stop();
            if (_clips.TryGetValue(clip.File, out var audio)) { StartAmbient(slot, audio, clip); return; }
            if (_loading.Add(clip.File)) StartCoroutine(LoadClip(clip, slot == 0 ? ClipUse.AmbientA : ClipUse.AmbientB, 1f));
        }

        private void StartAmbient(int slot, AudioClip audio, SoundClip clip)
        {
            var source = _ambient[slot];
            var volume = Mathf.Clamp01(clip.Volume * _ambientVolume * _ambientScale[slot]);
            if (source.clip != null && source.clip.name == clip.Name)
            {
                source.volume = volume;
                if (!source.isPlaying) source.Play();
                return;
            }
            source.clip = audio;
            source.loop = true;
            source.volume = volume;
            source.Play();
            Debug.Log($"[Hussars] audio: ambient {clip.Name}");
        }

        /// <summary>
        /// Selection / order acknowledgement from the interface library: selectpeasant1..6, selectship, drummer,
        /// bagpiper or officer1/2. Buildings are silent. shortcut: the index has no per-unit voice lines, so other
        /// land units share selectpeasant.
        /// </summary>
        public void PlayAck(UnitType? type)
        {
            if (!_ready) return;
            if (type == null) { PlayInterfaceFamily("ack", "selectpeasant", 6, AckInterval, _ackVolume); return; }
            if (type.IsBuilding) return;
            if (type.Water) { PlayInterface("ack", "selectship", AckInterval, _ackVolume); return; }
            AckFor(type.Sid.ToLowerInvariant());
        }

        /// <summary>Acknowledgement for callers that only have a sid (no ship/peasant usage flag).</summary>
        public void PlayAck(string? unitSid)
        {
            if (!_ready) return;
            AckFor((unitSid ?? "").ToLowerInvariant());
        }

        public void PlayAck() => PlayAck((UnitType?)null);

        private void AckFor(string sid)
        {
            if (sid == "bagpiper") { PlayInterface("ack", "bagpiper", AckInterval, _ackVolume); return; }
            if (sid.StartsWith("drummer", StringComparison.Ordinal)) { PlayInterface("ack", "drummer", AckInterval, _ackVolume); return; }
            if (sid.StartsWith("officer", StringComparison.Ordinal))
            {
                PlayInterface("ack", _rng.Next(2) == 0 ? "officer1" : "officer2", AckInterval, _ackVolume);
                return;
            }
            PlayInterfaceFamily("ack", "selectpeasant", 6, AckInterval, _ackVolume);
        }

        /// <summary>Gunfire: random musket1..15 or shotcannon1..4 from the units library, throttled per kind.</summary>
        public void PlayShot(bool cannon)
        {
            if (!_ready) return;
            if (cannon) PlayShotFamily("cannon", "shotcannon", 4, SfxScale(0.7f), CannonInterval);
            else PlayShotFamily("musket", "musket", 15, SfxScale(SfxVolume), MusketInterval);
        }

        /// <summary>Shot sound for a unit type (and optionally the weapon that hit): musket, arrow, cannon, howitzer, mortar, multicannon or ship gun.</summary>
        public void PlayWeapon(UnitType type, WeaponType? weapon = null)
        {
            if (!_ready || type == null) return;
            if (type.IsBuilding)
            {
                if (type.Weapons.Count > 0) PlayShotFamily("cannon", "shotcannon", 4, SfxScale(0.7f), CannonInterval);
                return;
            }
            var kind = weapon?.Kind ?? 0;
            if (weapon == null)
                for (var i = 0; i < type.Weapons.Count; i++)
                {
                    var k = type.Weapons[i].Kind;
                    if (k == UnitType.KindBullet || k == UnitType.KindArrow || k == UnitType.KindFireArrow) { kind = k; break; }
                }
            if (type.IsGun || type.Water)
            {
                var sid = type.Sid.ToLowerInvariant();
                if (sid.Contains("howitzer")) PlayShotFamily("howitzer", "shothowitzer", 4, SfxScale(0.7f), CannonInterval);
                else if (sid.Contains("mortar")) PlayShotFamily("mortar", "shotmortar", 4, SfxScale(0.7f), CannonInterval);
                else if (sid.Contains("multicannon")) PlayShotFamily("multicannon", "shotmulticannon", 4, SfxScale(0.7f), CannonInterval);
                else if (type.Water) PlayShotFamily("ship", "shotship", 4, SfxScale(0.65f), CannonInterval);
                else PlayShotFamily("cannon", "shotcannon", 4, SfxScale(0.7f), CannonInterval);
            }
            else if (kind == UnitType.KindArrow || (kind == 0 && type.IsArcher)) PlayShotFamily("arrow", "arrow", 7, SfxScale(SfxVolume), 0.07f);
            else if (kind == UnitType.KindFireArrow) PlayShotFamily("firearrow", "firearrow", 8, SfxScale(SfxVolume), 0.07f);
            else if (kind == UnitType.KindBullet) PlayShotFamily("musket", "musket", 15, SfxScale(SfxVolume), MusketInterval);
            // melee kinds (pike, sword) have no gunfire sound
        }

        /// <summary>
        /// Movement sound from the units walk clips: infantry, peasants, cavalry (slow walk or fast run), artillery
        /// wheels/mortar, ships/boats. Throttled per family; buildings are silent.
        /// </summary>
        public void PlayFootstep(UnitType? type, bool walking = true)
        {
            if (!_ready || type == null || type.IsBuilding) return;
            var sid = type.Sid.ToLowerInvariant();
            string prefix;
            int count;
            if (type.Water)
            {
                if (sid.Contains("boat")) { prefix = "walkboat"; count = 12; }
                else { prefix = "walkship"; count = 14; }
            }
            else if (type.IsGun)
            {
                if (sid.Contains("mortar")) { prefix = "walkartmortar"; count = 10; }
                else { prefix = "walkartwheels"; count = 9; }
            }
            else if (type.Usage == UnitType.UsagePeasant || sid.Contains("peasant"))
            {
                prefix = "walkpea"; count = 5;
            }
            else if (IsCavalry(type))
            {
                prefix = walking ? "walkcavslow" : "walkcavfast";
                count = walking ? 11 : 12;
            }
            else
            {
                // shortcut: the index splits infantry boots into walkinfcloth/walkinfmetal but has no unit->material field, so all foot uses cloth
                prefix = "walkinfcloth"; count = 8;
            }
            PlayUnitsFamily("walk:" + prefix, prefix, count, _sfxVolume * 0.45f, FootstepInterval);
        }

        /// <summary>
        /// Impact sound from units.snd by kind: arrow (default), sabre, bayonet, cannon/building, ship, mortar/ground,
        /// water, burn or explosion. Unknown kinds use arrowimpact. Throttled per family.
        /// </summary>
        public void PlayImpact(string? kind = null)
        {
            if (!_ready) return;
            switch ((kind ?? "").Trim().ToLowerInvariant())
            {
                case "sabre": case "sword": case "melee":
                    PlayUnitsFamily("impact:sabre", "sabre", 11, _sfxVolume, 0.08f); break;
                case "bayonet": case "blood":
                    PlayUnitsFamily("impact:bayonet", "bayonetbloodhit", 7, _sfxVolume, 0.08f); break;
                case "cannon": case "building": case "cannonball":
                    PlayUnitsFamily("impact:cannon", "cannonballhitbuilding", 2, _sfxVolume * 0.8f, 0.12f); break;
                case "ship":
                    PlayUnitsClip("impact:ship", "cannonballhitship", _sfxVolume * 0.8f, 0.12f); break;
                case "mortar": case "ground":
                    PlayUnitsClip("impact:mortar", "mortarballhitground", _sfxVolume * 0.8f, 0.12f); break;
                case "water": case "splash":
                    PlayUnitsFamily("impact:water", "watersplash", 6, _sfxVolume * 0.6f, 0.1f); break;
                case "burn":
                    PlayUnitsFamily("impact:burn", "burn", 7, _sfxVolume * 0.6f, 0.2f); break;
                case "explosion": case "explode":
                    PlayUnitsFamily("impact:explosion", "cannonexpl", 3, _sfxVolume * 0.85f, 0.15f); break;
                default:   // shortcut: no generic impact clip; unknown kinds use arrowimpact1..8
                    PlayUnitsFamily("impact:arrow", "arrowimpact", 8, _sfxVolume * 0.7f, 0.06f); break;
            }
        }

        /// <summary>Impact sound picked from the target type: ship, building, otherwise the arrow default.</summary>
        public void PlayImpact(UnitType type)
        {
            if (!_ready) return;
            if (type != null && type.Water) { PlayUnitsClip("impact:ship", "cannonballhitship", _sfxVolume * 0.8f, 0.12f); return; }
            if (type != null && type.IsBuilding) { PlayUnitsFamily("impact:cannon", "cannonballhitbuilding", 2, _sfxVolume * 0.8f, 0.12f); return; }
            PlayImpact((string?)null);
        }

        public void PlayExplosion() => PlayImpact("explosion");

        /// <summary>Death sound from the units clips: infantry, cavalry, artillery, building or ship. Throttled per family.</summary>
        public void PlayDeath(UnitType? type = null)
        {
            if (!_ready) return;
            if (type != null)
            {
                if (type.IsBuilding) { PlayUnitsFamily("death:building", "deathbuilding", 2, _sfxVolume, 0.2f); return; }
                if (type.Water) { PlayUnitsClip("death:ship", "deathship", _sfxVolume, 0.2f); return; }
                if (type.IsGun) { PlayUnitsFamily("death:art", "deathart", 2, _sfxVolume, 0.15f); return; }
                if (IsCavalry(type)) { PlayUnitsFamily("death:cav", "deathcav", 6, _sfxVolume, 0.12f); return; }
            }
            PlayUnitsFamily("death:inf", "deathinf", 6, _sfxVolume, 0.12f);
        }

        /// <summary>
        /// Work-in-progress hammer (workconstruct1..12) or the finished building's interface clip (bld + last 3 sid
        /// characters, + tur for turcen/algcen/turtem/algtem), e.g. engcen -> bldcen; falls back to construct.
        /// </summary>
        public void PlayConstruction(bool completed, string? buildingSid = null)
        {
            if (!_ready) return;
            if (!completed)
            {
                if (!Throttle("build", BuildInterval)) return;
                if (Choose("units", "workconstruct", 12) is SoundClip hammer) PlayClip(hammer, SfxScale(SfxVolume));
                return;
            }
            if (!Throttle("built", 0.15f)) return;
            SoundClip? clip = string.IsNullOrEmpty(buildingSid) ? null : Clip("interface", BuildingSound(buildingSid!));
            clip ??= Clip("interface", "construct");
            if (clip != null) PlayClip(clip, _uiVolume);
        }

        /// <summary>Interface click/hover/cancel by clip name (default btnclick).</summary>
        public void PlayUi(string name = "btnclick")
        {
            if (!_ready) return;
            PlayInterface("ui", name, UiInterval, _uiVolume);
        }

        // Existing per-family levels (musket 0.55, cannon 0.7, ship 0.65) were absolute; scale them with the SFX knob and keep the old mix when it is unset.
        private float SfxScale(float defaultScale) => _sfxVolume * (defaultScale / SfxVolume);

        private static bool IsCavalry(UnitType type) =>
            type.Usage == UnitType.UsageFastHorse || type.Usage == UnitType.UsageHardHorse || type.Usage == UnitType.UsageHorseShooter;

        private static bool IsMusic(SoundClip clip) =>
            clip.File != null && clip.VolumeGroup.Equals("svgMusic", StringComparison.OrdinalIgnoreCase);

        private static float ReadVolume(string name, float fallback)
        {
            var text = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            if (float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && !float.IsNaN(v) && !float.IsInfinity(v))
                return Mathf.Clamp01(v);
            Debug.LogWarning($"[Hussars] audio: {name}='{text}' is not a number, using {fallback.ToString("0.##", CultureInfo.InvariantCulture)}");
            return fallback;
        }

        private static string BuildingSound(string sid)
        {
            sid = sid.ToLowerInvariant();
            if (sid.Length < 3) return "construct";
            var name = "bld" + sid.Substring(sid.Length - 3);
            if (sid == "turcen" || sid == "algcen" || sid == "turtem" || sid == "algtem") name += "tur";
            return name;
        }

        private bool Throttle(string key, float interval)
        {
            var now = Time.unscaledTime;
            if (_nextPlay.TryGetValue(key, out var next) && now < next) return false;
            _nextPlay[key] = now + interval;
            return true;
        }

        private SoundClip? Clip(string library, string name)
        {
            if (_ready && _libraries.TryGetValue(library, out var lib) && lib.TryGet(name, out var clip) && clip.File != null) return clip;
            WarnOnce("missing " + library + "/" + name);
            return null;
        }

        private SoundClip? Choose(string library, string prefix, int count)
        {
            if (!_ready || count <= 0 || !_libraries.TryGetValue(library, out var lib)) return null;
            var start = _rng.Next(count);
            for (var i = 0; i < count; i++)
                if (lib.TryGet(prefix + (1 + (start + i) % count), out var clip) && clip.File != null) return clip;
            WarnOnce($"missing {library}/{prefix}1..{count}");
            return null;
        }

        private void PlayInterface(string key, string name, float interval, float volumeScale)
        {
            if (!Throttle(key, interval)) return;
            if (Clip("interface", name) is SoundClip clip) PlayClip(clip, volumeScale);
        }

        private void PlayInterfaceFamily(string key, string prefix, int count, float interval, float volumeScale)
        {
            if (!Throttle(key, interval)) return;
            if (Choose("interface", prefix, count) is SoundClip clip) PlayClip(clip, volumeScale);
        }

        private void PlayShotFamily(string key, string prefix, int count, float volume, float interval)
        {
            if (!Throttle("shot:" + key, interval)) return;
            if (Choose("units", prefix, count) is SoundClip clip) PlayClip(clip, volume);
        }

        private void PlayUnitsFamily(string key, string prefix, int count, float volume, float interval)
        {
            if (!Throttle(key, interval)) return;
            if (Choose("units", prefix, count) is SoundClip clip) PlayClip(clip, volume);
        }

        private void PlayUnitsClip(string key, string name, float volume, float interval)
        {
            if (!Throttle(key, interval)) return;
            if (Clip("units", name) is SoundClip clip) PlayClip(clip, volume);
        }

        private void PlaySfx(AudioClip audio, float volume)
        {
            if (!_ready || audio == null) return;
            _sfx.PlayOneShot(audio, Mathf.Clamp01(volume));
        }

        private void PlayClip(SoundClip clip, float volumeScale)
        {
            if (!_ready || clip.File == null) return;
            if (_clips.TryGetValue(clip.File, out var audio)) { PlaySfx(audio, clip.Volume * volumeScale); return; }
            if (_loading.Add(clip.File)) StartCoroutine(LoadClip(clip, ClipUse.Sfx, volumeScale));   // one pending play per clip
        }

        private void StartMusic(AudioClip audio, SoundClip clip)
        {
            _music.clip = audio;
            _music.loop = true;
            _music.volume = Mathf.Clamp01(clip.Volume * _musicVolume);
            _music.Play();
            Debug.Log($"[Hussars] audio: music {clip.Name}");
        }

        private void OnAmbientLoaded(int slot, SoundClip clip, AudioClip audio)
        {
            if (_ambientWanted[slot] == clip.Name) StartAmbient(slot, audio, clip);
        }

        private IEnumerator LoadClip(SoundClip clip, ClipUse use, float volumeScale)
        {
            var file = clip.File!;
            UnityWebRequest request;
            try
            {
                request = UnityWebRequestMultimedia.GetAudioClip(new Uri(Path.GetFullPath(file)).AbsoluteUri, AudioType.OGGVORBIS);
            }
            catch (Exception e)
            {
                _loading.Remove(file);
                WarnOnce("cannot open " + clip.Name + ": " + e.Message);
                yield break;
            }
            yield return request.SendWebRequest();
            var ok = request.result == UnityWebRequest.Result.Success;
            var error = ok ? null : request.error;
            AudioClip? audio = null;
            if (ok)
            {
                try { audio = DownloadHandlerAudioClip.GetContent(request); }
                catch (Exception e) { error = e.Message; }
            }
            request.Dispose();
            _loading.Remove(file);
            if (audio == null)
            {
                WarnOnce("cannot decode " + file + ": " + (error ?? "no audio clip"));
                yield break;
            }
            audio.name = clip.Name;
            _clips[file] = audio;
            if (!_loggedClip)
            {
                _loggedClip = true;
                Debug.Log($"[Hussars] audio: decoded {clip.Name} ({file})");
            }
            switch (use)
            {
                case ClipUse.Music:
                    if (_musicOn && _musicWanted == clip.Name) StartMusic(audio, clip);
                    break;
                case ClipUse.AmbientA:
                    OnAmbientLoaded(0, clip, audio);
                    break;
                case ClipUse.AmbientB:
                    OnAmbientLoaded(1, clip, audio);
                    break;
                default:
                    PlaySfx(audio, clip.Volume * volumeScale);
                    break;
            }
        }

        private void WarnOnce(string message)
        {
            if (_warned.Add(message)) Debug.LogWarning("[Hussars] audio: " + message);
        }

        private void OnDestroy()
        {
            if (_sfx != null) _sfx.Stop();
            if (_music != null) _music.Stop();
            foreach (var source in _ambient) if (source != null) source.Stop();
            if (_audioRoot != null) Destroy(_audioRoot);
            foreach (var clip in _clips.Values) if (clip != null) Destroy(clip);
            _clips.Clear();
        }
    }
}
