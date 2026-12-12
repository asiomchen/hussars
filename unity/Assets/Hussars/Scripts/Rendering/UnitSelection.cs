#nullable enable
using System.Collections.Generic;
using UnityEngine;

namespace Hussars.Game.Rendering
{
    /// <summary>
    /// Left-click or drag a box to select your units; Shift adds, Option+drag is the camera's rotate. Selected units get a ring.
    /// Units are plain positions for now (the simulation does not exist yet); picking is done in screen space.
    /// </summary>
    public sealed class UnitSelection : MonoBehaviour
    {
        private const float ClickRadius = 18; // pixels
        private const float DragThreshold = 5; // pixels; below it a press is a click

        public readonly List<Vector3> Units = new List<Vector3>();
        public readonly HashSet<int> Selected = new HashSet<int>();
        private Camera _camera = null!;
        private Texture2D _ring = null!;
        private Vector2 _start;
        private bool _dragging;

        private void Start()
        {
            _camera = GetComponent<Camera>();
            const int size = 32;
            _ring = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size / 2f, size / 2f));
                    _ring.SetPixel(x, y, new Color(0.3f, 1, 0.3f, Mathf.Clamp01(1.5f - Mathf.Abs(d - 13) * 1.2f)));
                }
            _ring.Apply();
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
            foreach (var i in Selected)
            {
                if (!OnScreen(Units[i], out var p)) continue;
                var size = Mathf.Clamp(2400f / Mathf.Max(1, _camera.transform.position.y), 14, 40);
                GUI.DrawTexture(new Rect((p.x - size / 2) * k, (height - p.y - size / 2) * k, size * k, size * k), _ring);
            }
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
