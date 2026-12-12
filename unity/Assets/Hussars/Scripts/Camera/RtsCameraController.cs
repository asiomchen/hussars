#nullable enable
using UnityEngine;

namespace Hussars.Game.Cameras
{
    /// <summary>One frame of camera intent, independent of the device it came from.</summary>
    public struct CameraInput
    {
        public Vector2 DragPixels;   // ground follows this screen motion (+x right, +y up)
        public Vector2 Move;         // -1..1 keys and screen edge: x right, y forward
        public float ZoomLog;        // log distance change; negative zooms in
        public float YawDegrees;     // instant yaw change (trackpad rotate, Option+drag)
        public float YawKeys;        // -1..1 (Q/E)
        public bool Fast;
    }

    /// <summary>
    /// RTS camera rig. Put it on the Camera object. Reads trackpad, mouse and keyboard (legacy Input plus the
    /// macOS gesture plugin), feeds <see cref="RtsCameraModel"/> and moves the transform. See docs/camera.md.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class RtsCameraController : MonoBehaviour
    {
        public RtsCameraSettings Settings = new();
        public bool UseGameConfig = true;   // overlay data/cameras/camera.cfg from the install, if found
        public bool EdgePan;                // Tab toggles
        public float EdgePixels = 6;
        public float GroundY;
        public Vector2 StartFocus;
        public float StartDistance = 40;
        public float PixelsPerPointOverride; // 0 = detect
        public float ScreenHeightOverride;   // 0 = Screen.height (scripted tests)

        public RtsCameraModel Model { get; private set; } = null!;
        private Camera _camera = null!;
        private Vector3 _lastMouse;

        private void OnEnable() => Init();

        /// <summary>Builds the model from the settings (and the game's camera.cfg). Called by OnEnable; call it by hand in edit mode.</summary>
        public void Init()
        {
            _camera = GetComponent<Camera>();
            var activeSettings = Settings.Copy();
            if (UseGameConfig) RtsCameraConfig.Load(activeSettings);
            Model = new RtsCameraModel(activeSettings, StartFocus.x, StartFocus.y, 0, StartDistance);
            TrackpadGestures.Start();
            ApplyToTransform();
        }

        private void Update()
        {
            var dt = Time.unscaledDeltaTime;
            Apply(ReadInput(), dt);
        }

        /// <summary>Applies one frame of input. Also the entry point for scripted tests.</summary>
        public void Apply(in CameraInput input, float dt)
        {
            var s = Model.S;
            var d = Model.Distance;
            var fast = input.Fast ? s.FastMultiplier : 1;
            Model.DragPixels(input.DragPixels.x, input.DragPixels.y, ScreenHeightOverride > 0 ? ScreenHeightOverride : Screen.height);
            Model.Pan(input.Move.x * d * s.KeyPanSpeed * fast * dt, input.Move.y * d * s.KeyPanSpeed * fast * dt);
            Model.Zoom(input.ZoomLog);
            Model.Rotate(input.YawDegrees + input.YawKeys * s.KeyYawSpeed * dt);
            Model.Step(dt);
            ApplyToTransform();
        }

        private void ApplyToTransform()
        {
            Model.Evaluate(GroundY, out var x, out var y, out var z, out var pitch, out var yaw);
            transform.SetPositionAndRotation(new Vector3(x, y, z), Quaternion.Euler(pitch, yaw, 0));
            _camera.fieldOfView = Model.S.FovDegrees;
        }

        private CameraInput ReadInput()
        {
            var s = Model.S;
            var inp = new CameraInput();
            var cmdOrCtrl = Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand)
                            || Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            var alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            inp.Fast = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

            // Trackpad / wheel. Without the plugin, Unity's scroll delta is all we get and counts as a wheel.
            if (!TrackpadGestures.Poll(out var g))
            {
                var wheel = Input.mouseScrollDelta;
                g = new GestureFrame { ScrollX = wheel.x, ScrollY = wheel.y };
            }
            if (g.PreciseScroll && !cmdOrCtrl)
            {
                var ppp = PixelsPerPointOverride > 0 ? PixelsPerPointOverride
                    : Application.isEditor ? 1 : TrackpadGestures.PixelsPerPoint(Screen.width);
                inp.DragPixels += new Vector2(g.ScrollX, -g.ScrollY) * ppp; // two-finger scroll drags the map
            }
            else
            {
                inp.ZoomLog -= g.ScrollY * (g.PreciseScroll ? s.PreciseZoomPerPoint : s.WheelStep);
            }
            inp.ZoomLog -= Mathf.Log(1 + Mathf.Max(-0.9f, g.Magnify)) * s.PinchGain; // spread = zoom in
            inp.YawDegrees += g.RotateDegrees * s.RotateGain;

            // Mouse drags: middle button pans, Option + left rotates.
            var mouse = Input.mousePosition;
            var delta = (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(2)) ? Vector3.zero : mouse - _lastMouse;
            _lastMouse = mouse;
            if (Input.GetMouseButton(2)) inp.DragPixels += new Vector2(delta.x, delta.y);
            else if (alt && Input.GetMouseButton(0)) inp.YawDegrees -= delta.x * s.DragYawPerPixel;

            // Keys.
            var move = new Vector2(Axis(KeyCode.D, KeyCode.RightArrow, KeyCode.A, KeyCode.LeftArrow),
                                   Axis(KeyCode.W, KeyCode.UpArrow, KeyCode.S, KeyCode.DownArrow));
            inp.YawKeys = (Input.GetKey(KeyCode.E) ? 1 : 0) - (Input.GetKey(KeyCode.Q) ? 1 : 0);

            if (Input.GetKeyDown(KeyCode.Tab)) EdgePan = !EdgePan;
            if (EdgePan && Application.isFocused && !Input.GetMouseButton(0) && !Input.GetMouseButton(2)
                && mouse.x >= 0 && mouse.y >= 0 && mouse.x <= Screen.width && mouse.y <= Screen.height)
            {
                move.x += (mouse.x >= Screen.width - EdgePixels ? 1 : 0) - (mouse.x <= EdgePixels ? 1 : 0);
                move.y += (mouse.y >= Screen.height - EdgePixels ? 1 : 0) - (mouse.y <= EdgePixels ? 1 : 0);
            }
            inp.Move = Vector2.ClampMagnitude(move, 1);
            return inp;
        }

        private static float Axis(KeyCode pos, KeyCode posAlt, KeyCode neg, KeyCode negAlt) =>
            (Input.GetKey(pos) || Input.GetKey(posAlt) ? 1 : 0) - (Input.GetKey(neg) || Input.GetKey(negAlt) ? 1 : 0);
    }
}
