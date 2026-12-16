#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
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
        public const float SfxVolume = 0.55f, UiVolume = 0.5f, MusicVolume = 0.55f, AckVolume = 0.55f;
        private const float MusketInterval = 0.055f, CannonInterval = 0.12f, AckInterval = 0.12f, UiInterval = 0.04f, BuildInterval = 0.12f;

        private readonly Dictionary<string, SoundLibrary> _libraries = new Dictionary<string, SoundLibrary>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _loading = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _nextPlay = new Dictionary<string, float>();
        private readonly HashSet<string> _warned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly System.Random _rng = new System.Random();
        private AudioSource _sfx = null!;
        private AudioSource _music = null!;
        private bool _initialized;
        private bool _ready;
        private bool _musicOn;
        private bool _loggedClip;
        private string? _musicWanted;

        /// <summary>True when the index and an AudioListener are present and sounds can play.</summary>
        public bool Ready => _ready;
        public bool MusicPlaying => _music != null && _music.isPlaying;
        public int ClipCount { get; private set; }

        /// <summary>Call once after the camera (with its AudioListener) exists. Reads the index and creates two 2D sources.</summary>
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
            var parent = root != null ? root : transform;
            var go = new GameObject("Skirmish audio");
            go.transform.SetParent(parent, false);
            _sfx = go.AddComponent<AudioSource>();
            _sfx.playOnAwake = false;
            _sfx.spatialBlend = 0f;   // flat isometric mix, as the original's sound grid
            _music = go.AddComponent<AudioSource>();
            _music.playOnAwake = false;
            _music.loop = true;
            _music.spatialBlend = 0f;
            _ready = true;
            Debug.Log($"[Hussars] audio: {string.Join(", ", _libraries.Keys)} ({ClipCount} clips)");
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
                if (!_music.isPlaying) { _music.volume = clip.Volume * MusicVolume; _music.Play(); }
                return;
            }
            if (_clips.TryGetValue(clip.File!, out var audio)) { StartMusic(audio, clip); return; }
            if (_loading.Add(clip.File!)) StartCoroutine(LoadClip(clip, true, 1f));
        }

        public void StopMusic()
        {
            _musicOn = false;
            if (_music != null) _music.Stop();
        }

        /// <summary>
        /// Selection / order acknowledgement from the interface library: selectpeasant1..6, selectship, drummer,
        /// bagpiper or officer1/2. Buildings are silent. shortcut: the index has no per-unit voice lines, so other
        /// land units share selectpeasant.
        /// </summary>
        public void PlayAck(UnitType? type)
        {
            if (!_ready) return;
            if (type == null) { PlayInterfaceFamily("ack", "selectpeasant", 6, AckInterval, AckVolume); return; }
            if (type.IsBuilding) return;
            if (type.Water) { PlayInterface("ack", "selectship", AckInterval, AckVolume); return; }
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
            if (sid == "bagpiper") { PlayInterface("ack", "bagpiper", AckInterval, AckVolume); return; }
            if (sid.StartsWith("drummer", StringComparison.Ordinal)) { PlayInterface("ack", "drummer", AckInterval, AckVolume); return; }
            if (sid.StartsWith("officer", StringComparison.Ordinal))
            {
                PlayInterface("ack", _rng.Next(2) == 0 ? "officer1" : "officer2", AckInterval, AckVolume);
                return;
            }
            PlayInterfaceFamily("ack", "selectpeasant", 6, AckInterval, AckVolume);
        }

        /// <summary>Gunfire: random musket1..15 or shotcannon1..4 from the units library, throttled per kind.</summary>
        public void PlayShot(bool cannon)
        {
            if (!_ready) return;
            if (cannon) PlayShotFamily("cannon", "shotcannon", 4, 0.7f, CannonInterval);
            else PlayShotFamily("musket", "musket", 15, SfxVolume, MusketInterval);
        }

        /// <summary>Shot sound for a unit type (and optionally the weapon that hit): musket, arrow, cannon, howitzer, mortar, multicannon or ship gun.</summary>
        public void PlayWeapon(UnitType type, WeaponType? weapon = null)
        {
            if (!_ready || type == null) return;
            if (type.IsBuilding)
            {
                if (type.Weapons.Count > 0) PlayShotFamily("cannon", "shotcannon", 4, 0.7f, CannonInterval);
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
                if (sid.Contains("howitzer")) PlayShotFamily("howitzer", "shothowitzer", 4, 0.7f, CannonInterval);
                else if (sid.Contains("mortar")) PlayShotFamily("mortar", "shotmortar", 4, 0.7f, CannonInterval);
                else if (sid.Contains("multicannon")) PlayShotFamily("multicannon", "shotmulticannon", 4, 0.7f, CannonInterval);
                else if (type.Water) PlayShotFamily("ship", "shotship", 4, 0.65f, CannonInterval);
                else PlayShotFamily("cannon", "shotcannon", 4, 0.7f, CannonInterval);
            }
            else if (kind == UnitType.KindArrow || (kind == 0 && type.IsArcher)) PlayShotFamily("arrow", "arrow", 7, SfxVolume, 0.07f);
            else if (kind == UnitType.KindFireArrow) PlayShotFamily("firearrow", "firearrow", 8, SfxVolume, 0.07f);
            else if (kind == UnitType.KindBullet) PlayShotFamily("musket", "musket", 15, SfxVolume, MusketInterval);
            // melee kinds (pike, sword) have no gunfire sound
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
                if (Choose("units", "workconstruct", 12) is SoundClip hammer) PlayClip(hammer, SfxVolume);
                return;
            }
            if (!Throttle("built", 0.15f)) return;
            SoundClip? clip = string.IsNullOrEmpty(buildingSid) ? null : Clip("interface", BuildingSound(buildingSid!));
            clip ??= Clip("interface", "construct");
            if (clip != null) PlayClip(clip, UiVolume);
        }

        /// <summary>Interface click/hover/cancel by clip name (default btnclick).</summary>
        public void PlayUi(string name = "btnclick")
        {
            if (!_ready) return;
            PlayInterface("ui", name, UiInterval, UiVolume);
        }

        private static bool IsMusic(SoundClip clip) =>
            clip.File != null && clip.VolumeGroup.Equals("svgMusic", StringComparison.OrdinalIgnoreCase);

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

        private void PlayClip(SoundClip clip, float volumeScale)
        {
            if (!_ready || clip.File == null) return;
            if (_clips.TryGetValue(clip.File, out var audio)) { _sfx.PlayOneShot(audio, clip.Volume * volumeScale); return; }
            if (_loading.Add(clip.File)) StartCoroutine(LoadClip(clip, false, volumeScale));   // one pending play per clip
        }

        private void StartMusic(AudioClip audio, SoundClip clip)
        {
            _music.clip = audio;
            _music.loop = true;
            _music.volume = clip.Volume * MusicVolume;
            _music.Play();
            Debug.Log($"[Hussars] audio: music {clip.Name}");
        }

        private IEnumerator LoadClip(SoundClip clip, bool music, float volumeScale)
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
            if (music)
            {
                if (_musicOn && _musicWanted == clip.Name) StartMusic(audio, clip);
            }
            else if (_ready) _sfx.PlayOneShot(audio, clip.Volume * volumeScale);
        }

        private void WarnOnce(string message)
        {
            if (_warned.Add(message)) Debug.LogWarning("[Hussars] audio: " + message);
        }

        private void OnDestroy()
        {
            foreach (var clip in _clips.Values) if (clip != null) Destroy(clip);
            _clips.Clear();
        }
    }
}
