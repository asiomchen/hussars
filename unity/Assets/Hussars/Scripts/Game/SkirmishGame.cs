#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Hussars.Formats;
using Hussars.Game.Cameras;
using Hussars.Game.Models;
using Hussars.Game.Rendering;
using Hussars.Importer;
using Hussars.Sim;
using Hussars.Skirmish;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;

namespace Hussars.Game
{
    /// <summary>
    /// A skirmish in the Unity app (PLAN R1): runs a <see cref="SkirmishSession"/> with real time and draws what the simulation holds,
    /// one entity per unit, building and tree. Settings come from the environment: <c>HUSSARS_SKIRMISH</c> =
    /// <c>terrain:players:seed</c> (default <c>Land:2:1</c>); <c>HUSSARS_SKIRMISH_SPEED</c> game speed; <c>HUSSARS_SKIRMISH_OUT</c> a folder:
    /// the game plays at that speed, takes screenshots at the listed game minutes and quits.
    /// </summary>
    public sealed class SkirmishGame : MonoBehaviour
    {
        private sealed class Visual
        {
            public Unit Unit = null!;
            public Entity[] Entities = Array.Empty<Entity>();
            public GpuActor Actor = null!;
            public int LastKey = -1;
            public float RemoveAt;
            public float Scale = 1;
            public float BaseYaw;
            public float Yaw;   // what is drawn: eases towards the simulation's facing (see Smooth)
            public int Stage;
        }

        private sealed class Prototype
        {
            public GpuActor? Actor;
            public Entity[] Entities = Array.Empty<Entity>();
            public float Scale = 1, BaseYaw;
        }

        private const float CorpseSeconds = 6;
        // The mine pit floor lies ~1.55 mesh units below the plate (z -1.55..-0.5); lift the actor so the flat terrain does not hide it.
        private static readonly float MineLift = float.TryParse(Environment.GetEnvironmentVariable("HUSSARS_MINELIFT"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ml) ? ml : 1.6f;
        // gKeyColor table (docs/formats/materials.md): index 0 is red, so the human slot (colour = slot index) plays red.
        private static readonly float4[] PlayerColours =
        {
            new float4(206/255f, 8/255f, 7/255f, 1), new float4(31/255f, 101/255f, 203/255f, 1), new float4(58/255f, 255/255f, 160/255f, 1), new float4(146/255f, 61/255f, 216/255f, 1),
            new float4(255/255f, 106/255f, 6/255f, 1), new float4(36/255f, 180/255f, 18/255f, 1), new float4(164/255f, 255/255f, 255/255f, 1), new float4(255/255f, 80/255f, 140/255f, 1),
            new float4(255/255f, 235/255f, 0/255f, 1), new float4(0/255f, 153/255f, 167/255f, 1), new float4(140/255f, 190/255f, 80/255f, 1), new float4(140/255f, 100/255f, 80/255f, 1),
        };
        /// <summary>The player's lobby colour (docs/ui/lobby.md: 0..11) mapped into the renderer palette.</summary>
        private float4 ColourOf(int player)
        {
            var index = player >= 0 && player < _game.Colours.Length ? _game.Colours[player] : player;
            return PlayerColours[Math.Clamp(index, 0, PlayerColours.Length - 1)];
        }

        private GameInstall _install = null!;
        private SkirmishSession _game = null!;
        private ModelBuilder _builder = null!;
        private BuildingDecals? _decals;
        private EntityManager _em;
        private readonly Dictionary<string, Prototype> _prototypes = new Dictionary<string, Prototype>();
        private readonly Dictionary<Unit, Visual> _visuals = new Dictionary<Unit, Visual>();
        private readonly Dictionary<(int, int), List<Entity>> _scenery = new Dictionary<(int, int), List<Entity>>();
        private readonly Dictionary<ResourceNode, (Entity[] Entities, int Stage)> _fieldVisuals = new Dictionary<ResourceNode, (Entity[], int)>();
        private readonly HashSet<ResourceNode> _gone = new HashSet<ResourceNode>();
        private readonly HashSet<ResourceNode> _fieldsSeen = new HashSet<ResourceNode>();
        private readonly List<Unit> _drop = new List<Unit>();
        private RtsCameraController _rig = null!;
        private Hud _hud = null!;
        private SkirmishInput _input = null!;
        private SkirmishAudio _audio = null!;
        private UiIcons _icons = null!;
        private readonly UiIcons.Icon?[] _oreIcons = new UiIcons.Icon?[PlayerState.Count];
        private (int Resource, float X, float Y, float Z)[] _oreMarkers = Array.Empty<(int, float, float, float)>();
        private readonly Dictionary<Unit, int> _hitsSeen = new Dictionary<Unit, int>();
        private readonly HashSet<Unit> _deathsSeen = new HashSet<Unit>();
        private FogOfWar _fog = null!;
        private Minimap _minimap = null!;
        private float _fogNext;
        private string? _out;
        private float[] _shotsAtMinutes = { 1, 3, 6 };
        private int _shot;
        private int _frames;
        private string _status = "";
        private string _loadWarning = "";
        private float _loadWarningUntil;
        private float _autoSaveNext = 450;
        private bool _ready;
        private readonly HashSet<string> _missing = new HashSet<string>();

        private enum EndMode { None, Dialog, Statistics }
        private readonly EndGameScreen _endScreen = new EndGameScreen();
        private EndMode _endMode;
        private bool _endDialogShown;

        private string _loading = "Starting...";
        private float _progress = 0.02f;   // 0..1, drawn as the loading bar; the import and map generation are one blocking step, so the bar jumps after them

        private System.Collections.IEnumerator Start()
        {
            Application.runInBackground = true;
            Screen.SetResolution(1600, 900, FullScreenMode.Windowed);
            var cover = new GameObject("Loading camera").AddComponent<Camera>();   // something to draw the loading text on until the game camera exists
            cover.clearFlags = CameraClearFlags.SolidColor; cover.backgroundColor = new Color(0.08f, 0.06f, 0.05f);
            yield return null;
            _install = GameShell.Install() ?? throw new InvalidOperationException("Cossacks 3 install not found");
            var spec = (Environment.GetEnvironmentVariable("HUSSARS_SKIRMISH") ?? "Land:2:1").Split(':');
            var options = new SkirmishOptions
            {
                Terrain = spec.Length > 0 && spec[0].Length > 0 ? spec[0] : "Land",
                Players = spec.Length > 1 ? int.Parse(spec[1]) : 2,
                Seed = spec.Length > 2 ? int.Parse(spec[2]) : 1,
            };
            if (GameShell.Options != null) options = GameShell.Options;   // from the menu; the environment only serves scripted runs
            if (Environment.GetEnvironmentVariable("HUSSARS_NATION") is { Length: > 0 } nation)   // scripted runs: the human plays this nation sid (tur, pol, ...)
            {
                var slots = options.EffectiveSlots();
                slots[0].Nation = nation;
                options.Slots = slots;
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var resume = GameShell.Load;
            _loading = resume != null ? "Reading the game data and rebuilding the saved game..." : "Reading the game data and generating the map...";
            _progress = 0.1f;
            yield return null;
            var data = GameImporter.Import(_install);
            var same = true;
            _game = resume != null ? resume.Restore(_install, data, out same) : SkirmishSession.Create(_install, data, options);
            if (resume != null) Debug.Log($"[Hussars] saved game loaded: {resume.Ticks} ticks replayed, state {(same ? "matches" : "DIFFERS")}");
            if (!same)
            {
                Debug.LogWarning("[Hussars] the saved game replayed to a different state: it was saved by other simulation rules");
                _loadWarning = "The saved game was made with other simulation rules and may differ from what was saved.";
            }
            _autoSaveNext = (Mathf.FloorToInt(_game.World.Time / 450f) + 1) * 450f;
            if (float.TryParse(Environment.GetEnvironmentVariable("HUSSARS_SKIRMISH_SPEED"), out var speed)) _game.Speed = speed;
            _out = Environment.GetEnvironmentVariable("HUSSARS_SKIRMISH_OUT");
            if (!string.IsNullOrEmpty(_out)) Directory.CreateDirectory(_out!);
            var map = _game.Map.Terrain;
            Debug.Log($"[Hussars] skirmish {options.Terrain} {map.Width}x{map.Height}, {_game.Players} players, seed {options.Seed}: set up in {watch.Elapsed.TotalSeconds:0.0}s");

            _progress = 0.45f;
            _loading = "Building the terrain...";
            yield return null;
            MapLandscape.Build(map, _install, _game.Options.Winter ? "Winter" : "Summer");
            LandscapeDemo.BuildWater(map, _game.Map.WaterTiles);
            _builder = new ModelBuilder(ActorCatalog.Load(_install, new List<string>()));
            _em = Unity.Entities.World.DefaultGameObjectInjectionWorld.EntityManager;
            SetupCamera(map);
            _fog = gameObject.AddComponent<FogOfWar>();
            _fog.Init(map.Width, map.Height);
            _fog.AutoRefresh = false;   // the skirmish fills Sources from the human player's units each 0.1 s
            _minimap = _rig.gameObject.AddComponent<Minimap>();
            _minimap.Init(map.Width, map.Height);
            _minimap.enabled = false;   // on again when ready
            var pc = ColourOf(_game.Human);
            _minimap.FrameColor = new Color(pc.x, pc.y, pc.z, 1);
            _progress = 0.8f;
            _loading = "Placing trees and buildings...";
            yield return null;
            DrawScenery();
            SyncFields();
            _decals = new BuildingDecals(_install, map, _game.Options.Winter, _builder.Texture);
            _progress = 1f;
            _loading = "";
            Debug.Log($"[Hussars] skirmish drawn: {_scenery.Sum(s => s.Value.Count)} scenery entities");
            { var (hx, hz) = _game.Map.Starts[_game.Human]; Debug.Log("[Hussars] mines: " + _game.Map.Objects.Count(o => o.Type.StartsWith("mine", StringComparison.OrdinalIgnoreCase)) + " total, nearest to the start: " + string.Join(", ", _game.Map.Objects.Where(o => o.Type.StartsWith("mine", StringComparison.OrdinalIgnoreCase)).OrderBy(o => (o.X - hx) * (o.X - hx) + (o.Z - hz) * (o.Z - hz)).Take(6).Select(o => $"{o.Type}@{o.X - hx:0},{o.Z - hz:0}"))); }
            _hud.enabled = _input.enabled = _minimap.enabled = true;
            _ready = true;
            _audio.PlayMusic(_game.Nations[_game.Human]);
            _audio.SetAmbientForMap(_game.Map.WaterTiles.Any(w => w), _game.Options.Winter);
            if (_loadWarning.Length > 0) _loadWarningUntil = Time.realtimeSinceStartup + 8;
        }

        private void SetupCamera(MapTerrain map)
        {
            var go = new GameObject("RTS Camera", typeof(Camera), typeof(AudioListener)) { tag = "MainCamera" };
            var cam = go.GetComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.58f, 0.69f, 0.78f);
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = Math.Max(700, map.Width * 1.6f);
            _rig = go.AddComponent<RtsCameraController>();
            _rig.UseGameConfig = false;
            _rig.EdgePan = true; _rig.EdgePixels = 8;   // the original scrolls at the screen edge from the start: 8 px strips (cameracontrol.inc cMargin, docs/ui/input.md)
            _rig.Settings.MinDistance = 15;
            _rig.Settings.MaxDistance = Math.Max(280, map.Width * 0.8f);
            _rig.Settings.MinX = -map.Width * 0.5f; _rig.Settings.MaxX = map.Width * 0.5f;
            _rig.Settings.MinZ = -map.Height * 0.5f; _rig.Settings.MaxZ = map.Height * 0.5f;
            var (sx, sz) = _game.Map.Starts[_shot == 0 ? _game.Human : Math.Min(1, _game.Players - 1)];
            _rig.StartFocus = new Vector2(sx, sz);
            if (Environment.GetEnvironmentVariable("HUSSARS_FOCUSMINE") != null)   // debug: start the camera over the nearest ore deposit
            {
                var mine = _game.Map.Objects.Where(o => o.Type.StartsWith("mine", StringComparison.OrdinalIgnoreCase)).OrderBy(o => (o.X - sx) * (o.X - sx) + (o.Z - sz) * (o.Z - sz)).First();
                _rig.StartFocus = new Vector2(mine.X, mine.Z);
            }
            _rig.StartDistance = Environment.GetEnvironmentVariable("HUSSARS_FOCUSMINE") != null ? 20 : 37;   // matches the original frame: hall tower plus plate 35% of frame height, plate 23% of its width (docs/rendering-comparison-2026-12-15.md)
            _rig.Init();
            GameLook.AddSun();
            GameLook.AddPostProcessing(cam, false);
            _hud = go.AddComponent<Hud>();
            _input = go.AddComponent<SkirmishInput>();
            _icons = UiIcons.Load(_install);
            InitOreMarkers();
            _input.Init(_game, cam, _icons, _install);
            _input.Notify = text => { _hud.Log(text); Debug.Log("[Hussars] panel: " + text); };
            _audio = gameObject.AddComponent<SkirmishAudio>();
            _audio.Init(_install, transform);
            _input.Audio = _audio;
            _hud.ResourceIcon = t => _icons.Resource(t, out var ic) ? ic : (UiIcons.Icon?)null;
            _hud.MenuClicked = ToggleMenu;
            _hud.enabled = _input.enabled = false;   // off while loading, so the loading screen is not drawn over the HUD
        }

        private void InitOreMarkers()
        {
            for (var r = PlayerState.Gold; r <= PlayerState.Coal; r++)
                if (_icons.TryGet("hud.res." + r, out var icon) || _icons.Resource(r, out icon)) _oreIcons[r] = icon;
            var list = new List<(int Resource, float X, float Y, float Z)>();
            var terrain = _game.Map.Terrain;
            foreach (var o in _game.Map.Objects)
            {
                var t = o.Type.ToLowerInvariant();
                if (t.EndsWith("s", StringComparison.Ordinal)) t = t.Substring(0, t.Length - 1);
                var resource = t == "minegold" ? PlayerState.Gold : t == "mineiron" ? PlayerState.Iron : t == "minecoal" ? PlayerState.Coal : 0;
                if (resource != 0) list.Add((resource, o.X, terrain.HeightAt(o.X, o.Z), o.Z));
            }
            _oreMarkers = list.ToArray();
        }

        // ---- what to draw ----

        private Prototype PrototypeFor(string sid, bool building, int stage = 0)
        {
            var key = stage > 0 ? sid + "#" + stage : sid;
            if (_prototypes.TryGetValue(key, out var p)) return p;
            p = new Prototype();
            _prototypes[key] = p;
            var actor = _builder.BuildGpu(sid, null, stage);
            if (actor == null) { if (_missing.Add(sid)) Debug.LogWarning($"[Hussars] no model for {sid}"); return p; }
            p.Actor = actor;
            (p.Scale, p.BaseYaw) = ScaleAndYaw(sid, building);
            p.Entities = new[] { actor }.Concat(actor.Attached).Select(a => UnitInstancing.CreatePrototype(_em, a)).ToArray();
            return p;
        }

        private Dictionary<string, string>? _propPaths;

        /// <summary>Default scale and roll angle from the object's .prop (DefaultScale.X, DefaultRollAngle); units and trees keep 1 and 0 when it has none.</summary>
        private (float Scale, float Yaw) ScaleAndYaw(string sid, bool building, bool rolled = false)
        {
            if (_propPaths == null)
            {
                _propPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var root = Path.Combine(_install.DataDir, "objects");
                if (Directory.Exists(root))
                    foreach (var file in Directory.EnumerateFiles(root, "*.prop", SearchOption.AllDirectories))
                        _propPaths.TryAdd(Path.GetFileNameWithoutExtension(file), file);
            }
            if (!_propPaths.TryGetValue(sid, out var path)) return (building ? 0.5f : 1f, 0f);
            var text = File.ReadAllText(path);
            float Read(string pattern, float fallback) =>
                float.TryParse(Regex.Match(text, pattern).Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
            // props write either DefaultScale.X = 0.5 or DefaultScale : struct.begin { X = 0.036 ... } (objects/env/field.prop)
            float? ScaleIn(string t)
            {
                var m = Regex.Match(t, @"DefaultScale\s*\.X\s*=\s*(-?[\d.]+)");
                if (!m.Success) m = Regex.Match(t, @"DefaultScale\s*:\s*struct\.begin\s*\{?[^}]*?\bX\s*=\s*(-?[\d.]+)");
                return m.Success && float.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : (float?)null;
            }
            // a prop without its own scale takes the base file named in its first line (refunit.prop 0.5 for most units, refbuilding.prop 0.375, refenv.prop 0.5)
            var baseName = Regex.Match(text, @"^\s*\{refurl=\.\\data\\objects\\ref\\(\w+)\.prop\}").Groups[1].Value;
            var inherited = baseName.Length > 0 && _propPaths.TryGetValue(baseName, out var basePath) ? ScaleIn(File.ReadAllText(basePath)) : null;
            var scale = ScaleIn(text) ?? inherited ?? (building ? 0.5f : 1f);
            // The roll is counter-clockwise in the engine's Z-up frame; the (x, y, z) -> (x, z, y) mirror into Unity reverses rotations, so the yaw is its negative
            // (checked on the exit points: with +roll the Poland hall's tower lands beside the exit, with -roll behind it, as in the original).
            return (scale, building || rolled ? 90 - Read(@"DefaultRollAngle\s*=\s*(-?[\d.]+)", 0) : 0);
        }

        private Entity[] Spawn(Prototype p, float3 position, float yawDegrees, float scale, float4 colour, float phase)
        {
            var list = new List<Entity>();
            for (var i = 0; i < p.Entities.Length; i++)
            {
                var mesh = i == 0 ? p.Actor! : p.Actor!.Attached[i - 1];
                var e = _em.Instantiate(p.Entities[i]);
                _em.SetComponentData(e, new LocalToWorld { Value = float4x4.TRS(position, quaternion.RotateY(math.radians(yawDegrees)), scale) });
                _em.SetComponentData(e, new AnimParams { Value = UnitInstancing.Anim(mesh, "idle", phase) });
                colour.w = mesh.Material.GetColor("_PlayerColor").a;
                _em.SetComponentData(e, new PlayerColorParam { Value = colour });
                list.Add(e);
            }
            return list.ToArray();
        }

        /// <summary>Trees, rocks and mines the generator placed. Units on the map's list are the session's, not drawn here.</summary>
        private void DrawScenery()
        {
            var map = _game.Map.Terrain;
            var rng = new Unity.Mathematics.Random(42);
            foreach (var group in _game.Map.Objects.Where(o => o.Category == "env" || o.Category == "buildings").GroupBy(o => o.Type))
            {
                var p = PrototypeFor(group.Key, group.First().Category == "buildings");
                if (p.Actor == null) continue;
                foreach (var item in group)
                {
                    var rotation = math.normalizesafe(new quaternion(0, item.RotationY, 0, item.RotationW));
                    var scale = math.max(0.01f, item.ScaleX);
                    var colour = item.Category == "env" ? new float4(1, 1, 1, 1) : ColourOf(OwnerPlayer(item.Owner));
                    // The ore mesh is a plate with a pit: the rock pile lies up to ~1.55 mesh units below the plate, which our flat terrain hides. Lift it so the pit shows above the ground.
                    var lift = group.Key.StartsWith("mine", StringComparison.OrdinalIgnoreCase) ? MineLift * scale : 0f;
                    var entities = new List<Entity>();
                    for (var i = 0; i < p.Entities.Length; i++)
                    {
                        var mesh = i == 0 ? p.Actor : p.Actor.Attached[i - 1];
                        var e = _em.Instantiate(p.Entities[i]);
                        _em.SetComponentData(e, new LocalToWorld { Value = float4x4.TRS(new float3(item.X, item.Y + lift, item.Z), rotation, scale) });
                        _em.SetComponentData(e, new AnimParams { Value = UnitInstancing.Anim(mesh, "idle", rng.NextFloat(0, mesh.FrameCount)) });
                        colour.w = mesh.Material.GetColor("_PlayerColor").a;
                        _em.SetComponentData(e, new PlayerColorParam { Value = colour });
                        entities.Add(e);
                    }
                    var key = Key(item.X, item.Z);
                    if (!_scenery.TryGetValue(key, out var list)) _scenery[key] = list = new List<Entity>();
                    list.AddRange(entities);
                }
            }
            foreach (var p in _prototypes.Values) foreach (var e in p.Entities) _em.DestroyEntity(e);
            foreach (var key in _prototypes.Keys.ToList()) _prototypes.Remove(key);
        }

        private int OwnerPlayer(string owner)
        {
            if (owner != null && owner.StartsWith("player", StringComparison.Ordinal) && int.TryParse(owner.Substring(6), out var p) && p >= 0 && p < _game.Players) return p;
            return _game.Human;
        }

        private static (int, int) Key(float x, float z) => ((int)Math.Round(x * 50), (int)Math.Round(z * 50));

        // ---- each frame ----

        private void Update()
        {
            if (!_ready) return;
            _game.AdvanceRealtime(Time.deltaTime);
            PlayCombatSounds();
            UpdateFog();
            SyncVisuals();
            SyncFields();
            _decals?.Draw(_game.World.Units, sid => ScaleAndYaw(sid, true));
            HideGoneResources();
            Auto();
            if (_endMode != EndMode.None)
            {
                if (_endMode == EndMode.Dialog)
                {
                    if (Input.GetKeyDown(KeyCode.Escape)) ShowEndStatistics();
                    else if (Input.GetKeyDown(KeyCode.Backspace)) EndEndOverlay();
                }
                else if (Input.GetKeyDown(KeyCode.Escape)) EndEndOverlay();
            }
            else
            {
                if (!_menu && _game.State != SkirmishState.Playing && !_endDialogShown) { _endDialogShown = true; ShowEndDialog(); }
                else if (Input.GetKeyDown(KeyCode.F10) || (Input.GetKeyDown(KeyCode.Escape) && (_menu || (!_wasPlacing && !_wasMode)))) ToggleMenu();
            }
            if (!_menu && _game.State == SkirmishState.Playing && Input.GetKeyDown(KeyCode.F5)) QuickSave("quicksave");
            UpdateAutoSave();
            UpdateGhost();
            UpdateHud();
            UpdateMinimapData();
            Capture();
        }

        /// <summary>
        /// Human player's fog sources: living, built objects within sight radius floor(20 + 4 * vision) (engine _unit_GetVision).
        /// shortcut: sources are refreshed every 0.1 s and FogOfWar commits one refresh behind; the engine scans up to
        /// 1000 objects per update and runs a 3-phase (seed/X/Y) sweep (~3 frames) with one-cycle commit lag.
        /// </summary>
        private void UpdateFog()
        {
            if (_fog == null || Time.realtimeSinceStartup < _fogNext) return;
            _fog.Sources.Clear();
            var terrain = _game.Map.Terrain;
            foreach (var u in _game.World.Units)
            {
                if (u.Dead || u.Player != _game.Human || (u.Type.IsBuilding && !u.Built)) continue;
                _fog.Sources.Add((new Vector3(u.X, terrain.HeightAt(u.X, u.Z), u.Z), u.Type.VisionRadius));
            }
            _fog.Refresh();
            _fogNext = Time.realtimeSinceStartup + 0.1f;
        }

        /// <summary>
        /// Minimap dots: the player's own units plus enemies whose tile has committed fog visibility strength &gt; 0,
        /// in player colours. Script minimap primitives only gate on GetGameObjectVisibleByHandle; the engine FOW link
        /// to minimap dots is not traced, so this visible-only rule is the port's choice.
        /// </summary>
        private void UpdateMinimapData()
        {
            if (_minimap == null) return;
            _minimap.Units.Clear();
            _minimap.UnitColours.Clear();
            foreach (var u in _game.World.Units)
            {
                if (u.Dead || u.Inside != null) continue;
                if (!_game.World.AreAllies(u.Player, _game.Human) && _fog != null && !_fog.IsVisibleAt(u.X, u.Z)) continue;
                _minimap.Units.Add(new Vector3(u.X, 0, u.Z));
                var pc = ColourOf(u.Player);
                _minimap.UnitColours.Add(new Color(pc.x, pc.y, pc.z, 1));
            }
        }

        private void SyncVisuals()
        {
            var map = _game.Map.Terrain;
            foreach (var u in _game.World.Units)
            {
                // passengers inside a ferry or mine are off the map; hide them until they come out
                if (u.Inside != null)
                {
                    if (_visuals.TryGetValue(u, out var insideVisual))
                    {
                        foreach (var e in insideVisual.Entities) _em.DestroyEntity(e);
                        _visuals.Remove(u);
                    }
                    continue;
                }
                // enemies under fog are not drawn (and come back when sight reaches them again)
                if (!_game.World.AreAllies(u.Player, _game.Human) && _fog != null && !_fog.IsVisibleAt(u.X, u.Z))
                {
                    if (_visuals.TryGetValue(u, out var hiddenVisual))
                    {
                        foreach (var e in hiddenVisual.Entities) _em.DestroyEntity(e);
                        _visuals.Remove(u);
                    }
                    continue;
                }
                var stage = u.Type.IsBuilding && !u.Built ? 1 + Math.Min(3, (int)(u.BuildProgress * 4)) : 0;   // docs/formats/buildings.md: mesh n = 1 + floor(progress * 4)
                if (_visuals.TryGetValue(u, out var old) && old.Entities.Length > 0 && old.Stage != stage && !u.Dead)
                {
                    foreach (var e in old.Entities) _em.DestroyEntity(e);
                    _visuals.Remove(u);
                }
                if (!_visuals.TryGetValue(u, out var v))
                {
                    if (u.Dead) continue;
                    var p = PrototypeFor(u.Type.Sid, u.Type.IsBuilding, stage);
                    if (p.Actor == null && stage > 0) { p = PrototypeFor(u.Type.Sid, u.Type.IsBuilding); stage = 0; }
                    if (p.Actor == null) { _visuals[u] = new Visual { Unit = u, RemoveAt = float.MaxValue }; continue; }
                    var colour = ColourOf(u.Player);
                    v = new Visual { Unit = u, Actor = p.Actor, Scale = p.Scale, BaseYaw = p.BaseYaw, Stage = stage };
                    v.Yaw = Yaw(v);
                    v.Entities = Spawn(p, Position(map, u), v.Yaw, v.Scale, colour, UnityEngine.Random.value * p.Actor.FrameCount);
                    _visuals[u] = v;
                }
                if (v.Entities.Length == 0) continue;
                if (u.Dead && v.RemoveAt == 0) v.RemoveAt = Time.time + CorpseSeconds;
                var activity = u.Activity;
                var key = (int)activity * 8 + (activity == UnitActivity.Work ? (u.BuildSite != null || u.RepairSite != null ? 7 : u.GatheringType) : 0);
                Smooth(v);
                for (var i = 0; i < v.Entities.Length; i++)
                {
                    var mesh = i == 0 ? v.Actor : v.Actor.Attached[i - 1];
                    _em.SetComponentData(v.Entities[i], new LocalToWorld { Value = float4x4.TRS(Position(map, u), quaternion.RotateY(math.radians(v.Yaw)), v.Scale) });
                    if (key != v.LastKey) _em.SetComponentData(v.Entities[i], new AnimParams { Value = UnitInstancing.Anim(mesh, ClipFor(mesh, u, activity), UnityEngine.Random.value * mesh.FrameCount) });
                }
                v.LastKey = key;
            }
            _drop.Clear();
            foreach (var kv in _visuals) if (kv.Value.RemoveAt > 0 && Time.time >= kv.Value.RemoveAt) _drop.Add(kv.Key);
            foreach (var u in _drop)
            {
                foreach (var e in _visuals[u].Entities) _em.DestroyEntity(e);
                _visuals.Remove(u);
            }
        }

        private static Vector3 Position(MapTerrain map, Unit u) => new Vector3(u.X, map.HeightAt(u.X, u.Z), u.Z);

        /// <summary>Models face -z at rest; the simulation's facing is counter-clockwise from +x.</summary>
        private static float Yaw(Visual v) => v.Unit.Type.IsBuilding ? v.BaseYaw : 270 - v.Unit.Facing * Mathf.Rad2Deg;   // the models face -z at rest (peasants walked backwards with 90)

        /// <summary>
        /// The simulation walks a flow field of half-tile cells, so a walker's facing flips between straight and diagonal every few ticks
        /// (peasants wobbled as they walked). The drawn yaw eases towards it (about 0.2 s), which averages the flips out.
        /// shortcut: a visual fix; the simulation's own steering stays as it is until the pathing gets smoothed track points.
        /// </summary>
        private static void Smooth(Visual v) =>
            v.Yaw = v.Unit.Type.IsBuilding ? v.BaseYaw : Mathf.LerpAngle(v.Yaw, Yaw(v), 1 - Mathf.Exp(-5f * Time.deltaTime));

        private static string ClipFor(GpuActor mesh, Unit u, UnitActivity activity)
        {
            var want = activity switch
            {
                UnitActivity.Walk => "walk",
                UnitActivity.Attack => "attack",
                UnitActivity.Work => u.BuildSite != null || u.RepairSite != null ? "construct"
                    : u.GatheringType switch { PlayerState.Food => "workfood", PlayerState.Stone => "workstone", _ => "workwood" },
                UnitActivity.Dead => "death",
                _ => "idle",
            };
            if (mesh.Clips.ContainsKey(want)) return want;
            if (activity == UnitActivity.Attack) { foreach (var name in new[] { "attack0", "attack1", "attack2" }) if (mesh.Clips.ContainsKey(name)) return name; }
            if (activity == UnitActivity.Work) { foreach (var name in new[] { "work", "workwood", "work1", "construct" }) if (name != want && mesh.Clips.ContainsKey(name)) return name; }
            return "idle";
        }

        private string? _ghostKey;
        private Entity[] _ghost = Array.Empty<Entity>();
        private readonly Dictionary<string, Prototype> _ghostPrototypes = new Dictionary<string, Prototype>();

        /// <summary>
        /// The placement ghost is the building itself, translucent with its alpha pulsing: grey when it can be placed, red when not
        /// (docs/behavior/buildings.md "Placement call chain" step 4: the original's blink modes, unit.script _unit_DoConstructionBlinkGameObject).
        /// </summary>
        private Prototype GhostPrototype(string sid, bool valid)
        {
            var key = sid + (valid ? "+" : "-");
            if (_ghostPrototypes.TryGetValue(key, out var ghost)) return ghost;
            var basis = PrototypeFor(sid, true);
            ghost = new Prototype { Scale = basis.Scale, BaseYaw = basis.BaseYaw };
            if (basis.Actor != null)
            {
                // can build: alpha 0.35..0.5, no emission; cannot build: red (0.9, 0.2, 0.1), alpha 0.45..0.5, emission; one pulse per 0.525 * 1.25 s
                var material = new Material(basis.Actor.Material) { name = sid + (valid ? " ghost" : " ghost (blocked)") };
                material.EnableKeyword("_GHOST");
                material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0);
                material.SetFloat("_AlphaToMask", 0);   // blended, not coverage
                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                material.SetShaderPassEnabled("ShadowCaster", false);
                material.SetColor("_GhostMul", valid ? new Color(0.8f, 0.8f, 0.8f) : new Color(0.9f, 0.25f, 0.15f));
                material.SetColor("_GhostEmit", valid ? Color.black : new Color(0.35f, 0.05f, 0.02f));
                material.SetVector("_GhostAlpha", valid ? new Vector4(0.35f, 0.5f, 0.656f, 0) : new Vector4(0.45f, 0.5f, 0.656f, 0));
                ghost.Actor = new GpuActor { Sid = sid, Mesh = basis.Actor.Mesh, Material = material, FrameCount = basis.Actor.FrameCount, Clips = basis.Actor.Clips };
                ghost.Entities = new[] { UnitInstancing.CreatePrototype(_em, ghost.Actor) };
            }
            _ghostPrototypes[key] = ghost;
            return ghost;
        }

        /// <summary>The building about to be placed follows the snapped (or, when nothing fits, the raw) cursor.</summary>
        private void UpdateGhost()
        {
            var placing = _input.Placing != null && _input.GhostOnMap ? _input.Placing : null;
            var key = placing == null ? null : placing.Sid + (_input.GhostValid ? "+" : "-");
            if (key != _ghostKey)
            {
                foreach (var e in _ghost) _em.DestroyEntity(e);
                _ghost = Array.Empty<Entity>();
                _ghostKey = key;
                if (placing != null)
                {
                    var p = GhostPrototype(placing.Sid, _input.GhostValid);
                    if (p.Actor != null) _ghost = Spawn(p, float3.zero, p.BaseYaw, p.Scale, ColourOf(_game.Human), 0);
                }
            }
            if (placing == null || _ghost.Length == 0) return;
            var proto = GhostPrototype(placing.Sid, _input.GhostValid);
            var at = _input.GhostAt;
            var pos = new Vector3(at.x, _game.Map.Terrain.HeightAt(at.x, at.y), at.y);
            foreach (var e in _ghost) _em.SetComponentData(e, new LocalToWorld { Value = float4x4.TRS(pos, quaternion.RotateY(math.radians(proto.BaseYaw)), proto.Scale) });
        }

        /// <summary>Sown fields exist only in World.Resources (the mill adds them after the map is drawn): draw and restage them like env/ontagstates.inc.</summary>
        private void SyncFields()
        {
            var terrain = _game.Map.Terrain;
            _fieldsSeen.Clear();
            foreach (var r in _game.World.Resources)
            {
                if (!r.IsField) continue;
                _fieldsSeen.Add(r);
                var stage = r.Stage;
                if (_fieldVisuals.TryGetValue(r, out var v) && v.Stage == stage && v.Entities.Length > 0) continue;
                if (v.Entities != null) foreach (var e in v.Entities) _em.DestroyEntity(e);
                var material = (stage switch { 1 => "field1", 2 => "field2", 3 => "field3", 4 => "field4", 5 => "field5", 6 => "field6", 7 => "field7", _ => "field" });
                // field.prop: RandomMeshName over field1..3.mesh; the pick is by position so a field keeps its shape across stages
                var proto = FieldPrototype(material, "field" + (1 + (int)((uint)(Mathf.FloorToInt(r.X * 7.31f) * 31 + Mathf.FloorToInt(r.Z * 5.17f)) % 3)) + ".mesh");
                var entities = proto.Actor != null
                    ? Spawn(proto, new float3(r.X, terrain.HeightAt(r.X, r.Z), r.Z), proto.BaseYaw, proto.Scale, new float4(1, 1, 1, 1), 0)
                    : Array.Empty<Entity>();
                _fieldVisuals[r] = (entities, stage);
            }
            if (_fieldVisuals.Count > _fieldsSeen.Count)
            {
                foreach (var r in _fieldVisuals.Keys.Where(k => !_fieldsSeen.Contains(k)).ToList())
                {
                    var v = _fieldVisuals[r];
                    if (v.Entities != null) foreach (var e in v.Entities) _em.DestroyEntity(e);
                    _fieldVisuals.Remove(r);
                }
            }
        }

        private readonly Dictionary<string, Prototype> _fieldPrototypes = new Dictionary<string, Prototype>();

        private Prototype FieldPrototype(string material, string mesh)
        {
            var key = mesh + "/" + material;
            if (_fieldPrototypes.TryGetValue(key, out var p)) return p;
            p = new Prototype();
            var actor = _builder.BuildGpuWithMaterial("field", material, mesh);
            if (actor == null) { if (_missing.Add("field")) Debug.LogWarning("[Hussars] no model for field"); _fieldPrototypes[key] = p; return p; }
            p.Actor = actor;
            (p.Scale, p.BaseYaw) = ScaleAndYaw("field", false, rolled: true);   // field.prop DefaultRollAngle 45: the tiles turn with the sowing grid, so they meet edge to edge
            p.Entities = new[] { actor }.Concat(actor.Attached).Select(a => UnitInstancing.CreatePrototype(_em, a)).ToArray();
            _fieldPrototypes[key] = p;
            return p;
        }

        private void HideGoneResources()
        {
            foreach (var r in _game.World.Resources)
            {
                if (!r.Gone || r.IsField || !_gone.Add(r)) continue;
                if (_scenery.TryGetValue(Key(r.X, r.Z), out var list)) { foreach (var e in list) _em.DestroyEntity(e); list.Clear(); }
            }
        }

        private readonly int[] _workerCounts = new int[PlayerState.Count];

        private void UpdateHud()
        {
            var pl = _game.World.Player(_game.Human);
            // the bar shows wood, food, stone, gold, iron, coal
            _hud.Resources[0] = pl.Res[PlayerState.Wood]; _hud.Resources[1] = pl.Res[PlayerState.Food]; _hud.Resources[2] = pl.Res[PlayerState.Stone];
            _hud.Resources[3] = pl.Res[PlayerState.Gold]; _hud.Resources[4] = pl.Res[PlayerState.Iron]; _hud.Resources[5] = pl.Res[PlayerState.Coal];
            var pc = ColourOf(_game.Human);
            _hud.PlayerColour = new Color(pc.x, pc.y, pc.z, 1);
            _hud.Population = pl.FarmUsed;
            _hud.PopulationCap = pl.UnitLimit > 0 ? Math.Min(pl.Farm, pl.UnitLimit) : pl.Farm;
            _hud.GameSeconds = _game.World.Time;
            // shortcut: peasants working inside mines are not counted as workers yet
            Array.Clear(_workerCounts, 0, _workerCounts.Length);
            foreach (var u in _game.World.Units) if (u.Player == _game.Human && !u.Dead) _workerCounts[u.GatheringType]++;
            _hud.Workers ??= new int[6];
            for (var i = 0; i < 6; i++) _hud.Workers[i] = _workerCounts[BarOrder[i]];
            LogNews(pl);
            var alive = _game.World.Units.Count(u => u.Player == _game.Human && !u.Dead && !u.Type.IsBuilding);
            _status = $"{(int)(_game.World.Time / 60):00}:{(int)(_game.World.Time % 60):00}  x{_game.Speed:0.#}  {alive} units  {_game.State}";
        }

        private static readonly int[] BarOrder = { PlayerState.Wood, PlayerState.Food, PlayerState.Stone, PlayerState.Gold, PlayerState.Iron, PlayerState.Coal };
        private HashSet<int>? _builtSeen;
        private HashSet<string>? _upgradesSeen;

        /// <summary>gui|log.buildingbuilt and log.upgradedone for the human's buildings and upgrades finished since the last frame (the ones
        /// standing at the first frame, also after a load, are not announced).</summary>
        private void LogNews(PlayerState pl)
        {
            var first = _builtSeen == null;
            _builtSeen ??= new HashSet<int>();
            _upgradesSeen ??= new HashSet<string>();
            foreach (var u in _game.World.Units)
                if (u.Player == _game.Human && u.Type.IsBuilding && u.Built && !u.Dead && _builtSeen.Add(u.Id) && !first)
                {
                    _hud.Log(_game.Types.Text("gui", "log.buildingbuilt", "%s1% has been constructed successfully.").Replace("%s1%", _game.Types.DisplayName(u.Type.Sid)));
                    _audio?.PlayConstruction(true, u.Type.Sid);
                }
            foreach (var id in pl.UpgradesDone)
                if (_upgradesSeen.Add(id) && !first)
                    _hud.Log(_game.Types.Text("gui", "log.upgradedone", "Improvement complete: %s1%").Replace("%s1%", _game.Types.UpgradeName(id, pl.Upgrades?.Get(id)?.Value ?? 0)));
        }

        /// <summary>Weapon sounds fire when a unit's Hits counter rises (one landed-shot event); human construction sites tick the hammer clip.</summary>
        private void PlayCombatSounds()
        {
            if (_audio == null) return;
            foreach (var u in _game.World.Units)
            {
                if (!_game.World.AreAllies(u.Player, _game.Human) && _fog != null && !_fog.IsVisibleAt(u.X, u.Z)) continue;
                if (u.Dead)
                {
                    if (_deathsSeen.Add(u))
                    {
                        _audio.PlayDeath(u.Type);
                        if (u.Type.IsBuilding || u.Type.IsGun) _audio.PlayExplosion();
                    }
                    continue;
                }
                if (!_hitsSeen.TryGetValue(u, out var seen)) { _hitsSeen[u] = u.Hits; }
                else if (u.Hits != seen)
                {
                    _hitsSeen[u] = u.Hits;
                    _audio.PlayWeapon(u.Type);
                }
                if (u.Walking && !u.Type.IsBuilding) _audio.PlayFootstep(u.Type, true);
            }
            foreach (var u in _game.World.Units)
                if (u.Player == _game.Human && !u.Dead && u.BuildSite != null && u.Activity == UnitActivity.Work)
                {
                    _audio.PlayConstruction(false);
                    break;
                }
        }

        private void LateUpdate()
        {
            _wasPlacing = _input != null && _input.Placing != null;
            _wasMode = _input != null && _input.HasOrderMode;
        }

        // scripted runs: HUSSARS_AUTO="<seconds after the game started>:<op>;..." with op gather | move=<dx>,<dz> (all own peasants, from the start) | menu | savemenu | loadmenu | save=<name> | load | exit | surrender | build=<sid|cen|mill|house|wall|gate|port> | built=<sid|wall|gate|port> (finished building, debug) | ghost=<sid|wall|gate|port> (placement ghost fixed at a valid spot) | select=<sid|cen|mill|house|wall|gate|port> | trainship=<sid> (queue a ship at a built port) | spawnship=<sid> (finished ship on water at the port) | spawnenemyship=<sid> (enemy ship near your ships, attacked) | sailship[=<distance>|=<dx>,<dz>] (move your ships along their heading or relative to the first one) | shoreferry (walk own land units to the ferry's landing spot) | boardferry (board units in range onto the ferry) | unloadferry (unload the ferry at its nearest landing spot) | fishing (log fishboats and food) | center (camera on the selection) | centerferry (camera on the ferry) | shot=<file>
        // end screen debug: endstats (open Statistics, paused) | endspec (Backspace / Back to game: close the end screen to spectator) | score (log every player's score/population/stats)
        // scripted feedback checks: attack=<sid> (spawn an enemy near the start and attack it) | hurt (damage one own built building, spawning a house if none stands, and one own unit)
        // order feedback: attackground=<dx>,<dz> (attack-ground mark at start+dx,dz) | patrol=<dx>,<dz> | guard (guard the first own mobile unit with the rest) | queuedmove=<dx>,<dz> (move 35% there, Shift-queued move to start+dx,dz, two marks); all take the current selection or every own mobile unit
        // panel feedback: clickpanel=<sid>[:shift|ctrl|ctrlshift|ctrlalt|right...] (the unit panel click for the selected built building, with modifiers; logs the action result and queue state)
        // Wave 3: clickbuild=<sid>[:shift] (peasant build-list click; arms placement and pins a scripted ghost at a valid spot) | rally=<dx>,<dz> / rallyworld=<x>,<z> (right-click rally for the selected buildings relative to the map start / absolute) | selectall=<sid>[:shift] (Ctrl+click select-all-of-type) | unitpos=<sid> (log own units of a sid relative to the start)
        private static readonly HashSet<string> AutoDone = new HashSet<string>();   // each step runs once per process, also across scene reloads
        private string[]? _auto;
        private float _autoStart;

        private void Auto()
        {
            if (_auto == null)
            {
                _auto = (Environment.GetEnvironmentVariable("HUSSARS_AUTO") ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                _autoStart = Time.realtimeSinceStartup;
            }
            for (var i = 0; i < _auto.Length; i++)
            {
                var step = _auto[i];
                var colon = step.IndexOf(':');
                if (colon < 0 || !float.TryParse(step.Substring(0, colon), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var at) || Time.realtimeSinceStartup - _autoStart < at || !AutoDone.Add(step)) continue;
                var op = step.Substring(colon + 1);
                Debug.Log("[Hussars] auto: " + op);
                if (op == "gather")
                {
                    var peasants = _game.World.Units.Where(u => u.Player == _game.Human && u.Type.Usage == UnitType.UsagePeasant).ToList();
                    var tree = _game.World.Resources.Where(r => r.Type == PlayerState.Wood && !r.Gone).OrderBy(r => { var p = peasants[0]; return (r.X - p.X) * (r.X - p.X) + (r.Z - p.Z) * (r.Z - p.Z); }).First();
                    _game.Gather(peasants, tree);
                }
                else if (op.StartsWith("move=", StringComparison.Ordinal))
                {
                    var d = op.Substring(5).Split(',');
                    var (sx, sz) = _game.Map.Starts[_game.Human];
                    float mx = sx + float.Parse(d[0], System.Globalization.CultureInfo.InvariantCulture), mz = sz + float.Parse(d[1], System.Globalization.CultureInfo.InvariantCulture);
                    _game.Move(_game.World.Units.Where(u => u.Player == _game.Human && !u.Dead && u.Type.Usage == UnitType.UsagePeasant).ToList(), mx, mz);
                    _input.Marker(mx, mz, false);
                }
                else if (op.StartsWith("attack=", StringComparison.Ordinal))
                {
                    var sid = op.Substring(7);
                    var other = _game.Players > 1 ? 1 : _game.Human;
                    for (var p = 0; p < _game.Players; p++) if (p != _game.Human && !_game.World.AreAllies(p, _game.Human)) { other = p; break; }
                    var cat = _game.TypesFor(other);
                    var type = cat.Has(sid) ? cat.Get(sid) : _game.Types.Has(sid) ? _game.Types.Get(sid) : null;
                    if (type != null && !type.IsBuilding)
                    {
                        var (sx, sz) = _game.Map.Starts[_game.Human];
                        var spawnAt = new Vector2(sx + 5, sz);
                        for (var k = 0; k < 200; k++)
                        {
                            var angle = k * 2.4;
                            var r = 4.5 + 0.7 * Math.Sqrt(k);
                            var cx = sx + (float)(r * Math.Cos(angle)); var cz = sz + (float)(r * Math.Sin(angle));
                            if (_game.World.Grid != null && _game.World.Grid.Blocked(cx, cz)) continue;
                            if (_game.World.Units.Any(u => !u.Dead && (u.X - cx) * (u.X - cx) + (u.Z - cz) * (u.Z - cz) < 0.8f)) continue;
                            spawnAt = new Vector2(cx, cz);
                            break;
                        }
                        var enemy = _game.World.Spawn(type, other, spawnAt.x, spawnAt.y);
                        var own = _game.World.Units.Where(u => u.Player == _game.Human && !u.Dead && !u.Type.IsBuilding).ToList();
                        _game.Attack(own, enemy);
                        _input.Marker(spawnAt.x, spawnAt.y, true);
                    }
                }
                else if (op.StartsWith("attackground=", StringComparison.Ordinal) || op.StartsWith("patrol=", StringComparison.Ordinal) || op.StartsWith("queuedmove=", StringComparison.Ordinal))
                {
                    var d = op.Substring(op.IndexOf('=') + 1).Split(',');
                    var (sx, sz) = _game.Map.Starts[_game.Human];
                    float dx = float.Parse(d[0], System.Globalization.CultureInfo.InvariantCulture), dz = float.Parse(d[1], System.Globalization.CultureInfo.InvariantCulture);
                    var own = AutoOrderUnits();
                    if (own.Count > 0)
                    {
                        if (op.StartsWith("attackground=", StringComparison.Ordinal)) { _game.AttackGround(own, sx + dx, sz + dz); _input.Marker(sx + dx, sz + dz, true); }
                        else if (op.StartsWith("patrol=", StringComparison.Ordinal)) { _game.Patrol(own, sx + dx, sz + dz); _input.Marker(sx + dx, sz + dz, false); }
                        else
                        {
                            _game.Move(own, sx + dx * 0.35f, sz + dz * 0.35f);
                            _game.Move(own, sx + dx, sz + dz, false, true);
                            _input.Marker(sx + dx * 0.35f, sz + dz * 0.35f, false);
                            _input.Marker(sx + dx, sz + dz, false);
                        }
                    }
                }
                else if (op == "guard")
                {
                    var own = AutoOrderUnits();
                    var target = own.FirstOrDefault();
                    if (target != null)
                    {
                        var guards = _game.World.Units.Where(u => u.Player == _game.Human && !u.Dead && !u.Type.IsBuilding && u != target).ToList();
                        _game.Guard(guards, target);
                        _input.Marker(target.X, target.Z, false);
                    }
                }
                else if (op == "hurt")
                {
                    var own = _game.World.Units.Where(u => u.Player == _game.Human && !u.Dead).ToList();
                    var building = own.FirstOrDefault(u => u.Type.IsBuilding && u.Built);
                    if (building == null)
                    {
                        var type = _game.House;
                        var (sx, sz) = _game.Map.Starts[_game.Human];
                        for (var k = 0; k < 900 && building == null; k++)
                        {
                            var angle = k * 2.4;
                            var r = 4 + 0.8 * Math.Sqrt(k);
                            var check = _game.CheckPlacement(type, sx + (float)(r * Math.Cos(angle)), sz + (float)(r * Math.Sin(angle)));
                            if (check.Valid) building = _game.World.Spawn(type, _game.Human, check.X, check.Z);
                        }
                    }
                    if (building != null) SetHp(building, building.Type.MaxHp * 30 / 100);
                    var unit = own.FirstOrDefault(u => !u.Type.IsBuilding && u.Inside == null);
                    if (unit != null) SetHp(unit, unit.Type.MaxHp / 2);
                }
                else if (op == "menu") ToggleMenu();
                else if (op == "savemenu") { if (!_menu) ToggleMenu(); _menuPage = 1; }
                else if (op == "loadmenu") { if (!_menu) ToggleMenu(); _menuPage = 2; }
                else if (op.StartsWith("save=", StringComparison.Ordinal)) { SkirmishSave.Of(_game, op.Substring(5)).Write(GameShell.SavePath(op.Substring(5))); }
                else if (op == "load") GameShell.Resume(GameShell.Saves().First().Save);
                else if (op == "exit") GameShell.ToMenu();
                else if (op == "surrender") _game.Resign(_game.Human);
                else if (op == "endstats") ShowEndStatistics();
                else if (op == "endspec" || op == "endclose") { if (_endMode != EndMode.None) EndEndOverlay(); }
                else if (op == "score")
                {
                    for (var p = 0; p < _game.Players; p++)
                    {
                        var pl = _game.World.Player(p);
                        Debug.Log($"[Hussars] score p{p}: score {pl.Score} pop {pl.FarmUsed} gathered [{string.Join(",", pl.Gathered)}] produced {pl.Produced.Sum(k => k.Value)} lost {pl.Lost.Sum(k => k.Value)}");
                    }
                }
                else if (op.StartsWith("build=", StringComparison.Ordinal))
                {
                    var sid = AutoSid(op.Substring(6));
                    if (_game.Types.Has(sid))
                    {
                        var type = _game.Types.Get(sid);
                        // debug: a fresh scripted start cannot afford a port; top up only the shortfall so build=port recipes place a site
                        var pl = _game.World.Player(_game.Human);
                        var buildCost = _game.World.Cost(type, _game.Human);
                        for (var r = 1; r < buildCost.Length && r < PlayerState.Count; r++) if (pl.Res[r] < buildCost[r]) pl.Res[r] = buildCost[r];
                        var peasants = _game.World.Units.Where(u => u.Player == _game.Human && !u.Dead && u.Type.Usage == UnitType.UsagePeasant).ToList();
                        var (sx, sz) = _game.Map.Starts[_game.Human];
                        for (var k = 0; k < 2500; k++)
                        {
                            var angle = k * 2.4;
                            var r = 4 + 0.8 * Math.Sqrt(k);
                            var check = _game.CheckPlacement(type, sx + (float)(r * Math.Cos(angle)), sz + (float)(r * Math.Sin(angle)));
                            if (!check.Valid) continue;
                            var site = _game.Build(sid, check.X, check.Z, peasants);
                            if (site != null) Debug.Log($"[Hussars] auto: building {site.Type.Sid} at {site.X:0.0},{site.Z:0.0}");
                            break;
                        }
                    }
                }
                else if (op.StartsWith("built=", StringComparison.Ordinal))
                {
                    // debug hook like hurt: spawns a finished building at a valid spot near the start (screenshots of built walls/gates/ports)
                    var sid = AutoSid(op.Substring(6));
                    if (_game.Types.Has(sid))
                    {
                        var type = _game.Types.Get(sid);
                        if (type.IsBuilding) AutoSpawnBuilt(type);
                    }
                }
                else if (op.StartsWith("ghost=", StringComparison.Ordinal))
                {
                    // arms the placement ghost at a valid spot near the start without moving the real mouse (wall/gate ghost screenshots)
                    var sid = AutoSid(op.Substring(6));
                    if (_game.Types.Has(sid))
                    {
                        var type = _game.Types.Get(sid);
                        if (type.IsBuilding)
                        {
                            var (sx, sz) = _game.Map.Starts[_game.Human];
                            for (var k = 0; k < 2500; k++)
                            {
                                var angle = k * 2.4;
                                var r = 4 + 0.8 * Math.Sqrt(k);
                                var check = _game.CheckPlacement(type, sx + (float)(r * Math.Cos(angle)), sz + (float)(r * Math.Sin(angle)));
                                if (!check.Valid) continue;
                                _input.ScriptGhost(type, check.X, check.Z);
                                Debug.Log($"[Hussars] auto: ghost {type.Sid} at {check.X:0.0},{check.Z:0.0}");
                                break;
                            }
                        }
                    }
                }
                else if (op.StartsWith("trainship=", StringComparison.Ordinal))
                {
                    var sid = AutoSid(op.Substring(10));
                    if (_game.Types.Has(sid))
                    {
                        var type = _game.Types.Get(sid);
                        var port = AutoOwnBuiltPort();
                        if (port == null || type.IsBuilding || !type.Water) Debug.Log($"[Hussars] auto: trainship {sid} skipped");
                        else
                        {
                            var pl = _game.World.Player(_game.Human);
                            var cost = _game.World.Cost(type, _game.Human);
                            for (var r = 1; r < cost.Length && r < PlayerState.Count; r++) if (pl.Res[r] < cost[r]) pl.Res[r] = cost[r];
                            // debug shortcut: a fresh scripted game has no living places; give one so the queue head can start training
                            if (pl.Farm < pl.FarmUsed + 1) pl.Farm = pl.FarmUsed + 1;
                            var ok = _game.Train(port, sid);
                            Debug.Log($"[Hussars] auto: trainship {sid} {(ok ? "queued" : "refused")}");
                        }
                    }
                }
                else if (op.StartsWith("spawnship=", StringComparison.Ordinal))
                {
                    var sid = AutoSid(op.Substring(10));
                    var type = _game.Types.Has(sid) ? _game.Types.Get(sid) : null;
                    if (type != null && !type.IsBuilding && type.Water)
                    {
                        var port = AutoOwnBuiltPort();
                        var ship = port != null ? _game.World.SpawnShipAtPort(port, type) : null;
                        Debug.Log(ship != null ? $"[Hussars] auto: spawnship {sid} at {ship.X:0.0},{ship.Z:0.0}" : $"[Hussars] auto: spawnship {sid} failed (no port or free water)");
                    }
                }
                else if (op.StartsWith("spawnenemyship=", StringComparison.Ordinal))
                {
                    var sid = AutoSid(op.Substring(15));
                    var type = _game.Types.Has(sid) ? _game.Types.Get(sid) : null;
                    var other = -1;
                    for (var p = 0; p < _game.Players; p++) if (p != _game.Human && !_game.World.AreAllies(p, _game.Human)) { other = p; break; }
                    if (type != null && !type.IsBuilding && type.Water && other >= 0)
                    {
                        var anchor = _game.World.Units.FirstOrDefault(u => u.Player == _game.Human && !u.Dead && u.Type.Water)
                            ?? _game.World.Units.FirstOrDefault(u => u.Player == _game.Human && !u.Dead && u.Built && _game.Port != null && u.Type.Sid == _game.Port.Sid);
                        var (sx, sz) = _game.Map.Starts[_game.Human];
                        var enemy = _game.World.SpawnShipNear((anchor?.X ?? sx) + 8, anchor?.Z ?? sz, type, other);
                        if (enemy != null)
                        {
                            var ownShips = _game.World.Units.Where(u => u.Player == _game.Human && !u.Dead && u.Type.Water).ToList();
                            if (ownShips.Count > 0) { _game.Attack(ownShips, enemy); _input.Marker(enemy.X, enemy.Z, true); }
                            Debug.Log($"[Hussars] auto: spawnenemyship {sid} at {enemy.X:0.0},{enemy.Z:0.0}");
                        }
                    }
                }
                else if (op == "sailship" || op.StartsWith("sailship=", StringComparison.Ordinal))
                {
                    // sailship=<dx>,<dz> relative to the first ship, or sailship[=<distance>] straight along its current heading (open water from a port spawn)
                    var ships = AutoOrderUnits().Where(u => u.Type.Water).ToList();
                    if (ships.Count > 0)
                    {
                        var lead = ships[0];
                        var arg = op.Length > 9 ? op.Substring(9) : "20";
                        float dx, dz;
                        if (arg.Contains(","))
                        {
                            var d = arg.Split(',');
                            dx = float.Parse(d[0], System.Globalization.CultureInfo.InvariantCulture);
                            dz = float.Parse(d[1], System.Globalization.CultureInfo.InvariantCulture);
                        }
                        else
                        {
                            var distance = float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture);
                            dx = Mathf.Cos(lead.Facing) * distance; dz = Mathf.Sin(lead.Facing) * distance;
                        }
                        _game.Move(ships, lead.X + dx, lead.Z + dz);
                        _input.Marker(lead.X + dx, lead.Z + dz, false);
                    }
                }
                else if (op == "center")
                {
                    _input.CenterOnSelection();
                    Debug.Log("[Hussars] auto: center on selection");
                }
                else if (op == "centerferry")
                {
                    var ferry = AutoOwnFerry();
                    if (ferry != null) _input.CenterOnPoint(ferry.X, ferry.Z);
                    Debug.Log(ferry != null ? $"[Hussars] auto: centerferry at {ferry.X:0.0},{ferry.Z:0.0}" : "[Hussars] auto: centerferry skipped (no ferry)");
                }
                else if (op == "shoreferry")
                {
                    var ferry = AutoOwnFerry();
                    if (ferry != null && _game.World.FindLandingSpot(ferry, out var lx, out var lz))
                    {
                        var land = AutoLandUnits();
                        _game.Move(land, lx, lz);
                        _input.Marker(lx, lz, false);
                        Debug.Log($"[Hussars] auto: shoreferry {land.Count} units to landing {lx:0.0},{lz:0.0}");
                    }
                    else Debug.Log("[Hussars] auto: shoreferry skipped (no ferry or shore)");
                }
                else if (op == "boardferry")
                {
                    var ferry = AutoOwnFerry();
                    if (ferry == null) Debug.Log("[Hussars] auto: boardferry skipped (no ferry)");
                    else
                    {
                        var loaded = _game.World.BoardUnits(ferry, AutoLandUnits());
                        if (loaded > 0) { _input.Marker(ferry.X, ferry.Z, false); _audio?.PlayAck(ferry.Type); }
                        Debug.Log($"[Hussars] auto: boardferry boarded {loaded} inside {ferry.InsideCount}/{ferry.TransportCapacity}");
                    }
                }
                else if (op == "unloadferry")
                {
                    var ferry = AutoOwnFerry();
                    if (ferry == null) Debug.Log("[Hussars] auto: unloadferry skipped (no ferry)");
                    else
                    {
                        var ok = _game.World.Unload(ferry);
                        Debug.Log($"[Hussars] auto: unloadferry {(ok ? "unloaded" : "refused")} inside {ferry.InsideCount}");
                    }
                }
                else if (op == "fishing")
                {
                    var pl = _game.World.Player(_game.Human);
                    foreach (var u in _game.World.Units)
                        if (u.Player == _game.Human && !u.Dead && Hussars.Sim.Naval.IsFisher(u.Type))
                            Debug.Log($"[Hussars] auto: fisher {u.Type.Sid} at {u.X:0.0},{u.Z:0.0} fishing={u.IsFishing} returning={u.ReturningFromFishing} load={u.ResAmount}/{_game.World.FishingCapacity(u)} food={pl.Res[PlayerState.Food]} gathered={pl.Gathered[PlayerState.Food]}");
                }
                else if (op.StartsWith("select=", StringComparison.Ordinal))
                {
                    _input.SelectType(AutoSid(op.Substring(7)));
                }
                else if (op.StartsWith("clickpanel=", StringComparison.Ordinal))
                {
                    var rest = op.Substring(11);
                    var c = rest.IndexOf(':');
                    var sid = AutoSid(c < 0 ? rest : rest.Substring(0, c));
                    var mods = c < 0 ? "" : rest.Substring(c + 1).ToLowerInvariant();
                    var shift = mods.Contains("shift");
                    var ctrl = mods.Contains("ctrl");
                    var alt = mods.Contains("alt");
                    var right = mods.Contains("right");
                    var result = _input.ScriptPanelClick(sid, shift, ctrl, alt, right);
                    var b = _input.Selected.FirstOrDefault(u => !u.Dead && u.Type.IsBuilding);
                    var state = b == null ? "no building" : $"queued {b.Queued(sid)} infinite {b.InfiniteQueued(sid)} research {b.ResearchHead ?? "-"} pos {b.ResearchPosition(sid)}";
                    Debug.Log($"[Hussars] auto: clickpanel {sid} {(right ? "right" : "left")}{(shift ? "+shift" : "")}{(ctrl ? "+ctrl" : "")}{(alt ? "+alt" : "")} -> {result}; {state}");
                }
                else if (op.StartsWith("clickbuild=", StringComparison.Ordinal))
                {
                    var rest = op.Substring(11);
                    var c = rest.IndexOf(':');
                    var sid = AutoSid(c < 0 ? rest : rest.Substring(0, c));
                    var mods = c < 0 ? "" : rest.Substring(c + 1).ToLowerInvariant();
                    var result = _input.ScriptBuildClick(sid, mods.Contains("shift"));
                    var extra = "";
                    if (result.StartsWith("armed", StringComparison.Ordinal) && _input.Placing is UnitType placed)
                    {
                        // scripted shots have no live mouse: pin the ghost at the first valid spot near the start like ghost=
                        var (sx, sz) = _game.Map.Starts[_game.Human];
                        for (var k = 0; k < 2500; k++)
                        {
                            var angle = k * 2.4;
                            var r = 4 + 0.8 * Math.Sqrt(k);
                            var check = _game.CheckPlacement(placed, sx + (float)(r * Math.Cos(angle)), sz + (float)(r * Math.Sin(angle)));
                            if (!check.Valid) continue;
                            _input.ScriptGhost(placed, check.X, check.Z);
                            extra = $"; ghost at {check.X:0.0},{check.Z:0.0}";
                            break;
                        }
                    }
                    Debug.Log($"[Hussars] auto: clickbuild {sid}{(c < 0 ? "" : ":" + mods)} -> {result}{extra}");
                }
                else if (op.StartsWith("rally=", StringComparison.Ordinal) || op.StartsWith("rallyworld=", StringComparison.Ordinal))
                {
                    var d = op.Substring(op.IndexOf('=') + 1).Split(',');
                    var (sx, sz) = _game.Map.Starts[_game.Human];
                    float dx = float.Parse(d[0], System.Globalization.CultureInfo.InvariantCulture), dz = float.Parse(d[1], System.Globalization.CultureInfo.InvariantCulture);
                    var world = op.StartsWith("rallyworld=", StringComparison.Ordinal);
                    var result = _input.ScriptRally(world ? dx : sx + dx, world ? dz : sz + dz);
                    Debug.Log($"[Hussars] auto: rally -> {result}");
                }
                else if (op.StartsWith("selectall=", StringComparison.Ordinal))
                {
                    var rest = op.Substring(10);
                    var c = rest.IndexOf(':');
                    var sid = AutoSid(c < 0 ? rest : rest.Substring(0, c));
                    var shift = c >= 0 && rest.Substring(c + 1).ToLowerInvariant().Contains("shift");
                    var result = _input.ScriptSelectAllOfType(sid, shift);
                    Debug.Log($"[Hussars] auto: selectall {sid}{(shift ? ":shift" : "")} -> {result}");
                }
                else if (op.StartsWith("unitpos=", StringComparison.Ordinal))
                {
                    var sid = AutoSid(op.Substring(8));
                    var (sx, sz) = _game.Map.Starts[_game.Human];
                    var list = _game.World.Units.Where(u => u.Player == _game.Human && !u.Dead && u.Type.Sid == sid).ToList();
                    Debug.Log($"[Hussars] auto: unitpos {sid} count {list.Count}: " + string.Join("; ", list.Select(u => $"at {u.X - sx:0.0},{u.Z - sz:0.0} rel start")));
                }
                else if (op.StartsWith("shot=", StringComparison.Ordinal)) ScreenCapture.CaptureScreenshot(op.Substring(5));
                return;
            }
        }

        /// <summary>Finished building at the first valid spot near the start (HUSSARS_AUTO built=).</summary>
        private Unit? AutoSpawnBuilt(UnitType type)
        {
            var (sx, sz) = _game.Map.Starts[_game.Human];
            for (var k = 0; k < 2500; k++)
            {
                var angle = k * 2.4;
                var r = 4 + 0.8 * Math.Sqrt(k);
                var check = _game.CheckPlacement(type, sx + (float)(r * Math.Cos(angle)), sz + (float)(r * Math.Sin(angle)));
                if (!check.Valid) continue;
                var built = _game.World.Spawn(type, _game.Human, check.X, check.Z);
                Debug.Log($"[Hussars] auto: built {built.Type.Sid} at {built.X:0.0},{built.Z:0.0}");
                return built;
            }
            return null;
        }

        /// <summary>The human's built port, spawning a finished one near the start when none stands (ship screenshot ops).</summary>
        private Unit? AutoOwnBuiltPort()
        {
            var portType = _game.Port;
            if (portType == null) return null;
            var port = _game.World.Units.FirstOrDefault(u => u.Player == _game.Human && !u.Dead && u.Built && u.Type.Sid == portType.Sid);
            return port ?? AutoSpawnBuilt(portType);
        }

        private Unit? AutoOwnFerry() =>
            _game.World.Units.FirstOrDefault(u => u.Player == _game.Human && !u.Dead && Hussars.Sim.Naval.IsTransport(u.Type));

        private List<Unit> AutoLandUnits() =>
            _game.World.Units.Where(u => u.Player == _game.Human && !u.Dead && !u.Type.IsBuilding && !u.Type.Water).ToList();

        /// <summary>HUSSARS_AUTO sid aliases: landmarks plus port/wall/gate resolved from the nation's script data.</summary>
        private string AutoSid(string sid)
        {
            if (sid == "cen") return _game.Centre.Sid;
            if (sid == "mill") return _game.Mill.Sid;
            if (sid == "house") return _game.House.Sid;
            if (sid == "wall") return _game.Wall?.Sid ?? "";
            if (sid == "gate") return _game.Gate?.Sid ?? "";
            if (sid == "port") return _game.Port?.Sid ?? "";
            return sid;
        }

        /// <summary>Selected own mobile units if any, else every own mobile unit (HUSSARS_AUTO order ops).</summary>
        private List<Unit> AutoOrderUnits()
        {
            var selected = _input.Selected.Where(u => u.Player == _game.Human && !u.Dead && !u.Type.IsBuilding).ToList();
            if (selected.Count > 0) return selected;
            return _game.World.Units.Where(u => u.Player == _game.Human && !u.Dead && !u.Type.IsBuilding).ToList();
        }

        /// <summary>Scripted feedback checks only: force damage through the sim's internal Hp setter.</summary>
        private static void SetHp(Unit u, int hp)
        {
            // shortcut: Unit.Hp has an internal setter; reflection keeps this debug hook out of the sim assembly. Drop if the sim exposes damage.
            var setter = typeof(Unit).GetProperty(nameof(Unit.Hp))?.GetSetMethod(true);
            if (setter == null) { Debug.LogWarning("[Hussars] auto: Unit.Hp is not writable"); return; }
            setter.Invoke(u, new object[] { Mathf.Clamp(hp, 1, Math.Max(1, u.Type.MaxHp)) });
        }

        private void QuickSave(string name)
        {
            try
            {
                SkirmishSave.Of(_game, name).Write(GameShell.SavePath(name));
                if (_hud != null) _hud.Log(name == "autosave" ? "Autosaved." : "Quicksaved.");
            }
            catch (Exception e) { Debug.LogWarning("[Hussars] could not save " + name + ": " + e.Message); }
        }

        /// <summary>Autosave every 450 game seconds while running (docs/ui/screens.md "Autosave").</summary>
        private void UpdateAutoSave()
        {
            if (_game.Paused || _game.State != SkirmishState.Playing || Mathf.Floor(_game.World.Time) < _autoSaveNext) return;
            _autoSaveNext += 450;
            QuickSave("autosave");
        }

        private void OnDestroy()
        {
            // the entities live in the default world, which outlives the scene
            if (!_ready || Unity.Entities.World.DefaultGameObjectInjectionWorld is not { IsCreated: true }) return;
            void Kill(IEnumerable<Entity> list) { foreach (var e in list) if (_em.Exists(e)) _em.DestroyEntity(e); }
            Kill(_visuals.Values.SelectMany(v => v.Entities));
            Kill(_fieldVisuals.Values.SelectMany(v => v.Entities));
            Kill(_scenery.Values.SelectMany(l => l));
            Kill(_ghost);
            Kill(_prototypes.Values.SelectMany(p => p.Entities));
            Kill(_fieldPrototypes.Values.SelectMany(p => p.Entities));
            foreach (var p in _ghostPrototypes.Values) Kill(p.Entities);
        }

        // ---- the game menu (docs/ui/screens.md): Esc or F10, pauses the game

        private bool _menu, _pausedBefore, _wasPlacing, _wasMode, _confirmExit, _confirmSurrender, _confirmSave;
        private int _menuPage;
        private string _saveName = "", _menuNote = "";
        private Vector2 _menuScroll;

        private void CloseMenu()
        {
            _menu = false;
            _game.Paused = _pausedBefore;
            _input.enabled = true;
            if (_game != null && _game.State != SkirmishState.Playing && _endMode == EndMode.None) ShowEndDialog();   // cTagContinue re-opens ShowEndGame after the end
        }

        private void ShowEndDialog()
        {
            if (_endMode == EndMode.None && !_menu) _pausedBefore = _game.Paused;
            _input.CancelInput();
            _endMode = EndMode.Dialog;
            _game.Paused = true;
            _input.enabled = false;
            _hud.enabled = false;
            _minimap.enabled = false;
        }

        private void ShowEndStatistics(bool fromMenu = false)
        {
            if (!fromMenu && _endMode == EndMode.None) _pausedBefore = _game.Paused;
            _input.CancelInput();
            _endMode = EndMode.Statistics;
            _game.Paused = true;
            _input.enabled = false;
            _hud.enabled = false;
            _minimap.enabled = false;
            _endScreen.Open(_game.Human);
        }

        private void EndEndOverlay()
        {
            _endMode = EndMode.None;
            _game.Paused = _menu || _pausedBefore;
            _input.enabled = !_menu && _game.State == SkirmishState.Playing;
            _hud.enabled = true;
            _minimap.enabled = true;
        }

        private void ToggleMenu()
        {
            if (_menu) { CloseMenu(); return; }
            _input.CancelInput();
            _menu = true; _pausedBefore = _game.Paused; _game.Paused = true;
            _menuPage = 0; _confirmExit = false; _confirmSurrender = false; _confirmSave = false; _menuNote = "";
            _saveName = "Game " + DateTime.Now.ToString("yyyy-MM-dd HH-mm");
            _input.enabled = false;
        }

        private void MenuGui()
        {
            var scale = Screen.height / 900f;
            var old = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            var w = Screen.width / scale;
            var dim = new Texture2D(1, 1); dim.SetPixel(0, 0, new Color(0, 0, 0, 0.45f)); dim.Apply();
            GUI.DrawTexture(new Rect(0, 0, w, 900), dim);
            Destroy(dim);
            var box = new Rect(w / 2 - 230, 150, 460, _menuPage == 2 ? 600 : 460);
            GUI.Box(box, "");
            GUI.Box(box, "");
            var title = new GUIStyle(GUI.skin.label) { fontSize = 26, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            var button = new GUIStyle(GUI.skin.button) { fontSize = 20 };
            GUI.Label(new Rect(box.x, box.y + 12, box.width, 40), _menuPage == 1 ? "Save Game" : _menuPage == 2 ? "Load Game" : "Game Menu", title);
            float y = box.y + 70, x = box.x + 40, bw = box.width - 80;
            if (_menuPage == 0)
            {
                if (GUI.Button(new Rect(x, y, bw, 52), "Continue", button)) CloseMenu();
                y += 64;
                if (GUI.Button(new Rect(x, y, bw, 52), "Save Game", button)) { _menuPage = 1; _menuNote = ""; _confirmSave = false; }
                y += 64;
                if (GUI.Button(new Rect(x, y, bw, 52), "Load Game", button)) { _menuPage = 2; _menuNote = ""; _menuScroll = Vector2.zero; }
                y += 64;
                if (_game.State != SkirmishState.Playing)
                {
                    if (GUI.Button(new Rect(x, y, bw, 52), "Statistics", button))
                    {
                        _menu = false;
                        ShowEndStatistics(fromMenu: true);
                    }
                }
                else if (GUI.Button(new Rect(x, y, bw, 52), _confirmSurrender ? "Really surrender?" : "Surrender", button))
                {
                    if (_confirmSurrender)
                    {
                        CloseMenu();
                        _game.Paused = false;
                        _game.Resign(_game.Human);
                    }
                    else _confirmSurrender = true;
                }
                y += 64;
                if (GUI.Button(new Rect(x, y, bw, 52), _confirmExit ? "Really leave this game?" : "Exit to Main Menu", button))
                {
                    if (_confirmExit) GameShell.ToMenu(); else _confirmExit = true;
                }
                y += 64;
                if (GUI.Button(new Rect(x, y, bw, 52), "Quit to Desktop", button)) Quit();
            }
            else if (_menuPage == 1)
            {
                GUI.Label(new Rect(x, y, bw, 28), "Name");
                var typed = GUI.TextField(new Rect(x, y + 30, bw, 34), _saveName, 60, new GUIStyle(GUI.skin.textField) { fontSize = 18 });
                if (typed != _saveName) { _saveName = typed; _confirmSave = false; _menuNote = ""; }
                var name = _saveName.Trim();
                var exists = name.Length > 0 && File.Exists(GameShell.SavePath(name));
                if (name.Length > 0 && GUI.Button(new Rect(x, y + 84, bw, 52), exists && _confirmSave ? "Overwrite saved game?" : "Save", button))
                {
                    if (exists && !_confirmSave) { _confirmSave = true; _menuNote = "A saved game with this name exists. Press again to overwrite."; }
                    else
                    {
                        try
                        {
                            SkirmishSave.Of(_game, name).Write(GameShell.SavePath(name));
                            _menuNote = "Saved."; _confirmSave = false;
                        }
                        catch (Exception e) { _menuNote = "Could not save: " + e.Message; }
                    }
                }
                GUI.Label(new Rect(x, y + 146, bw, 60), _menuNote);
                if (GUI.Button(new Rect(x, box.yMax - 70, bw, 48), "Back", button)) { _menuPage = 0; _confirmSave = false; _menuNote = ""; }
            }
            else
            {
                var saves = GameShell.Saves();
                if (saves.Count == 0) GUI.Label(new Rect(x, y, bw, 30), "No saved games.");
                _menuScroll = GUI.BeginScrollView(new Rect(x - 10, y, bw + 20, box.height - 160), _menuScroll, new Rect(0, 0, bw, saves.Count * 62));
                for (var i = 0; i < saves.Count; i++)
                {
                    var save = saves[i].Save;
                    var o = save.Options;
                    var terrain = o.Terrain + (o.Winter ? " (Winter)" : "");
                    if (GUI.Button(new Rect(0, i * 62, bw, 56), save.Name + "\n" + $"{save.SavedAt:g}  {save.Minutes:0.0} min  {terrain}  {o.EffectiveSlots().Length}p  seed {o.Seed}")) GameShell.Resume(save);
                }
                GUI.EndScrollView();
                if (GUI.Button(new Rect(x, box.yMax - 70, bw, 48), "Back", button)) { _menuPage = 0; _menuNote = ""; }
            }
            GUI.matrix = old;
        }

        private void OnGUI()
        {
            if (!_ready)
            {
                var style = new GUIStyle(GUI.skin.label) { fontSize = 28, alignment = TextAnchor.MiddleCenter, normal = { textColor = new Color(1f, 0.86f, 0.67f) } };
                GUI.Label(new Rect(0, 0, Screen.width, Screen.height), _loading, style);
                var bar = new Rect(Screen.width * 0.25f, Screen.height * 0.5f + 40, Screen.width * 0.5f, 14);
                var old = GUI.color;
                GUI.color = new Color(0.25f, 0.2f, 0.15f); GUI.DrawTexture(bar, Texture2D.whiteTexture);
                GUI.color = new Color(1f, 0.86f, 0.67f); GUI.DrawTexture(new Rect(bar.x + 2, bar.y + 2, (bar.width - 4) * Mathf.Clamp01(_progress), bar.height - 4), Texture2D.whiteTexture);
                GUI.color = old;
                return;
            }
            if (_loadWarning.Length > 0 && Time.realtimeSinceStartup < _loadWarningUntil)
            {
                var warn = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, normal = { textColor = new Color(1f, 0.35f, 0.25f) } };
                GUI.Label(new Rect(Screen.width / 2f - 420, 24, 840, 34), _loadWarning, warn);
            }
            if (_menu) { MenuGui(); return; }
            if (_endMode != EndMode.None)
            {
                if (_endMode == EndMode.Dialog) _endScreen.DrawDialog(_game, () => ShowEndStatistics(), EndEndOverlay);
                else _endScreen.DrawStatistics(_game, EndEndOverlay, () => GameShell.ToMenu());
                return;
            }
            if (Event.current.type == EventType.Repaint)
            {
                DrawWorldHealthBars();
                DrawOreMarkers();
            }
            GUI.Label(new Rect(Screen.width - 330, Screen.height - 28, 320, 24), _status);
        }

        /// <summary>Floating resource icons over ore deposits (ShowHUD hud.res.&lt;type&gt;), hidden by fog and once any built mine covers the deposit.</summary>
        private void DrawOreMarkers()
        {
            var cam = Camera.main;
            if (cam == null || _game == null) return;
            var s = Screen.height / 1080f;
            var size = Mathf.Max(16f, Mathf.Round(32 * s));
            foreach (var m in _oreMarkers)
            {
                if (_fog != null && !_fog.IsVisibleAt(m.X, m.Z)) continue;
                var slot = _oreIcons[m.Resource];
                if (!slot.HasValue) continue;
                var occupied = false;
                foreach (var u in _game.World.Units)
                    if (!u.Dead && u.Built && u.Type.IsBuilding && u.Type.Usage == 7)
                    {
                        var dx = u.X - m.X; var dz = u.Z - m.Z;
                        if (dx * dx + dz * dz <= 2.5f * 2.5f) { occupied = true; break; }
                    }
                if (occupied) continue;
                var p = cam.WorldToScreenPoint(new Vector3(m.X, m.Y + 3f, m.Z));
                if (p.z <= 0 || p.x < -size || p.x > Screen.width + size || p.y < -size || p.y > Screen.height + size) continue;
                UiIcons.Draw(new Rect(Mathf.Round(p.x - size * 0.5f), Mathf.Round(Screen.height - p.y - size), size, size), slot.Value);
            }
        }


        /// <summary>
        /// World health bars over damaged built buildings and damaged units (docs/ui/hud.md "World HUD / ShowHUD": original shows only damaged built
        /// buildings, red/green fill with a dark border). Hidden for dead objects, unfinished foundations and enemies under fog, like their visuals.
        /// </summary>
        private void DrawWorldHealthBars()
        {
            var cam = Camera.main;
            if (cam == null || _game == null) return;
            var s = Screen.height / 1080f;
            var border = Mathf.Max(1, Mathf.RoundToInt(1.5f * s));
            var height = Mathf.Max(5, Mathf.RoundToInt(8 * s));
            foreach (var u in _game.World.Units)
            {
                if (u.Dead || u.Type.MaxHp <= 0 || u.Hp >= u.Type.MaxHp || u.Inside != null) continue;
                if (u.Type.IsBuilding && !u.Built) continue;
                if (!_game.World.AreAllies(u.Player, _game.Human) && _fog != null && !_fog.IsVisibleAt(u.X, u.Z)) continue;
                var y = _game.Map.Terrain.HeightAt(u.X, u.Z);
                float top = 2.2f;
                if (u.Type.IsBuilding)
                {
                    var r = 0f;
                    foreach (var (px, pz) in u.Type.BuilderPoints) r = Mathf.Max(r, Mathf.Sqrt(px * px + pz * pz));
                    top = 2.5f * (r > 0 ? r : 1.5f);
                }
                var p = cam.WorldToScreenPoint(new Vector3(u.X, y + top, u.Z));
                if (p.z <= 0 || p.x < -100 || p.x > Screen.width + 100 || p.y < -50 || p.y > Screen.height + 100) continue;
                var width = Mathf.Max(24, Mathf.RoundToInt((u.Type.IsBuilding ? 70 : 34) * s));
                var left = p.x - width * 0.5f;
                var bottom = Screen.height - p.y - 6f * s;   // IMGUI y grows downward
                FillRect(new Rect(left - border, bottom - height - border, width + 2 * border, height + 2 * border), new Color(0.05f, 0.05f, 0.05f, 0.95f));
                FillRect(new Rect(left, bottom - height, width, height), new Color(0.16f, 0.13f, 0.1f, 0.9f));
                var frac = Mathf.Clamp01(u.Hp / (float)u.Type.MaxHp);
                var perc = frac * 1.2f - 0.2f;
                var fill = perc >= 0.66f ? new Color(Mathf.Lerp(1, 0, (perc - 0.5f) * 2), 1, 0) : new Color(1, Mathf.Lerp(0, 1, perc * 2), 0);
                FillRect(new Rect(left, bottom - height, Mathf.Max(1, width * frac), height), fill);
            }
        }

        private static void FillRect(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private System.Collections.IEnumerator Shoot(string path)
        {
            // batch mode never reaches WaitForEndOfFrame, so render the camera into a texture ourselves
            yield return null;
            yield return null;
            var camera = Camera.main;
            var target = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
            camera.targetTexture = target;
            camera.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            var texture = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            texture.Apply();
            RenderTexture.active = previous;
            camera.targetTexture = null;
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Destroy(texture);
            target.Release();
        }

        private static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;   // Application.Quit does nothing in the editor's play mode
#else
            Application.Quit();
#endif
        }

        // ---- scripted screenshots (HUSSARS_SKIRMISH_OUT) ----

        private void Capture()
        {
            if (string.IsNullOrEmpty(_out) || ++_frames < 5) return;
            var minutes = _game.World.Time / 60;
            if (_shot < _shotsAtMinutes.Length && minutes >= _shotsAtMinutes[_shot])
            {
                var (sx, sz) = _game.Map.Starts[_shot == 0 ? _game.Human : Math.Min(1, _game.Players - 1)];
                var model = _rig.Model;
                model.X = model.TargetX = sx; model.Z = model.TargetZ = sz;
                model.LogDist = model.TargetLogDist = math.log(60);
                _rig.Apply(default, 0);
                StartCoroutine(Shoot(Path.Combine(_out!, $"skirmish_{_shot}.png")));
                Debug.Log($"[Hussars] skirmish screenshot {_shot} at {minutes:0.0} min: {_visuals.Count} visuals; {_status}");
                _shot++;
            }
            else if (_shot >= _shotsAtMinutes.Length && Time.frameCount % 30 == 0 && _frames > 60) { Debug.Log("[Hussars] skirmish capture done"); Quit(); }
        }
    }
}
