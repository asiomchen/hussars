#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Hussars.Formats;
using Hussars.Game.Models;
using Hussars.Importer;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Hussars.EditorTools
{
    public sealed class ParityReplayWindow : EditorWindow
    {
        private static readonly Color Blue = new Color(0.25f, 0.53f, 0.98f);
        private static readonly Color Red = new Color(0.95f, 0.34f, 0.28f);

        private PreviewRenderUtility? _preview;
        private BattleReplay? _replay;
        private OriginalSample[] _original = Array.Empty<OriginalSample>();
        private OriginalUnits[] _originalUnits = Array.Empty<OriginalUnits>();
        private List<GameObject>[] _ghosts = { new List<GameObject>(), new List<GameObject>() };
        private GameObject[] _actors = Array.Empty<GameObject>();
        private ClipPlayer[][] _clips = Array.Empty<ClipPlayer[]>();
        private GameObject[] _markers = Array.Empty<GameObject>();
        private readonly HashSet<Object> _renderAssets = new HashSet<Object>();
        private Slider _timeline = null!, _zoom = null!;
        private Label _status = null!, _comparison = null!, _clock = null!;
        private Button _play = null!, _loadOriginal = null!;
        private IMGUIContainer _viewport = null!;
        private double _lastUpdate;
        private bool _playing;

        private float EndTime => Mathf.Max(_replay?.frames.Last().time ?? 0, _original.LastOrDefault().Time);

        [MenuItem("Hussars/Parity Battle Replay")]
        public static void Open() => GetWindow<ParityReplayWindow>("Parity Battle Replay");

        public void CreateGUI()
        {
            var toolbar = new VisualElement();
            toolbar.style.flexDirection = FlexDirection.Row;
            toolbar.Add(new Button(() => ChooseFile("Open Hussars battle replay", "json", LoadReplay)) { text = "Open replay…" });
            toolbar.Add(_loadOriginal = new Button(() => ChooseFile("Open original-game PARITY log", "log", LoadOriginal)) { text = "Open original log…" });
            toolbar.Add(_play = new Button(TogglePlay) { text = "Play" });
            var zoomLabel = new Label("Zoom");
            zoomLabel.style.alignSelf = Align.Center;
            toolbar.Add(zoomLabel);
            toolbar.Add(_zoom = new Slider(1, 3) { value = 1 });
            _zoom.style.width = 90;
            _zoom.RegisterValueChangedCallback(_ => _viewport.MarkDirtyRepaint());
            toolbar.Add(_clock = new Label());
            _clock.style.alignSelf = Align.Center;
            _clock.style.marginLeft = 8;
            rootVisualElement.Add(toolbar);
            rootVisualElement.Add(_timeline = new Slider(0, 0));
            _timeline.RegisterValueChangedCallback(_ => Refresh());
            rootVisualElement.Add(_status = new Label("Open a replay exported by parity-run --replay-dir."));
            rootVisualElement.Add(_comparison = new Label());
            rootVisualElement.Add(_viewport = new IMGUIContainer(DrawWorld));
            _viewport.style.flexGrow = 1;
            _viewport.style.minHeight = 120;
            Refresh();
        }

        private void ChooseFile(string title, string extension, Action<string> load)
        {
            var file = EditorUtility.OpenFilePanel(title, Path.GetDirectoryName(Application.dataPath), extension);
            if (string.IsNullOrEmpty(file)) return;
            try { load(file); }
            catch (Exception ex)
            {
                Refresh();
                _status.text = ex.Message;
            }
        }

        private void LoadReplay(string path)
        {
            var replay = JsonUtility.FromJson<BattleReplay>(File.ReadAllText(path));
            if (replay == null || replay.version != BattleReplay.CurrentVersion || replay.units == null ||
                replay.frames == null || replay.frames.Length == 0 || replay.units.Length == 0 ||
                replay.units.Any(u => string.IsNullOrEmpty(u.sid) || u.side < 0 || u.side > 1) ||
                replay.frames.Any(frame => frame?.poses == null || frame.poses.Length != replay.units.Length))
                throw new InvalidDataException("This file is not a supported Hussars battle replay.");

            var install = InstallLocator.Find() ?? throw new InvalidOperationException("Set COSSACKS3_PATH to load the unit models.");
            var catalog = ActorCatalog.Load(install, new List<string>());
            ClearWorld();
            _replay = replay;
            try
            {
                _preview = new PreviewRenderUtility();
                _preview.camera.orthographic = true;
                _preview.camera.nearClipPlane = 0.1f;
                _preview.camera.farClipPlane = 160f;
                _preview.camera.clearFlags = CameraClearFlags.SolidColor;
                _preview.camera.backgroundColor = new Color(0.14f, 0.18f, 0.16f);
                _preview.camera.transform.position = new Vector3(0, 38, -28);
                _preview.camera.transform.LookAt(Vector3.zero);
                _preview.lights[0].transform.rotation = Quaternion.Euler(48, -30, 0);
                _preview.lights[0].intensity = 1.2f;
                _preview.ambientColor = new Color(0.58f, 0.58f, 0.58f);
                var ground = Shape(PrimitiveType.Plane, new Color(0.29f, 0.39f, 0.25f));
                ground.transform.localScale = new Vector3(12, 1, 12);

                var builders = new[] { new ModelBuilder(catalog) { PlayerColor = Blue }, new ModelBuilder(catalog) { PlayerColor = Red } };
                var prototypes = new Dictionary<(string Sid, int Side), GameObject>();
                _actors = new GameObject[replay.units.Length];
                _clips = new ClipPlayer[replay.units.Length][];
                for (int i = 0; i < _actors.Length; i++)
                {
                    var unit = replay.units[i];
                    var key = (unit.sid, unit.side);
                    if (!prototypes.TryGetValue(key, out var prototype))
                    {
                        var sid = catalog.ContainsKey(unit.sid + replay.nation) ? unit.sid + replay.nation : unit.sid;
                        prototype = builders[unit.side].Build(sid);
                        if (prototype == null)
                        {
                            prototype = Shape(PrimitiveType.Capsule, unit.side == 0 ? Blue : Red);
                            prototype.transform.localScale = Vector3.one * 0.4f;
                        }
                        else
                        {
                            _preview.AddSingleGO(prototype);
                            RememberAssets(prototype);
                        }
                        prototypes.Add(key, prototype);
                        _actors[i] = prototype;
                    }
                    else
                    {
                        _actors[i] = Instantiate(prototype);
                        _preview.AddSingleGO(_actors[i]);
                    }
                    foreach (var skin in _actors[i].GetComponentsInChildren<SkinnedMeshRenderer>())
                        skin.forceMatrixRecalculationPerRender = true;
                    _clips[i] = _actors[i].GetComponentsInChildren<ClipPlayer>();
                    foreach (var clip in _clips[i]) clip.Playing = false;
                }

                _markers = new[] { Shape(PrimitiveType.Cube, Blue), Shape(PrimitiveType.Cube, Red) };
                foreach (var marker in _markers)
                    marker.transform.localScale = new Vector3(0.18f, 0.06f, 10);
            }
            catch
            {
                ClearWorld();
                throw;
            }
            _timeline.highValue = EndTime;
            _timeline.SetValueWithoutNotify(0);
            Refresh();
        }

        private GameObject Shape(PrimitiveType type, Color color)
        {
            var shape = GameObject.CreatePrimitive(type);
            DestroyImmediate(shape.GetComponent<Collider>());
            var material = new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color"));
            material.color = color;
            shape.GetComponent<Renderer>().sharedMaterial = material;
            _renderAssets.Add(material);
            _preview!.AddSingleGO(shape);
            return shape;
        }

        private void RememberAssets(GameObject actor)
        {
            foreach (var mesh in actor.GetComponentsInChildren<MeshFilter>()) RememberAsset(mesh.sharedMesh);
            foreach (var mesh in actor.GetComponentsInChildren<SkinnedMeshRenderer>()) RememberAsset(mesh.sharedMesh);
            foreach (var renderer in actor.GetComponentsInChildren<Renderer>())
                foreach (var material in renderer.sharedMaterials)
                {
                    RememberAsset(material);
                    if (material == null) continue;
                    foreach (var property in material.GetTexturePropertyNames()) RememberAsset(material.GetTexture(property));
                }
        }

        private void RememberAsset(Object? asset)
        {
            if (asset != null && !EditorUtility.IsPersistent(asset)) _renderAssets.Add(asset);
        }

        private void LoadOriginal(string path)
        {
            var text = File.ReadAllText(path);
            var starts = Regex.Matches(text, @"PARITY setup done t=(\S+)");
            if (starts.Count != 1) throw new InvalidDataException("Open a PARITY log containing one battle.");
            var start = Number(starts[0].Groups[1].Value);
            var samples = Regex.Matches(text, @"PARITY t=(\S+) n0=(\d+) n1=(\d+) hp0=(\d+) hp1=(\d+) x0=(\S+) x1=(\S+)");
            var original = samples.Cast<Match>().Select(m => new OriginalSample(Number(m.Groups[1].Value) - start,
                int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value),
                int.Parse(m.Groups[4].Value), int.Parse(m.Groups[5].Value),
                Number(m.Groups[6].Value), Number(m.Groups[7].Value))).Where(sample => sample.Time >= 0).ToArray();
            if (original.Length == 0) throw new InvalidDataException("The log has no PARITY battle snapshots.");
            _original = original;
            // per-unit positions ("PARITY pos t=.. s=0 handle:x:z:hp,..."), when the log has them: drawn as balls above our units
            var positions = new List<OriginalUnits>();
            foreach (Match m in Regex.Matches(text, @"PARITY pos t=(\S+) s=(\d) (\S*)"))
            {
                var time = Number(m.Groups[1].Value) - start;
                if (time < 0) continue;
                var units = m.Groups[3].Value.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(entry =>
                {
                    var p = entry.Split(':');
                    return new OriginalUnit(p[0], int.Parse(p[1], CultureInfo.InvariantCulture) / 100f,
                        int.Parse(p[2], CultureInfo.InvariantCulture) / 100f, int.Parse(p[3], CultureInfo.InvariantCulture));
                }).ToArray();
                positions.Add(new OriginalUnits(time, int.Parse(m.Groups[2].Value), units));
            }
            _originalUnits = positions.ToArray();
            foreach (var ghost in _ghosts.SelectMany(g => g)) if (ghost != null) DestroyImmediate(ghost);
            _ghosts = new[] { new List<GameObject>(), new List<GameObject>() };
            _timeline.highValue = EndTime;
            Refresh();
        }

        private static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);

        private void TogglePlay()
        {
            if (_replay == null) return;
            if (_playing) { Stop(); return; }
            if (_timeline.value >= EndTime) _timeline.value = 0;
            _playing = true;
            _play.text = "Pause";
            _lastUpdate = EditorApplication.timeSinceStartup;
            EditorApplication.update += Advance;
        }

        private void Advance()
        {
            var now = EditorApplication.timeSinceStartup;
            _timeline.value = Mathf.Min(EndTime, _timeline.value + (float)(now - _lastUpdate));
            _lastUpdate = now;
            if (_timeline.value >= EndTime) Stop();
        }

        private void Stop()
        {
            _playing = false;
            EditorApplication.update -= Advance;
            if (_play != null) _play.text = "Play";
        }

        private void Refresh()
        {
            _play.SetEnabled(_replay != null && EndTime > 0);
            _loadOriginal.SetEnabled(_replay != null);
            _timeline.SetEnabled(_replay != null);
            _clock.text = $"{_timeline.value:0.0} / {EndTime:0.0} s";
            if (_replay == null)
            {
                _comparison.text = "";
                _viewport.MarkDirtyRepaint();
                return;
            }

            var index = Mathf.Max(0, Array.FindLastIndex(_replay.frames, frame => frame.time <= _timeline.value));
            var frame = _replay.frames[index];
            var next = _replay.frames[Mathf.Min(index + 1, _replay.frames.Length - 1)];
            var fraction = Mathf.InverseLerp(frame.time, next.time, _timeline.value);
            int aliveA = 0, aliveB = 0, hpA = 0, hpB = 0;
            for (int i = 0; i < _actors.Length; i++)
            {
                var pose = frame.poses[i];
                var target = next.poses[i];
                _actors[i].SetActive(pose.hp > 0);
                if (pose.hp <= 0) continue;
                var yaw = Mathf.LerpAngle(pose.facing * Mathf.Rad2Deg, target.facing * Mathf.Rad2Deg, fraction);
                _actors[i].transform.SetPositionAndRotation(
                    new Vector3(Mathf.Lerp(pose.x, target.x, fraction), 0, Mathf.Lerp(pose.z, target.z, fraction)),
                    Quaternion.Euler(0, -yaw - 90, 0));
                foreach (var clip in _clips[i])
                {
                    var name = pose.walking ? "walk" : "stay";
                    if (clip.ClipName != name && clip.Clips.Any(c => c.Name == name)) clip.Play(name);
                    clip.Time = Mathf.Min(_timeline.value, _replay.frames.Last().time);
                    clip.Pose();
                }
                if (_replay.units[i].side == 0) { aliveA++; hpA += pose.hp; }
                else { aliveB++; hpB += pose.hp; }
            }
            _status.text = $"Hussars · {_replay.scenario} · seed {_replay.seed}    A {aliveA} alive / {hpA} HP    B {aliveB} alive / {hpB} HP";
            var reference = Array.FindLastIndex(_original, sample => sample.Time <= _timeline.value);
            foreach (var marker in _markers) marker.SetActive(false);
            _comparison.text = "";
            if (reference >= 0)
            {
                var original = _original[reference];
                _comparison.text = $"Original · sample at {original.Time:0.0} s    A {original.AliveA} alive / {original.HpA} HP    B {original.AliveB} alive / {original.HpB} HP · lines mark army centers";
                SetMarker(0, original.XA, original.AliveA);
                SetMarker(1, original.XB, original.AliveB);
            }
            ShowOriginalUnits();
            _viewport.MarkDirtyRepaint();
        }

        /// <summary>Balls floating over our units, one per living unit of the original at this time (positions between two samples are blended by handle).</summary>
        private void ShowOriginalUnits()
        {
            for (int side = 0; side < 2; side++)
            {
                var before = _originalUnits.LastOrDefault(s => s.Side == side && s.Time <= _timeline.value);
                var shown = 0;
                if (before != null)
                {
                    var after = _originalUnits.FirstOrDefault(s => s.Side == side && s.Time > before.Time);
                    var fraction = after == null ? 0 : Mathf.InverseLerp(before.Time, after.Time, _timeline.value);
                    foreach (var unit in before.Units)
                    {
                        if (unit.Hp <= 0) continue;
                        float x = unit.X, z = unit.Z;
                        var next = after?.Units.FirstOrDefault(u => u.Handle == unit.Handle);
                        if (next != null && next.Value.Hp > 0) { x = Mathf.Lerp(x, next.Value.X, fraction); z = Mathf.Lerp(z, next.Value.Z, fraction); }
                        if (shown == _ghosts[side].Count)
                        {
                            var ball = Shape(PrimitiveType.Sphere, side == 0 ? new Color(0.7f, 0.92f, 1f) : new Color(1f, 0.82f, 0.45f));
                            ball.transform.localScale = Vector3.one * 0.35f;
                            _ghosts[side].Add(ball);
                        }
                        var ghost = _ghosts[side][shown++];
                        ghost.SetActive(true);
                        ghost.transform.position = new Vector3(x, 2.2f, z);
                    }
                }
                for (int i = shown; i < _ghosts[side].Count; i++) _ghosts[side][i].SetActive(false);
            }
        }

        /// <summary>The viewport at one moment as a PNG (batch use). Times are replay seconds.</summary>
        private void Capture(float time, int width, int height, string path)
        {
            _timeline.SetValueWithoutNotify(time);
            Refresh();
            // frame the fight: everything alive in either army, ours and the original's
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            void Include(Vector3 p) { minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z); }
            foreach (var actor in _actors) if (actor.activeSelf) Include(actor.transform.position);
            foreach (var ghost in _ghosts.SelectMany(g => g)) if (ghost.activeSelf) Include(ghost.transform.position);
            if (minX > maxX) { minX = minZ = -10; maxX = maxZ = 10; }
            var camera = _preview!.camera;
            camera.transform.position = new Vector3((minX + maxX) / 2, 38, (minZ + maxZ) / 2 - 28);
            var aspect = (float)width / height;
            camera.orthographicSize = Mathf.Max(8f, (maxZ - minZ) * 0.5f * 0.85f + 3f, ((maxX - minX) * 0.5f + 3f) / aspect) / _zoom.value;
            _preview.BeginPreview(new Rect(0, 0, width, height), GUIStyle.none);
            _preview.Render(true);
            var texture = (RenderTexture)_preview.EndPreview();
            var saved = RenderTexture.active;
            RenderTexture.active = texture;
            var image = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);   // the preview texture is pixelsPerPoint times the rect
            image.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
            image.Apply();
            RenderTexture.active = saved;
            File.WriteAllBytes(path, image.EncodeToPNG());
            DestroyImmediate(image);
        }

        /// <summary>
        /// Batch entry: <c>-executeMethod Hussars.EditorTools.ParityReplayWindow.RenderBatch -replay a.json -log cos.log -out folder
        /// -times 10,14,18 [-width 1400 -height 700 -zoom 1]</c>. Writes <c>out/t&lt;seconds&gt;.png</c>, our units with the original's as balls.
        /// </summary>
        public static void RenderBatch()
        {
            string Arg(string name, string fallback = "")
            {
                var args = Environment.GetCommandLineArgs();
                var i = Array.IndexOf(args, name);
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
            }
            try
            {
                var window = CreateInstance<ParityReplayWindow>();
                window.CreateGUI();
                window.LoadReplay(Arg("-replay"));
                if (Arg("-log") != "") window.LoadOriginal(Arg("-log"));
                window._zoom.value = float.Parse(Arg("-zoom", "1"), CultureInfo.InvariantCulture);
                var folder = Arg("-out", "parity-frames");
                Directory.CreateDirectory(folder);
                int w = int.Parse(Arg("-width", "1400")), h = int.Parse(Arg("-height", "700"));
                foreach (var t in Arg("-times", "10").Split(','))
                {
                    var seconds = Number(t);
                    window.Capture(seconds, w, h, Path.Combine(folder, $"t{seconds:0.#}.png"));
                    Debug.Log($"ParityReplay: wrote t{seconds:0.#}.png: {window._status.text}");
                }
                window.ClearWorld();
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("ParityReplay batch failed: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private void SetMarker(int side, float x, int alive)
        {
            _markers[side].SetActive(alive > 0);
            _markers[side].transform.position = new Vector3(x, 0.05f, 0);
        }

        private void DrawWorld()
        {
            var rect = _viewport.contentRect;
            if (Event.current.type != EventType.Repaint || _preview == null || rect.width < 1 || rect.height < 1) return;
            var radius = _original.Length == 0 ? 23f : Mathf.Max(23f, _original.Max(sample =>
                Mathf.Max(Mathf.Abs(sample.XA), Mathf.Abs(sample.XB))) + 4f);
            _preview.camera.orthographicSize = Mathf.Max(12, radius * rect.height / rect.width) / _zoom.value;
            _preview.BeginPreview(new Rect(0, 0, rect.width, rect.height), GUIStyle.none);
            _preview.Render(true);
            GUI.DrawTexture(new Rect(0, 0, rect.width, rect.height), _preview.EndPreview(), ScaleMode.StretchToFill);
        }

        private void OnDisable() => ClearWorld();

        private void ClearWorld()
        {
            Stop();
            _preview?.Cleanup();
            _preview = null;
            foreach (var asset in _renderAssets)
                if (asset != null) DestroyImmediate(asset);
            _renderAssets.Clear();
            _replay = null;
            _original = Array.Empty<OriginalSample>();
            _originalUnits = Array.Empty<OriginalUnits>();
            _ghosts = new[] { new List<GameObject>(), new List<GameObject>() };
        }

        private readonly struct OriginalUnit
        {
            public readonly string Handle;
            public readonly float X, Z;
            public readonly int Hp;
            public OriginalUnit(string handle, float x, float z, int hp) { Handle = handle; X = x; Z = z; Hp = hp; }
        }

        private sealed class OriginalUnits
        {
            public readonly float Time;
            public readonly int Side;
            public readonly OriginalUnit[] Units;
            public OriginalUnits(float time, int side, OriginalUnit[] units) { Time = time; Side = side; Units = units; }
        }

        private readonly struct OriginalSample
        {
            public readonly float Time, XA, XB;
            public readonly int AliveA, AliveB, HpA, HpB;

            public OriginalSample(float time, int aliveA, int aliveB, int hpA, int hpB, float xa, float xb)
            {
                Time = time; AliveA = aliveA; AliveB = aliveB; HpA = hpA; HpB = hpB; XA = xa; XB = xb;
            }
        }
    }
}
