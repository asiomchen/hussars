#nullable enable
using Hussars.Game.Cameras;
using UnityEngine;

namespace Hussars.Game.Rendering
{
    /// <summary>
    /// Corner minimap: a top-down orthographic render of the whole map (so terrain, scenery and fog look the same as the
    /// main view), refreshed a few times a second. Click or drag in it to move the RTS camera. Put it on the RTS camera.
    /// </summary>
    [RequireComponent(typeof(RtsCameraController))]
    public sealed class Minimap : MonoBehaviour
    {
        private const float Margin = 8, Size = 240; // pixels (docs/ui/minimap.md: 240x240, 8 px from the edges)
        public readonly System.Collections.Generic.List<Vector3> Units = new System.Collections.Generic.List<Vector3>();
        /// <summary>Optional colour per entry of <see cref="Units"/>; green when missing.</summary>
        public readonly System.Collections.Generic.List<Color> UnitColours = new System.Collections.Generic.List<Color>();
        /// <summary>2 px frame colour, the current player's colour (docs/ui/minimap.md).</summary>
        public Color FrameColor = Color.white;
        private RtsCameraController _rig = null!;
        private Camera _camera = null!;
        private RenderTexture _texture = null!;
        private float _width, _height, _next;
        private bool _dragging;

        public void Init(float mapWidth, float mapHeight)
        {
            _width = mapWidth; _height = mapHeight;
            _rig = GetComponent<RtsCameraController>();
            _texture = new RenderTexture(256, 256, 16) { name = "Minimap" };
            var go = new GameObject("Minimap camera");
            go.transform.SetParent(transform.parent, false);
            _camera = go.AddComponent<Camera>();
            _camera.enabled = false; // rendered by hand, a few times a second
            _camera.orthographic = true;
            _camera.orthographicSize = Mathf.Max(mapWidth, mapHeight) * 0.5f;
            _camera.transform.SetPositionAndRotation(new Vector3(0, 300, 0), Quaternion.Euler(90, 0, 0)); // up = +Z, right = +X
            _camera.nearClipPlane = 1;
            _camera.farClipPlane = 600;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Color.black;
            _camera.targetTexture = _texture;
        }

        /// <summary>The minimap square in screen pixels, origin bottom-left.</summary>
        public static Rect ScreenRect => new Rect(Screen.width - Margin - Size, Margin, Size, Size);

        public static bool Contains(Vector2 pixel) => ScreenRect.Contains(pixel);

        private Vector2 ToWorld(Vector2 pixel)
        {
            var r = ScreenRect;
            var side = Mathf.Max(_width, _height);
            return new Vector2(((pixel.x - r.x) / r.width - 0.5f) * side, ((pixel.y - r.y) / r.height - 0.5f) * side);
        }

        private Vector2 ToPixel(Vector3 world)
        {
            var r = ScreenRect;
            var side = Mathf.Max(_width, _height);
            return new Vector2(r.x + (world.x / side + 0.5f) * r.width, r.y + (world.z / side + 0.5f) * r.height);
        }

        private void Update()
        {
            if (Time.realtimeSinceStartup >= _next)
            {
                _next = Time.realtimeSinceStartup + 0.25f;
                Shader.SetGlobalFloat("_HussarsMinimapView", 1f);
                try { _camera.Render(); }
                finally { Shader.SetGlobalFloat("_HussarsMinimapView", 0f); }
            }
            var mouse = (Vector2)Input.mousePosition;
            if (Input.GetMouseButtonDown(0) && Contains(mouse)) _dragging = true;
            if (!Input.GetMouseButton(0)) _dragging = false;
            if (_dragging) MoveCameraTo(ToWorld(mouse));
        }

        /// <summary>Centres the RTS camera on a world position (x, z), clamped to the map by the camera model.</summary>
        public void MoveCameraTo(Vector2 world)
        {
            var model = _rig.Model;
            model.X = model.TargetX = Mathf.Clamp(world.x, model.S.MinX, model.S.MaxX);
            model.Z = model.TargetZ = Mathf.Clamp(world.y, model.S.MinZ, model.S.MaxZ);
            _rig.Apply(default, 0);
        }

        private static readonly Vector2[] Corners = { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) };
        private static readonly Plane GroundPlane = new Plane(Vector3.up, Vector3.zero);

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            var r = ScreenRect;
            var height = Screen.height;
            GUI.DrawTexture(new Rect(r.x, height - r.yMax, r.width, r.height), _texture, ScaleMode.StretchToFill, false);
            var color = GUI.color;
            for (var i = 0; i < Units.Count; i++)
            {
                var p = ToPixel(Units[i]);
                GUI.color = i < UnitColours.Count ? UnitColours[i] : new Color(0.3f, 1, 0.3f);
                GUI.DrawTexture(new Rect(p.x - 1.5f, height - p.y - 1.5f, 3, 3), Texture2D.whiteTexture);
            }
            GUI.color = color;
            // The ground the camera sees: its four screen corners cast onto the sea-level plane, a trapezoid like the original's.
            var view = Camera.main;
            GUI.color = Color.white;
            if (view != null)
            {
                for (var k = 0; k < 4; k++)
                {
                    var ray = view.ViewportPointToRay(Corners[k]);
                    var hit = GroundPlane.Raycast(ray, out var d) ? ray.GetPoint(d) : ray.GetPoint(Mathf.Max(_width, _height));
                    var px = ToPixel(hit);
                    Corners[k] = new Vector2(Mathf.Clamp(px.x, r.xMin, r.xMax), height - Mathf.Clamp(px.y, r.yMin, r.yMax));
                }
                for (var i = 0; i < 4; i++) DrawLine(Corners[i], Corners[(i + 1) % 4]);
            }
            GUI.color = FrameColor;
            DrawFrame(new Rect(r.x - 2, height - r.yMax - 2, r.width + 4, r.height + 4), 2);
            GUI.color = color;
        }

        private static void DrawLine(Vector2 a, Vector2 b)
        {
            var saved = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg, a);
            GUI.DrawTexture(new Rect(a.x, a.y - 0.5f, (b - a).magnitude, 1.5f), Texture2D.whiteTexture);
            GUI.matrix = saved;
        }

        private static void DrawFrame(Rect b, float thickness)
        {
            var white = Texture2D.whiteTexture;
            GUI.DrawTexture(new Rect(b.xMin, b.yMin, b.width, thickness), white);
            GUI.DrawTexture(new Rect(b.xMin, b.yMax - thickness, b.width, thickness), white);
            GUI.DrawTexture(new Rect(b.xMin, b.yMin, thickness, b.height), white);
            GUI.DrawTexture(new Rect(b.xMax - thickness, b.yMin, thickness, b.height), white);
        }

        private void OnDestroy()
        {
            if (_texture != null) _texture.Release();
        }
    }
}
