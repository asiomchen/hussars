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
            public UnitActivity Last = (UnitActivity)(-1);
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
        private static readonly float4[] PlayerColours =
        {
            new float4(0.2f, 0.4f, 0.95f, 1), new float4(0.95f, 0.2f, 0.15f, 1), new float4(0.2f, 0.8f, 0.3f, 1), new float4(0.95f, 0.85f, 0.2f, 1),
            new float4(0.7f, 0.3f, 0.9f, 1), new float4(0.2f, 0.85f, 0.85f, 1), new float4(0.95f, 0.55f, 0.15f, 1), new float4(0.85f, 0.85f, 0.85f, 1),
        };

        private GameInstall _install = null!;
        private SkirmishSession _game = null!;
        private ModelBuilder _builder = null!;
        private EntityManager _em;
        private readonly Dictionary<string, Prototype> _prototypes = new Dictionary<string, Prototype>();
        private readonly Dictionary<Unit, Visual> _visuals = new Dictionary<Unit, Visual>();
        private readonly Dictionary<(int, int), List<Entity>> _scenery = new Dictionary<(int, int), List<Entity>>();
        private readonly HashSet<ResourceNode> _gone = new HashSet<ResourceNode>();
        private readonly List<Unit> _drop = new List<Unit>();
        private RtsCameraController _rig = null!;
        private Hud _hud = null!;
        private SkirmishInput _input = null!;
        private FogOfWar _fog = null!;
        private Minimap _minimap = null!;
        private float _fogNext;
        private string? _out;
        private float[] _shotsAtMinutes = { 1, 3, 6 };
        private int _shot;
        private int _frames;
        private string _status = "";
        private bool _ready;
        private readonly HashSet<string> _missing = new HashSet<string>();

        private void Start()
        {
            Application.runInBackground = true;
            Screen.SetResolution(1600, 900, FullScreenMode.Windowed);
            _install = InstallLocator.Find() ?? throw new InvalidOperationException("Cossacks 3 install not found");
            var spec = (Environment.GetEnvironmentVariable("HUSSARS_SKIRMISH") ?? "Land:2:1").Split(':');
            var options = new SkirmishOptions
            {
                Terrain = spec.Length > 0 && spec[0].Length > 0 ? spec[0] : "Land",
                Players = spec.Length > 1 ? int.Parse(spec[1]) : 2,
                Seed = spec.Length > 2 ? int.Parse(spec[2]) : 1,
            };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            _game = SkirmishSession.Create(_install, GameImporter.Import(_install), options);
            if (float.TryParse(Environment.GetEnvironmentVariable("HUSSARS_SKIRMISH_SPEED"), out var speed)) _game.Speed = speed;
            _out = Environment.GetEnvironmentVariable("HUSSARS_SKIRMISH_OUT");
            if (!string.IsNullOrEmpty(_out)) Directory.CreateDirectory(_out!);
            var map = _game.Map.Terrain;
            Debug.Log($"[Hussars] skirmish {options.Terrain} {map.Width}x{map.Height}, {options.Players} players, seed {options.Seed}: set up in {watch.Elapsed.TotalSeconds:0.0}s");

            MapLandscape.Build(map, _install, "Summer");
            LandscapeDemo.BuildWater(map, _game.Map.WaterTiles);
            _builder = new ModelBuilder(ActorCatalog.Load(_install, new List<string>()));
            _em = Unity.Entities.World.DefaultGameObjectInjectionWorld.EntityManager;
            SetupCamera(map);
            _fog = gameObject.AddComponent<FogOfWar>();
            _fog.Init(map.Width, map.Height);
            _fog.AutoRefresh = false;   // the skirmish fills Sources from the human player's units each 0.1 s
            _minimap = _rig.gameObject.AddComponent<Minimap>();
            _minimap.Init(map.Width, map.Height);
            var pc = PlayerColours[_game.Human % PlayerColours.Length];
            _minimap.FrameColor = new Color(pc.x, pc.y, pc.z, 1);
            DrawScenery();
            Debug.Log($"[Hussars] skirmish drawn: {_scenery.Sum(s => s.Value.Count)} scenery entities");
            _ready = true;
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
            _rig.Settings.MinDistance = 15;
            _rig.Settings.MaxDistance = Math.Max(280, map.Width * 0.8f);
            _rig.Settings.MinX = -map.Width * 0.5f; _rig.Settings.MaxX = map.Width * 0.5f;
            _rig.Settings.MinZ = -map.Height * 0.5f; _rig.Settings.MaxZ = map.Height * 0.5f;
            var (sx, sz) = _game.Map.Starts[_shot == 0 ? _game.Human : 1 - _game.Human];
            _rig.StartFocus = new Vector2(sx, sz);
            _rig.StartDistance = 60;
            _rig.Init();
            GameLook.AddSun();
            GameLook.AddPostProcessing(cam, false);
            _hud = go.AddComponent<Hud>();
            _input = go.AddComponent<SkirmishInput>();
            var icons = UiIcons.Load(_install);
            _input.Init(_game, cam, icons);
            _hud.ResourceIcon = t => icons.Resource(t, out var ic) ? ic : (UiIcons.Icon?)null;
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
        private (float Scale, float Yaw) ScaleAndYaw(string sid, bool building)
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
            float Read(string key, float fallback) =>
                float.TryParse(Regex.Match(text, key + @"\s*=\s*(-?[\d.]+)").Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
            return (Read(@"DefaultScale\.X", building ? 0.5f : 1f), Read("DefaultRollAngle", 0));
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
                    var colour = item.Category == "env" ? new float4(1, 1, 1, 1) : PlayerColours[0];
                    var entities = new List<Entity>();
                    for (var i = 0; i < p.Entities.Length; i++)
                    {
                        var mesh = i == 0 ? p.Actor : p.Actor.Attached[i - 1];
                        var e = _em.Instantiate(p.Entities[i]);
                        _em.SetComponentData(e, new LocalToWorld { Value = float4x4.TRS(new float3(item.X, item.Y, item.Z), rotation, scale) });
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

        private static (int, int) Key(float x, float z) => ((int)Math.Round(x * 50), (int)Math.Round(z * 50));

        // ---- each frame ----

        private void Update()
        {
            if (!_ready) return;
            _game.Advance(Time.deltaTime);
            UpdateFog();
            SyncVisuals();
            HideGoneResources();
            UpdateGhost();
            UpdateHud();
            UpdateMinimapData();
            Capture();
        }

        /// <summary>Human player's fog sources: living, built objects within sight radius floor(20 + 4 * vision).</summary>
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

        /// <summary>Minimap dots: the player's own units plus enemies currently in sight, in player colours.</summary>
        private void UpdateMinimapData()
        {
            if (_minimap == null) return;
            _minimap.Units.Clear();
            _minimap.UnitColours.Clear();
            foreach (var u in _game.World.Units)
            {
                if (u.Dead) continue;
                if (u.Player != _game.Human && _fog != null && !_fog.IsVisibleAt(u.X, u.Z)) continue;
                _minimap.Units.Add(new Vector3(u.X, 0, u.Z));
                var pc = PlayerColours[u.Player % PlayerColours.Length];
                _minimap.UnitColours.Add(new Color(pc.x, pc.y, pc.z, 1));
            }
        }

        private void SyncVisuals()
        {
            var map = _game.Map.Terrain;
            foreach (var u in _game.World.Units)
            {
                // enemies under fog are not drawn (and come back when sight reaches them again)
                if (u.Player != _game.Human && _fog != null && !_fog.IsVisibleAt(u.X, u.Z))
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
                    var colour = PlayerColours[u.Player % PlayerColours.Length];
                    v = new Visual { Unit = u, Actor = p.Actor, Scale = p.Scale, BaseYaw = p.BaseYaw, Stage = stage };
                    v.Yaw = Yaw(v);
                    v.Entities = Spawn(p, Position(map, u), v.Yaw, v.Scale, colour, UnityEngine.Random.value * p.Actor.FrameCount);
                    _visuals[u] = v;
                }
                if (v.Entities.Length == 0) continue;
                if (u.Dead && v.RemoveAt == 0) v.RemoveAt = Time.time + CorpseSeconds;
                var activity = u.Activity;
                Smooth(v);
                for (var i = 0; i < v.Entities.Length; i++)
                {
                    var mesh = i == 0 ? v.Actor : v.Actor.Attached[i - 1];
                    _em.SetComponentData(v.Entities[i], new LocalToWorld { Value = float4x4.TRS(Position(map, u), quaternion.RotateY(math.radians(v.Yaw)), v.Scale) });
                    if (activity != v.Last) _em.SetComponentData(v.Entities[i], new AnimParams { Value = UnitInstancing.Anim(mesh, ClipFor(mesh, u, activity), UnityEngine.Random.value * mesh.FrameCount) });
                }
                v.Last = activity;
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
                UnitActivity.Work => "work",
                UnitActivity.Dead => "death",
                _ => "idle",
            };
            if (mesh.Clips.ContainsKey(want)) return want;
            if (activity == UnitActivity.Attack) { foreach (var name in new[] { "attack0", "attack1", "attack2" }) if (mesh.Clips.ContainsKey(name)) return name; }
            if (activity == UnitActivity.Work) { foreach (var name in new[] { "workwood", "work1", "construct" }) if (mesh.Clips.ContainsKey(name)) return name; }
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
                    if (p.Actor != null) _ghost = Spawn(p, float3.zero, p.BaseYaw, p.Scale, PlayerColours[_game.Human % PlayerColours.Length], 0);
                }
            }
            if (placing == null || _ghost.Length == 0) return;
            var proto = GhostPrototype(placing.Sid, _input.GhostValid);
            var at = _input.GhostAt;
            var pos = new Vector3(at.x, _game.Map.Terrain.HeightAt(at.x, at.y), at.y);
            foreach (var e in _ghost) _em.SetComponentData(e, new LocalToWorld { Value = float4x4.TRS(pos, quaternion.RotateY(math.radians(proto.BaseYaw)), proto.Scale) });
        }

        private void HideGoneResources()
        {
            foreach (var r in _game.World.Resources)
            {
                if (!r.Gone || r.IsField || !_gone.Add(r)) continue;
                if (_scenery.TryGetValue(Key(r.X, r.Z), out var list)) { foreach (var e in list) _em.DestroyEntity(e); list.Clear(); }
            }
        }

        private void UpdateHud()
        {
            var pl = _game.World.Player(_game.Human);
            // the bar shows wood, food, stone, gold, iron, coal
            _hud.Resources[0] = pl.Res[PlayerState.Wood]; _hud.Resources[1] = pl.Res[PlayerState.Food]; _hud.Resources[2] = pl.Res[PlayerState.Stone];
            _hud.Resources[3] = pl.Res[PlayerState.Gold]; _hud.Resources[4] = pl.Res[PlayerState.Iron]; _hud.Resources[5] = pl.Res[PlayerState.Coal];
            _hud.Population = pl.FarmUsed;
            _hud.PopulationCap = pl.Farm;
            var alive = _game.World.Units.Count(u => u.Player == _game.Human && !u.Dead && !u.Type.IsBuilding);
            _status = $"{(int)(_game.World.Time / 60):00}:{(int)(_game.World.Time % 60):00}  x{_game.Speed:0.#}  {alive} units  {_game.State}";
        }

        private void OnGUI()
        {
            GUI.Label(new Rect(Screen.width - 330, Screen.height - 28, 320, 24), _status);
            if (_game == null || _game.State == SkirmishState.Playing) return;
            var box = new Rect(Screen.width / 2f - 160, Screen.height / 2f - 70, 320, 140);
            GUI.Box(box, "");
            var big = new GUIStyle(GUI.skin.label) { fontSize = 32, alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
            GUI.Label(new Rect(box.x, box.y + 10, box.width, 60), _game.State == SkirmishState.Won ? "Victory!" : "Defeat", big);
            if (GUI.Button(new Rect(box.x + 60, box.y + 85, 200, 36), "New game")) UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex < 0 ? 0 : UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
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
                var (sx, sz) = _game.Map.Starts[_shot == 0 ? _game.Human : 1 - _game.Human];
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
