#nullable enable
using System.Collections.Generic;
using UnityEngine;

namespace Hussars.Game.Rendering
{
    /// <summary>
    /// Left-click or drag a box to select your units; Shift adds, Option+drag is the camera's rotate. Selected units get a yellow ground disc.
    /// Units are plain positions for now (the simulation does not exist yet); picking is done in screen space.
    /// </summary>
    public sealed class UnitSelection : MonoBehaviour
    {
        private const float ClickRadius = 18; // pixels
        private const float DragThreshold = 5; // pixels; below it a press is a click

        public readonly List<Vector3> Units = new List<Vector3>();
        /// <summary>Actor type per unit, parallel to <see cref="Units"/> (the HUD lists the selection by type).</summary>
        public readonly List<string> Types = new List<string>();
        public readonly HashSet<int> Selected = new HashSet<int>();
        private Camera _camera = null!;
        private const float DiscHalf = 0.85f, DiscLift = 0.07f; // world units: half-size of the disc quad, height above the unit's feet
        private Vector2 _start;
        private bool _dragging;
        private Mesh _discs = null!;
        private Material _discMaterial = null!;
        private readonly List<Vector3> _vertices = new List<Vector3>();
        private readonly List<Vector2> _uvs = new List<Vector2>();
        private readonly List<int> _indices = new List<int>();

        private void Start()
        {
            _camera = GetComponent<Camera>();
            const int size = 128;
            var ring = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size / 2f, size / 2f)) / (size / 2f); // 0 centre, 1 edge
                    var line = Mathf.Clamp01(1 - Mathf.Abs(d - 0.78f) / 0.09f);          // the ring itself
                    var glow = Mathf.Clamp01(1 - Mathf.Abs(d - 0.78f) / 0.22f) * 0.25f;  // soft halo around it
                    var fill = d < 0.78f ? 0.07f : 0;                                      // faint disc inside
                    ring.SetPixel(x, y, new Color(1, 0.85f, 0.25f, Mathf.Clamp01(line + glow + fill)));
                }
            ring.Apply();
            _discMaterial = new Material(Shader.Find("Hussars/Sprite") ?? throw new System.InvalidOperationException("Hussars/Sprite shader is missing from the player"));
            _discMaterial.SetTexture("_BaseMap", ring);
            _discs = new Mesh { name = "Selection discs", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            _discs.MarkDynamic();
        }

        private void Update()
        {
            var alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            var mouse = (Vector2)Input.mousePosition;
            if (Input.GetMouseButtonDown(0) && !alt && !Minimap.Contains(mouse)) { _start = mouse; _dragging = true; }
            if (!_dragging || !Input.GetMouseButtonUp(0)) return;
            _dragging = false;
            var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if ((mouse - _start).magnitude < DragThreshold) Click(mouse, shift);
            else SelectInRect(Rect.MinMaxRect(Mathf.Min(_start.x, mouse.x), Mathf.Min(_start.y, mouse.y),
                                              Mathf.Max(_start.x, mouse.x), Mathf.Max(_start.y, mouse.y)), shift);
        }

        private void LateUpdate()
        {
            _vertices.Clear(); _uvs.Clear(); _indices.Clear();
            foreach (var i in Selected)
            {
                var p = Units[i] + Vector3.up * DiscLift;
                var v = _vertices.Count;
                _vertices.Add(p + new Vector3(-DiscHalf, 0, -DiscHalf)); _uvs.Add(new Vector2(0, 0));
                _vertices.Add(p + new Vector3(-DiscHalf, 0, DiscHalf)); _uvs.Add(new Vector2(0, 1));
                _vertices.Add(p + new Vector3(DiscHalf, 0, DiscHalf)); _uvs.Add(new Vector2(1, 1));
                _vertices.Add(p + new Vector3(DiscHalf, 0, -DiscHalf)); _uvs.Add(new Vector2(1, 0));
                _indices.AddRange(new[] { v, v + 1, v + 2, v, v + 2, v + 3 });
            }
            _discs.Clear();
            if (_vertices.Count == 0) return;
            _discs.SetVertices(_vertices);
            _discs.SetUVs(0, _uvs);
            _discs.SetIndices(_indices, MeshTopology.Triangles, 0);
            _discs.bounds = new Bounds(Vector3.zero, Vector3.one * 100000);
            Graphics.DrawMesh(_discs, Matrix4x4.identity, _discMaterial, 0);
        }

        /// <summary>Selects every unit whose screen position (pixels, origin bottom-left) is inside the rectangle.</summary>
        public void SelectInRect(Rect rect, bool add)
        {
            if (!add) Selected.Clear();
            for (var i = 0; i < Units.Count; i++)
                if (OnScreen(Units[i], out var p) && rect.Contains(p)) Selected.Add(i);
        }

        /// <summary>Selects the unit nearest to the pixel, if one is close enough.</summary>
        public void Click(Vector2 pixel, bool add)
        {
            if (!add) Selected.Clear();
            var best = -1;
            var bestDistance = ClickRadius;
            for (var i = 0; i < Units.Count; i++)
            {
                if (!OnScreen(Units[i], out var p)) continue;
                var d = Vector2.Distance(p, pixel);
                if (d < bestDistance) { best = i; bestDistance = d; }
            }
            if (best >= 0) Selected.Add(best);
        }

        private bool OnScreen(Vector3 world, out Vector2 pixel)
        {
            var p = _camera.WorldToScreenPoint(world);
            pixel = p;
            return p.z > 0;
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            const float k = 1; // IMGUI in a player is in screen pixels
            var height = Screen.height;
            if (!_dragging) return;
            var m = (Vector2)Input.mousePosition;
            var box = Rect.MinMaxRect(Mathf.Min(_start.x, m.x), height - Mathf.Max(_start.y, m.y),
                                      Mathf.Max(_start.x, m.x), height - Mathf.Min(_start.y, m.y));
            if (box.width < DragThreshold && box.height < DragThreshold) return;
            var line = 2f;
            var color = GUI.color;
            GUI.color = new Color(0.3f, 1, 0.3f, 0.9f);
            GUI.DrawTexture(new Rect(box.xMin * k, box.yMin * k, box.width * k, line), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(box.xMin * k, (box.yMax - line) * k, box.width * k, line), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(box.xMin * k, box.yMin * k, line, box.height * k), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect((box.xMax - line) * k, box.yMin * k, line, box.height * k), Texture2D.whiteTexture);
            GUI.color = color;
        }
    }
}
