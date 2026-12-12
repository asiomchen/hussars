#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Hussars.Game.Models;
using Hussars.Game.Rendering;
using Hussars.Importer;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hussars.Game.Bench
{
    /// <summary>A unit walking along +Z, wrapping at the edge of the field.</summary>
    public struct Walker : IComponentData { public float3 Position; public float Speed; }

    [BurstCompile]
    public partial struct WalkSystem : ISystem
    {
        public const float FieldDepth = 260f;

        [BurstCompile]
        public void OnUpdate(ref SystemState state) => new WalkJob { Dt = SystemAPI.Time.DeltaTime }.ScheduleParallel();
    }

    [BurstCompile]
    public partial struct WalkJob : IJobEntity
    {
        public float Dt;

        public void Execute(ref LocalToWorld l2w, ref Walker w)
        {
            w.Position.z += w.Speed * Dt;
            if (w.Position.z > WalkSystem.FieldDepth * 0.5f) w.Position.z -= WalkSystem.FieldDepth;
            // The models face -Z in Unity axes (docs/formats/oss.md open question, seen in the P2 previews), so turn them round to walk forward.
            l2w.Value = float4x4.TRS(w.Position, quaternion.RotateY(math.PI), 1f);
        }
    }

    /// <summary>
    /// P3 exit benchmark: 10,000 animated units (mixed types, riders with horses) on a plane, RTS camera, frame times
    /// logged to a file, screenshots, then quit. Built and run by tools/bench_units.sh. Settings by environment:
    /// HUSSARS_BENCH_UNITS (10000), HUSSARS_BENCH_BUILDINGS (300; a synthetic city of real building types on a lattice across the army's field, 0 = none),
    /// HUSSARS_BENCH_SECONDS (10), HUSSARS_BENCH_VSYNC (1 = vsync on), HUSSARS_BENCH_SHADOWS (0 = sun shadows off), HUSSARS_BENCH_OUT (result file), HUSSARS_BENCH_SHOTS (dir).
    /// </summary>
    public sealed class UnitBench : MonoBehaviour
    {
        // Unit types and their share of the army. Riders bring a horse each (a second instance).
        private static readonly (string Sid, int Weight)[] Mix =
        {
            ("hussar", 20), ("musketeeraus", 25), ("peaaus", 20), ("archer", 15), ("cuirassier", 10), ("dragoon", 10),
        };
        private static readonly Color[] Players =
        {
            new Color(0.15f, 0.35f, 0.95f), new Color(0.9f, 0.15f, 0.15f), new Color(0.95f, 0.8f, 0.1f), new Color(0.2f, 0.75f, 0.3f),
        };
        private const float Spacing = 2.2f;
        private const float BuildingScale = 0.5f; // buildings' default scale in their .prop files is about 0.48 (polcen)
        private const float WarmupSeconds = 4f;

        // Views: an RTS camera that sees roughly the middle half of the army, the whole army at once, and a close-up (not timed).
        private static readonly (string Name, Vector3 Position, Vector3 Target, bool Timed)[] Views =
        {
            ("rts", new Vector3(0, 84, -70), Vector3.zero, true),
            ("wide", new Vector3(0, 253, -212), Vector3.zero, true),
            ("closeup", new Vector3(-6, 3.5f, -16), new Vector3(-6, 1, 0), false),
        };

        private readonly List<float> _frames = new List<float>();
        // Per frame: total, CPU main thread, CPU render thread, GPU (ms), from FrameTimingManager; used to tell what the slow frames wait on.
        private readonly List<(float Total, float Main, float Render, float Gpu)> _timings = new List<(float, float, float, float)>();
        private readonly FrameTiming[] _latest = new FrameTiming[1];
        private readonly StringBuilder _log = new StringBuilder();
        private Camera _camera = null!;
        private Light _sun = null!;
        private float _seconds = 10f;
        private int _units, _instances, _buildings, _buildingInstances;
        private IReadOnlyDictionary<string, ObjectVisual> _catalog = null!;
        private float _start, _viewStart, _nextShot;
        private string _shots = "";
        private int _view = -1; // -1 warm up
        private int _shotCount;

        private void Start()
        {
            Screen.SetResolution(1920, 1080, FullScreenMode.Windowed);
            QualitySettings.vSyncCount = Environment.GetEnvironmentVariable("HUSSARS_BENCH_VSYNC") == "1" ? 1 : 0; // vsync on shows what a player sees at the display's refresh rate
            Application.targetFrameRate = -1;
            _seconds = float.Parse(Environment.GetEnvironmentVariable("HUSSARS_BENCH_SECONDS") ?? "10");
            _units = int.Parse(Environment.GetEnvironmentVariable("HUSSARS_BENCH_UNITS") ?? "10000");
            _buildings = int.Parse(Environment.GetEnvironmentVariable("HUSSARS_BENCH_BUILDINGS") ?? "300");
            _shots = Environment.GetEnvironmentVariable("HUSSARS_BENCH_SHOTS") ?? Path.Combine(Application.persistentDataPath, "shots");
            Directory.CreateDirectory(_shots);

            var install = InstallLocator.Find() ?? throw new InvalidOperationException("Cossacks 3 install not found (set COSSACKS3_PATH)");
            var problems = new List<string>();
            _catalog = ActorCatalog.Load(install, problems);
            var builder = new ModelBuilder(_catalog);
            SetUpScene(builder);
            Spawn(builder);
            SpawnCity(builder);
            foreach (var p in builder.Problems) Log("problem: " + p);
            _start = Time.realtimeSinceStartup;
        }

        private void SetUpScene(ModelBuilder builder)
        {
            _camera = new GameObject("Camera").AddComponent<Camera>();
            _camera.tag = "MainCamera";
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0.55f, 0.62f, 0.7f);
            _camera.fieldOfView = 40;
            _camera.nearClipPlane = 1;
            _camera.farClipPlane = 600;

            var sun = _sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = Environment.GetEnvironmentVariable("HUSSARS_BENCH_SHADOWS") == "0" ? LightShadows.None : LightShadows.Hard;
            sun.transform.rotation = Quaternion.Euler(50, -30, 0);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.47f, 0.5f);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            Destroy(ground.GetComponent<Collider>());
            ground.transform.localScale = new Vector3(60, 1, 60);
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            texture.SetPixel(0, 0, new Color(0.38f, 0.5f, 0.28f, 0));
            texture.Apply();
            var material = new Material(Shader.Find("Hussars/Actor")) { mainTexture = texture };
            material.SetTexture("_BaseMap", texture);
            ground.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private void Spawn(ModelBuilder builder)
        {
            var em = World.DefaultGameObjectInjectionWorld.EntityManager;
            var types = new List<(GpuActor Actor, int Weight)>();
            foreach (var (sid, weight) in Mix)
            {
                var actor = builder.BuildGpu(sid);
                if (actor == null) continue;
                types.Add((actor, weight));
                Log($"type {sid}: {actor.Mesh.vertexCount} verts, {actor.FrameCount} frames, clips [{string.Join(", ", actor.Clips.Keys)}], attached [{string.Join(", ", actor.Attached.Select(a => a.Sid))}]");
            }
            if (types.Count == 0) throw new InvalidOperationException("no unit types could be built");

            var rng = new Unity.Mathematics.Random(12345);
            var totalWeight = types.Sum(t => t.Weight);
            var perType = new int[types.Count];
            var typeOf = new int[_units];
            for (var i = 0; i < _units; i++)
            {
                var pick = rng.NextInt(totalWeight);
                var t = 0;
                while (pick >= types[t].Weight) pick -= types[t++].Weight;
                typeOf[i] = t;
                perType[t]++;
            }

            // Prototypes: the unit and each attached mesh; instantiate per type, fill from the grid cell of each unit.
            var cursor = new int[types.Count];
            var entities = new NativeArray<Entity>[types.Count][];
            for (var t = 0; t < types.Count; t++)
            {
                var meshes = new[] { types[t].Actor }.Concat(types[t].Actor.Attached).ToArray();
                entities[t] = new NativeArray<Entity>[meshes.Length];
                for (var m = 0; m < meshes.Length; m++)
                {
                    var proto = UnitInstancing.CreatePrototype(em, meshes[m]);
                    em.AddComponent<Walker>(proto);
                    entities[t][m] = new NativeArray<Entity>(perType[t], Allocator.Temp);
                    em.Instantiate(proto, entities[t][m]);
                    em.DestroyEntity(proto);
                    _instances += perType[t];
                }
            }

            var cols = (int)math.ceil(math.sqrt(_units));
            for (var i = 0; i < _units; i++)
            {
                var t = typeOf[i];
                var k = cursor[t]++;
                var pos = new float3((i % cols - cols * 0.5f) * Spacing, 0, (i / cols - cols * 0.5f) * Spacing);
                var color = Players[rng.NextInt(Players.Length)];
                var phase = rng.NextFloat(0, types[t].Actor.FrameCount);
                var speed = rng.NextFloat(1.2f, 1.8f);
                var meshes = new[] { types[t].Actor }.Concat(types[t].Actor.Attached).ToArray();
                for (var m = 0; m < meshes.Length; m++)
                {
                    var e = entities[t][m][k];
                    em.SetComponentData(e, new Walker { Position = pos, Speed = speed });
                    em.SetComponentData(e, new LocalToWorld { Value = float4x4.TRS(pos, quaternion.RotateY(math.PI), 1f) });
                    var anim = UnitInstancing.Anim(types[t].Actor, "walk", phase);
                    em.SetComponentData(e, new AnimParams { Value = anim });
                    em.SetComponentData(e, new PlayerColorParam { Value = new float4(color.r, color.g, color.b, meshes[m].Material.GetColor("_PlayerColor").a) });
                }
            }
            foreach (var a in entities.SelectMany(a => a)) a.Dispose();
            Log($"spawned {_units} units, {_instances} instances, {cols}x{cols} grid");
        }

        /// <summary>
        /// A synthetic city: <see cref="_buildings"/> finished buildings, cycling through every real building type the catalog has
        /// (attach children come along), on a square lattice over the army's field with random facing and player colour.
        /// Units walk through them: there is no collision, this only loads the renderer like a built-up base does.
        /// </summary>
        private void SpawnCity(ModelBuilder builder)
        {
            if (_buildings <= 0) return;
            var em = World.DefaultGameObjectInjectionWorld.EntityManager;
            var types = new List<GpuActor>();
            // Main building actors only: 7 mesh slots (base, 4 stages, 2 death), not the 'a' scaffold children, walls or helpers.
            foreach (var visual in _catalog.Values.Where(v => v.Category == "buildings" && v.Meshes.Count == 7)
                         .Where(v => !(v.Sid.EndsWith("a") && _catalog.ContainsKey(v.Sid.Substring(0, v.Sid.Length - 1)))).OrderBy(v => v.Sid, StringComparer.Ordinal))
            {
                var actor = builder.BuildGpu(visual.Sid);
                if (actor != null) types.Add(actor);
            }
            if (types.Count == 0) { Log("city: no building types could be built"); return; }

            var rng = new Unity.Mathematics.Random(777);
            var cols = (int)math.ceil(math.sqrt(_buildings));
            var cell = math.sqrt((float)_units) * Spacing / cols; // the lattice covers the army's field
            var perType = new int[types.Count];
            for (var i = 0; i < _buildings; i++) perType[i % types.Count]++;
            var cursor = new int[types.Count];
            for (var t = 0; t < types.Count; t++)
            {
                if (perType[t] == 0) continue;
                var meshes = new[] { types[t] }.Concat(types[t].Attached).ToArray();
                var entities = new NativeArray<Entity>[meshes.Length];
                for (var m = 0; m < meshes.Length; m++)
                {
                    var proto = UnitInstancing.CreatePrototype(em, meshes[m]);
                    entities[m] = new NativeArray<Entity>(perType[t], Allocator.Temp);
                    em.Instantiate(proto, entities[m]);
                    em.DestroyEntity(proto);
                    _buildingInstances += perType[t];
                }
                for (var i = t; i < _buildings; i += types.Count)
                {
                    var k = cursor[t]++;
                    var pos = new float3((i % cols - cols * 0.5f + 0.5f) * cell, 0, (i / cols - cols * 0.5f + 0.5f) * cell);
                    var rotation = quaternion.RotateY(math.radians(90f * rng.NextInt(4)));
                    var color = Players[rng.NextInt(Players.Length)];
                    for (var m = 0; m < meshes.Length; m++)
                    {
                        em.SetComponentData(entities[m][k], new LocalToWorld { Value = float4x4.TRS(pos, rotation, BuildingScale) });
                        em.SetComponentData(entities[m][k], new PlayerColorParam { Value = new float4(color.r, color.g, color.b, meshes[m].Material.GetColor("_PlayerColor").a) });
                    }
                }
                foreach (var a in entities) a.Dispose();
            }
            Log($"spawned city: {_buildings} buildings of {types.Count} types, {_buildingInstances} instances, {cols}x{cols} lattice, cell {cell:F1}");
        }

        private void Update()
        {
            var now = Time.realtimeSinceStartup;
            if (_view < 0)
            {
                // Warm up until frames have been short for a few seconds (first draws compile shaders and upload buffers).
                if (Time.unscaledDeltaTime > 0.25f) _start = now;
                else if (now - _start > WarmupSeconds) NextView(now);
                return;
            }
            var view = Views[_view];
            if (view.Timed && now - _viewStart < _seconds)
            {
                _frames.Add(Time.unscaledDeltaTime * 1000f);
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, _latest) == 1)
                    _timings.Add(((float)Time.unscaledDeltaTime * 1000f, (float)_latest[0].cpuMainThreadFrameTime, (float)_latest[0].cpuRenderThreadFrameTime, (float)_latest[0].gpuFrameTime));
                _nextShot = now + 0.3f;
                return;
            }
            // Screenshots after the timed part: capturing stalls a frame. Two, 0.7 s apart, to show the animation moving.
            if (now < _nextShot) return;
            if (view.Timed && _shotCount == 0) Report(view.Name);
            if (_shotCount < 2)
            {
                ScreenCapture.CaptureScreenshot(Path.Combine(_shots, $"{view.Name}_{_shotCount++}.png"));
                _nextShot = now + 0.7f;
            }
            else NextView(now);
        }

        private void NextView(float now)
        {
            if (++_view >= Views.Length) { Finish(); return; }
            var v = Views[_view];
            _camera.transform.position = v.Position;
            _camera.transform.LookAt(v.Target);
            _frames.Clear();
            _timings.Clear();
            _viewStart = now;
            _nextShot = now;
            _shotCount = 0;
        }

        private void Report(string view)
        {
            ReportTimings(view);
            _frames.Sort();
            var avg = _frames.Average();
            Log($"{view}: {_frames.Count} frames in {_seconds}s; frame ms avg {avg:F2} ({1000f / avg:F1} fps), p95 {_frames[(int)(_frames.Count * 0.95f)]:F2}, " +
                $"p99 {_frames[(int)(_frames.Count * 0.99f)]:F2}, max {_frames[_frames.Count - 1]:F2}; over 16.7 ms: {_frames.Count(f => f > 16.7f)}, over 33.4 ms: {_frames.Count(f => f > 33.4f)}");
        }

        /// <summary>Average CPU main, CPU render and GPU time of the slow frames (over 20 ms) next to the normal ones, and how many slow frames cluster at 2 refreshes (33 ms).</summary>
        private void ReportTimings(string view)
        {
            if (_timings.Count == 0) { Log($"{view}: no frame timings (FrameTimingManager gave nothing)"); return; }
            string Mean(IEnumerable<(float Total, float Main, float Render, float Gpu)> set)
            {
                var list = set.ToList();
                return list.Count == 0 ? "none" : $"n={list.Count} total {list.Average(t => t.Total):F1} main {list.Average(t => t.Main):F1} render {list.Average(t => t.Render):F1} gpu {list.Average(t => t.Gpu):F1}";
            }
            Log($"{view} timings, normal frames (<=20 ms): {Mean(_timings.Where(t => t.Total <= 20))}");
            Log($"{view} timings, slow frames (>20 ms): {Mean(_timings.Where(t => t.Total > 20))}");
            var gaps = new List<int>();
            var last = -1;
            for (var i = 0; i < _timings.Count; i++)
                if (_timings[i].Total > 20) { if (last >= 0) gaps.Add(i - last); last = i; }
            Log($"{view} frames between consecutive slow frames (first 40): {string.Join(" ", gaps.Take(40))}");
            Log($"{view} slow frames between 30 and 37 ms: {_frames.Count(f => f > 30 && f < 37)} of {_frames.Count(f => f > 20)}");
        }

        private void Finish()
        {
            Log($"machine: {SystemInfo.deviceModel}, {SystemInfo.processorType}, {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType})");
            Log($"resolution: {Screen.width}x{Screen.height}, units {_units}, instances {_instances}, buildings {_buildings} ({_buildingInstances} instances), MSAA {QualitySettings.antiAliasing}, shadows {_sun.shadows}");
            File.WriteAllText(Environment.GetEnvironmentVariable("HUSSARS_BENCH_OUT") ?? Path.Combine(Application.persistentDataPath, "bench.txt"), _log.ToString());
            Application.Quit();
        }

        private void Log(string line)
        {
            _log.AppendLine(line);
            Debug.Log("[Hussars] " + line);
        }
    }
}
