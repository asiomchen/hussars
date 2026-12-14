#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hussars.Formats;
using Hussars.Game.Cameras;
using Hussars.Game.Models;
using Hussars.Importer;
using Hussars.Sim.MapGen;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;

namespace Hussars.Game.Rendering
{
    /// <summary>Displays a saved mission's original terrain and unit formations. An output path makes it capture and quit.</summary>
    public sealed class LandscapeDemo : MonoBehaviour
    {
        private static readonly (string Name, float X, float Z, float Distance)[] DesertViews =
        {
            ("overview", 20, -20, 240),
            ("coast", -80, -120, 100),
            ("west_army", -90, -20, 100),
            ("east_army", 140, -120, 100),
            ("west_close", -90, -80, 35),
        };
        private static readonly (string Name, float X, float Z, float Distance)[] GreenViews =
        {
            ("overview", 0, 0, 230),
            ("west_army", -130, -120, 85),
            ("east_army", 110, -130, 85),
            ("mines", -120, 80, 65),
            ("forest_close", 80, 80, 35),
        };

        private const float UnitSight = 18, BuildingSight = 28; // tiles

        private RtsCameraController _rig = null!;
        private FogOfWar _fog = null!;
        private UnitSelection _selection = null!;
        private Minimap _minimap = null!;
        private bool _winter;
        private BattleEffects _effects = null!;
        private Hud _hud = null!;
        private readonly List<Vector3> _enemies = new List<Vector3>();
        private float _nextVolley;
        private readonly string? _focusType = Environment.GetEnvironmentVariable("HUSSARS_LANDSCAPE_FOCUS"); // debug: extra close-up of this object type
        private Vector3? _focus;
        private float _focusDistance = 18;
        private readonly string? _showcase = Environment.GetEnvironmentVariable("HUSSARS_LANDSCAPE_SHOWCASE"); // debug: put one building of this type on the grass and shoot it
        private readonly float _showcaseYaw = float.TryParse(Environment.GetEnvironmentVariable("HUSSARS_LANDSCAPE_SHOWCASE_YAW"), out var yaw) ? yaw : 0;
        private string? _shots;
        private float _next;
        private int _shot;
        private readonly List<float> _frames = new List<float>();
        private int _phase; // 0 warm-up, 1 measure, 2 capture
        private string _mapName = "";
        private (string Name, float X, float Z, float Distance)[] _views = DesertViews;

        private void Start()
        {
            Application.runInBackground = true;
            Screen.SetResolution(1920, 1080, FullScreenMode.Windowed);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var install = InstallLocator.Find() ?? throw new InvalidOperationException("Cossacks 3 install not found");
            var path = Environment.GetEnvironmentVariable("HUSSARS_LANDSCAPE_MAP")
                ?? Path.Combine(install.DataDir, "maps", "missions", "bonmis1.map");
            var winter = string.Equals(Environment.GetEnvironmentVariable("HUSSARS_LANDSCAPE_SEASON"), "Winter", StringComparison.OrdinalIgnoreCase);
            _winter = winter;
            MapTerrain map;
            IReadOnlyList<MapObject> objects;
            bool[]? water = null;
            if (path.StartsWith("random", StringComparison.OrdinalIgnoreCase))
            {
                var generated = GenerateRandomMap(install, path, winter);
                (map, objects, water) = (generated.Terrain, generated.Objects, generated.WaterTiles);
                _mapName = $"{path} ({Path.GetFileName(generated.Mask)})";
                var (p1, p2) = (generated.Starts[0], generated.Starts[generated.Starts.Count > 1 ? 1 : 0]);
                _views = new[]
                {
                    ("overview", 0f, 0f, map.Width * 0.72f),
                    ("p1_start", p1.X, p1.Z, 85f),
                    ("p2_start", p2.X, p2.Z, 85f),
                    ("p1_close", p1.X + 12, p1.Z + 12, 35f),
                };
            }
            else
            {
                _mapName = Path.GetFileName(path);
                if (_mapName.Equals("bonmis1.map", StringComparison.OrdinalIgnoreCase)) _views = GreenViews;
                var bytes = File.ReadAllBytes(path);
                map = MapTerrainReader.Read(bytes, Path.GetFileName(path));
                objects = MapTerrainReader.ReadObjects(bytes, Path.GetFileName(path));
            }
            MapLandscape.Build(map, install, winter ? "Winter" : "Summer");
            BuildWater(map, water);
            var builder = new ModelBuilder(ActorCatalog.Load(install, new List<string>())) { Winter = winter };
            _effects = new GameObject("Battle effects").AddComponent<BattleEffects>();
            _effects.Init(builder.Texture(Path.Combine(install.DataDir, "pfx", "textures", "musketflash.dds")));
            SetupCamera(map);
            _fog = gameObject.AddComponent<FogOfWar>();
            _fog.Init(map.Width, map.Height);
            _selection = _rig.gameObject.AddComponent<UnitSelection>();
            _minimap = _rig.gameObject.AddComponent<Minimap>();
            _minimap.Init(map.Width, map.Height);
            _hud = _rig.gameObject.AddComponent<Hud>();
            _hud.Selection = _selection;
            var (units, scenery, buildings, meshes) = SpawnObjects(objects, builder);
            if (!string.IsNullOrEmpty(_showcase)) SpawnShowcase(map, builder, install, _showcase!);
            _fog.Refresh();
            _hud.Population = _selection.Units.Count;
            Debug.Log($"[Hussars] fog: {_fog.Sources.Count} sources, {_selection.Units.Count} selectable units, {_fog.VisibleTiles} visible tiles");
            Debug.Log($"[Hussars] landscape {_mapName}: {map.Width}x{map.Height}, {objects.Count} saved objects; rendered {units} units, {scenery} scenery, {buildings} buildings, {meshes} meshes");
            foreach (var problem in builder.Problems.Take(15)) Debug.LogWarning("[Hussars] " + problem);
            _shots = Environment.GetEnvironmentVariable("HUSSARS_LANDSCAPE_OUT");
            if (!string.IsNullOrEmpty(_shots)) Directory.CreateDirectory(_shots);
            _next = Time.realtimeSinceStartup + 4;
        }

        /// <summary><c>random[:terrain[:players[:seed]]]</c>, e.g. <c>random:Islands:4:42</c>; terrain is a name or 0-8.</summary>
        private static GeneratedMap GenerateRandomMap(GameInstall install, string spec, bool winter)
        {
            var parts = spec.Split(':');
            var settings = new MapGenSettings { Winter = winter, Players = 2, TerrainType = 0, Seed = 1 };
            if (parts.Length > 1)
            {
                var named = Array.FindIndex(GeneratorData.TerrainTypeNames, n => n.Equals(parts[1], StringComparison.OrdinalIgnoreCase));
                settings.TerrainType = named >= 0 ? named : int.Parse(parts[1]);
            }
            if (parts.Length > 2) settings.Players = int.Parse(parts[2]);
            if (parts.Length > 3) settings.Seed = int.Parse(parts[3]);
            settings.PeasantTypes = new[] { "peaaus", "peaeng", "peapol", "pearus", "peasco", "peaspa", "peatur", "peaukr" };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var generated = MapGenerator.Generate(GeneratorData.Load(install.Root), settings);
            Debug.Log($"[Hussars] generated {spec}: mask {Path.GetFileName(generated.Mask)}, {generated.PatternCount} patterns, {generated.Objects.Count} objects in {watch.Elapsed.TotalSeconds:0.0}s");
            return generated;
        }

        /// <param name="waterTiles">Generated maps: tiles under the game's water fields. Elsewhere the water is clipped away, so dry hollows stay dry.</param>
        internal static void BuildWater(MapTerrain map, bool[]? waterTiles = null)
        {
            const float seaLevel = -0.25f;
            // Terrain height per map corner, so the water shader can tell how deep it is at every pixel.
            var heights = new Texture2D(map.Width + 1, map.Height + 1, TextureFormat.RFloat, false, linear: true)
            {
                name = "Terrain heights", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            };
            var data = new float[(map.Width + 1) * (map.Height + 1)];
            for (var z = 0; z <= map.Height; z++)
                for (var x = 0; x <= map.Width; x++)
                {
                    var h = map.CornerHeight(x, z);
                    if (waterTiles != null && !WetCorner(map, waterTiles, x, z)) h = Math.Max(h, seaLevel + 0.05f);
                    data[z * (map.Width + 1) + x] = h;
                }
            heights.SetPixelData(data, 0);
            heights.Apply(false, true);

            var water = GameObject.CreatePrimitive(PrimitiveType.Plane);
            water.name = "Sea level";
            UnityEngine.Object.Destroy(water.GetComponent<Collider>());
            water.transform.position = new Vector3(0, seaLevel, 0);
            water.transform.localScale = new Vector3(map.Width / 10f, 1, map.Height / 10f);
            var shader = Shader.Find("Hussars/Water")
                ?? throw new InvalidOperationException("Hussars/Water shader is missing from the player");
            var material = new Material(shader);
            material.SetTexture("_HeightTex", heights);
            material.SetFloat("_SeaLevel", seaLevel);
            material.SetVector("_MapRect", new Vector4(map.Width * 0.5f, map.Height * 0.5f, map.Width + 1, map.Height + 1));
            water.GetComponent<MeshRenderer>().sharedMaterial = material;
            water.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static bool WetCorner(MapTerrain map, bool[] waterTiles, int x, int z)
        {
            for (var tz = z - 1; tz <= z; tz++)
                for (var tx = x - 1; tx <= x; tx++)
                    if (tx >= 0 && tz >= 0 && tx < map.Width && tz < map.Height && waterTiles[tz * map.Width + tx]) return true;
            return false;
        }

        private (int Units, int Scenery, int Buildings, int Meshes) SpawnObjects(IReadOnlyList<MapObject> objects, ModelBuilder builder)
        {
            var em = World.DefaultGameObjectInjectionWorld.EntityManager;
            var renderedUnits = 0;
            var renderedScenery = 0;
            var renderedBuildings = 0;
            var renderedMeshes = 0;
            var skipped = new List<string>();
            var rng = new Unity.Mathematics.Random(42);
            foreach (var group in objects.Where(o => o.Category == "units" || o.Category == "env" || o.Category == "buildings").GroupBy(o => o.Type))
            {
                var actor = builder.BuildGpu(group.Key);
                if (actor == null)
                {
                    skipped.Add($"{group.Key} ({group.Count()})");
                    continue;
                }
                var placed = group.ToArray();
                if (Environment.GetEnvironmentVariable("HUSSARS_LANDSCAPE_DEBUG") != null && (group.First().Category == "buildings" || placed.Length > 100))
                {
                    var t = actor.Material.mainTexture as Texture2D;
                    Debug.Log($"[Hussars] type {group.Key} x{placed.Length}: material {actor.Material.name} texture {(t == null ? "none" : $"{t.name} {t.width}x{t.height} mips {t.mipmapCount} fmt {t.format}")} alphaTest {actor.Material.GetFloat("_AlphaTest")} cull {actor.Material.GetFloat("_Cull")}; mesh {actor.Mesh.name} {actor.Mesh.vertexCount}v; attached [{string.Join(", ", actor.Attached.Select(a => $"{a.Sid}/{a.Material.name}/{a.Mesh.vertexCount}v"))}]");
                }
                foreach (var item in placed)
                {
                    if (item.Type == _focusType && _focus == null) _focus = new Vector3(item.X, item.Y, item.Z);
                    var mine = item.Owner == "player0";
                    var position = new Vector3(item.X, item.Y, item.Z);
                    if (item.Category == "units")
                    {
                        renderedUnits++;
                        if (!mine) _enemies.Add(position);
                        if (mine) { _selection.Units.Add(position); _selection.Types.Add(item.Type); _minimap.Units.Add(position); _fog.Sources.Add((position, UnitSight)); }
                    }
                    else if (item.Category == "env") renderedScenery++;
                    else
                    {
                        renderedBuildings++;
                        if (mine) _fog.Sources.Add((position, BuildingSight));
                    }
                }
                foreach (var mesh in new[] { actor }.Concat(actor.Attached))
                {
                    var prototype = UnitInstancing.CreatePrototype(em, mesh);
                    var entities = new NativeArray<Entity>(placed.Length, Allocator.Temp);
                    em.Instantiate(prototype, entities);
                    em.DestroyEntity(prototype);
                    for (var i = 0; i < placed.Length; i++)
                    {
                        var item = placed[i];
                        var color = item.Category == "env" ? new float4(1, 1, 1, 1)
                            : item.Owner == "player0" ? new float4(0.2f, 0.4f, 0.95f, 1)
                            : new float4(0.95f, 0.2f, 0.15f, 1);
                        var position = new float3(item.X, item.Y, item.Z);
                        var rotation = math.normalizesafe(new quaternion(0, item.RotationY, 0, item.RotationW));
                        var scale = math.max(0.01f, item.ScaleX);
                        em.SetComponentData(entities[i], new LocalToWorld { Value = float4x4.TRS(position, rotation, scale) });
                        em.SetComponentData(entities[i], new AnimParams { Value = UnitInstancing.Anim(mesh, "idle", rng.NextFloat(0, mesh.FrameCount)) });
                        color.w = mesh.Material.GetColor("_PlayerColor").a;
                        em.SetComponentData(entities[i], new PlayerColorParam { Value = color });
                    }
                    entities.Dispose();
                    renderedMeshes += placed.Length;
                }
            }
            if (skipped.Count > 0)
                Debug.LogWarning($"[Hussars] skipped {skipped.Count} object types: {string.Join(", ", skipped)}");
            return (renderedUnits, renderedScenery, renderedBuildings, renderedMeshes);
        }

        /// <summary>
        /// Debug: buildings of the given types (comma separated) in a row beside the player's army, at the scale and facing their
        /// <c>.prop</c> files give by default, for comparing against reference frames. <c>HUSSARS_LANDSCAPE_SHOWCASE_YAW</c> overrides the facing.
        /// </summary>
        private void SpawnShowcase(MapTerrain map, ModelBuilder builder, GameInstall install, string types)
        {
            var sum = Vector3.zero;
            foreach (var unit in _selection.Units) sum += unit;
            var origin = sum / Mathf.Max(1, _selection.Units.Count) + new Vector3(30, 0, 0);
            var em = World.DefaultGameObjectInjectionWorld.EntityManager;
            var list = types.Split(',', StringSplitOptions.RemoveEmptyEntries);
            for (var n = 0; n < list.Length; n++)
            {
                var type = list[n].Trim();
                var actor = builder.BuildGpu(type);
                if (actor == null) { Debug.LogWarning($"[Hussars] showcase: no model for {type}"); continue; }
                var prop = Path.Combine(install.DataDir, "objects", "buildings", type + ".prop");
                var text = File.Exists(prop) ? File.ReadAllText(prop) : "";
                var scale = float.TryParse(System.Text.RegularExpressions.Regex.Match(text, @"DefaultScale\.X\s*=\s*([\d.]+)").Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sc) ? sc : 0.5f;
                var yaw = float.TryParse(System.Text.RegularExpressions.Regex.Match(text, @"DefaultRollAngle\s*=\s*([\d.]+)").Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var roll) ? roll : 0;
                if (Environment.GetEnvironmentVariable("HUSSARS_LANDSCAPE_SHOWCASE_YAW") != null) yaw = _showcaseYaw;
                var at = origin + new Vector3(n * 16, 0, 0);
                at.y = map.HeightAt(at.x, at.z);
                foreach (var mesh in new[] { actor }.Concat(actor.Attached))
                {
                    var entity = em.Instantiate(UnitInstancing.CreatePrototype(em, mesh));
                    em.SetComponentData(entity, new LocalToWorld { Value = float4x4.TRS(at, quaternion.RotateY(math.radians(yaw)), scale) });
                    em.SetComponentData(entity, new AnimParams { Value = UnitInstancing.Anim(mesh, "idle", 0) });
                    em.SetComponentData(entity, new PlayerColorParam { Value = new float4(0.2f, 0.4f, 0.95f, mesh.Material.GetColor("_PlayerColor").a) });
                }
                Debug.Log($"[Hussars] showcase {type} at {at}, scale {scale}, yaw {yaw}, {actor.Mesh.vertexCount} vertices");
            }
            var centre = origin + new Vector3((list.Length - 1) * 8, 0, 0);
            _focus = centre;
            _focusDistance = 30 + 12 * list.Length;
        }

        private void SetupCamera(MapTerrain map)
        {
            var go = new GameObject("RTS Camera", typeof(Camera), typeof(AudioListener));
            go.tag = "MainCamera";
            var cam = go.GetComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.58f, 0.69f, 0.78f);
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = Math.Max(700, map.Width * 1.6f);
            _rig = go.AddComponent<RtsCameraController>();
            _rig.UseGameConfig = false;
            _rig.Settings.MinDistance = 15;
            _rig.Settings.MaxDistance = Math.Max(280, map.Width * 0.8f);
            _rig.Settings.MinX = -map.Width * 0.5f;
            _rig.Settings.MaxX = map.Width * 0.5f;
            _rig.Settings.MinZ = -map.Height * 0.5f;
            _rig.Settings.MaxZ = map.Height * 0.5f;
            _rig.StartFocus = new Vector2(_views[0].X, _views[0].Z);
            _rig.StartDistance = _views[0].Distance;
            _rig.Init();

            GameLook.AddSun();
            GameLook.AddPostProcessing(cam, _winter);
        }

        /// <summary>Camera focus on the middle of the player's own units.</summary>
        private (string Name, float X, float Z, float Distance) OwnArmyView(float distance)
        {
            var sum = Vector3.zero;
            foreach (var unit in _selection.Units) sum += unit;
            var centre = sum / Mathf.Max(1, _selection.Units.Count);
            return ("own", centre.x, centre.z, distance);
        }

        /// <summary>Demo only: a few of the player's units fire toward the enemy now and then, so the effects can be seen.</summary>
        private void Volley(bool all = false)
        {
            if (!all && Time.time < _nextVolley || _selection.Units.Count == 0) return;
            _nextVolley = Time.time + 0.3f;
            var enemy = Vector3.zero;
            foreach (var e in _enemies) enemy += e;
            if (_enemies.Count > 0) enemy /= _enemies.Count;
            for (var i = 0; i < (all ? _selection.Units.Count : 8); i++)
            {
                var unit = _selection.Units[all ? i : UnityEngine.Random.Range(0, _selection.Units.Count)];
                var toward = _enemies.Count > 0 ? enemy - unit : Vector3.forward;
                toward += new Vector3(UnityEngine.Random.Range(-8f, 8f), 0, UnityEngine.Random.Range(-8f, 8f));
                _effects.Fire(unit + Vector3.up * 1.1f, toward);
            }
        }

        private void Update()
        {
            Volley();
            if (string.IsNullOrEmpty(_shots) || Time.realtimeSinceStartup < _next) return;
            if (_phase == 0)
            {
                _phase = 1;
                _next = Time.realtimeSinceStartup + 5;
                return;
            }
            if (_phase == 1)
            {
                _frames.Sort();
                var avg = _frames.Average();
                var result = $"{_mapName} landscape: {_frames.Count} frames in 5s; avg {avg:F2} ms ({1000f / avg:F1} fps), p95 {_frames[(int)(_frames.Count * 0.95f)]:F2} ms, p99 {_frames[(int)(_frames.Count * 0.99f)]:F2} ms; {Screen.width}x{Screen.height}, {SystemInfo.graphicsDeviceName}";
                File.WriteAllText(Path.Combine(_shots, "result.txt"), result + Environment.NewLine);
                Debug.Log("[Hussars] " + result);
                _phase = 2;
                _fog.Enabled = false; // the scenery views show everything; fog and selection get their own shots below
                _next = Time.realtimeSinceStartup + 0.2f;
                return;
            }
            var extra = _shot - _views.Length; // 0 = fog overview, 1 = selected army under fog
            if (extra >= (_focus == null ? 2 : 3)) { Application.Quit(); return; }
            var view = extra < 0 ? _views[_shot] : extra == 2 ? (Name: "focus", X: _focus!.Value.x, Z: _focus.Value.z, Distance: _focusDistance) : OwnArmyView(extra == 0 ? 200 : 45);
            var name = extra < 0 ? view.Name : extra == 0 ? "fog" : extra == 1 ? "selection" : "focus";
            _shot++;
            if (extra >= 0) { _fog.Refresh(); _fog.Enabled = extra < 2; }
            if (extra == 1) _selection.SelectInRect(new Rect(0, 0, Screen.width, Screen.height), false);
            if (extra == 1) Volley(all: true); // the flashes last about a tenth of a second, so fire right before the capture
            var model = _rig.Model;
            model.X = model.TargetX = view.X;
            model.Z = model.TargetZ = view.Z;
            model.LogDist = model.TargetLogDist = math.log(view.Distance);
            _rig.Apply(default, 0);
            ScreenCapture.CaptureScreenshot(Path.Combine(_shots, name + ".png"));
            _next = Time.realtimeSinceStartup + 0.9f;
        }

        private void LateUpdate()
        {
            if (_phase == 1 && Time.realtimeSinceStartup < _next)
                _frames.Add(Time.unscaledDeltaTime * 1000f);
        }
    }
}
