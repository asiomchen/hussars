#nullable enable
using System;

namespace Hussars.Game.Cameras
{
    /// <summary>Tunables of the RTS camera. Defaults are ours; <see cref="RtsCameraConfig"/> overlays the game's values.</summary>
    [Serializable]
    public sealed class RtsCameraSettings
    {
        // Orbit distance from the focus point (world units). The game's camera.cfg uses 20 and 58.
        public float MinDistance = 20;
        public float MaxDistance = 58;
        // Pitch above the ground in degrees: close = flatter, far = steeper. t is 0 (close) to 1 (far).
        public float PitchNear = 22;
        public float PitchFar = 55;
        public float PitchPower = 1;
        public float FovDegrees = 35; // vertical

        // Map rectangle the focus point stays inside (x/z).
        public float MinX = -200, MinZ = -200, MaxX = 200, MaxZ = 200;

        // Damping rates in 1/s: the remaining error shrinks by exp(-rate * dt), so frame rate does not matter.
        public float PanRate = 14, ZoomRate = 10, YawRate = 10;

        public float KeyPanSpeed = 1.0f;   // distances per second at the current zoom
        public float KeyYawSpeed = 90;     // degrees per second (Q/E)
        public float FastMultiplier = 2;   // Shift
        public float PinchGain = 1.3f;     // pinch magnification to log-zoom
        public float WheelStep = 0.12f;    // log-zoom per mouse-wheel notch
        public float PreciseZoomPerPoint = 0.006f; // log-zoom per trackpad point (Cmd/Ctrl + two-finger scroll)
        public float RotateGain = 1;       // trackpad rotation degrees to yaw degrees
        public float DragYawPerPixel = 0.3f; // Option + drag

        public RtsCameraSettings Copy() => (RtsCameraSettings)MemberwiseClone();
    }

    /// <summary>
    /// Camera state and maths, with no Unity types, so it can be tested anywhere. The camera orbits a focus point
    /// on the ground. Inputs move the targets; <see cref="Step"/> eases the current values towards them.
    /// Yaw 0 looks along +Z; positive yaw turns clockwise seen from above (Unity's convention).
    /// </summary>
    public sealed class RtsCameraModel
    {
        public readonly RtsCameraSettings S;
        public float TargetX, TargetZ, TargetYaw, TargetLogDist;
        public float X, Z, Yaw, LogDist;

        public RtsCameraModel(RtsCameraSettings settings, float x = 0, float z = 0, float yaw = 0, float distance = 40)
        {
            S = settings;
            TargetX = X = x; TargetZ = Z = z; TargetYaw = Yaw = yaw;
            TargetLogDist = LogDist = ClampLog((float)Math.Log(distance));
            ClampFocus();
        }

        public float Distance => (float)Math.Exp(LogDist);

        /// <summary>Pitch in degrees for a log distance: a curve from PitchNear (closest) to PitchFar (farthest).</summary>
        public float PitchAt(float logDist)
        {
            var lo = (float)Math.Log(S.MinDistance);
            var hi = (float)Math.Log(S.MaxDistance);
            var t = hi > lo ? Math.Min(1, Math.Max(0, (logDist - lo) / (hi - lo))) : 0;
            return S.PitchNear + (S.PitchFar - S.PitchNear) * (float)Math.Pow(t, S.PitchPower);
        }

        public float Pitch => PitchAt(LogDist);

        /// <summary>Moves the focus along the camera's right/forward axes (world units, already scaled).</summary>
        public void Pan(float right, float forward)
        {
            var (sin, cos) = ((float)Math.Sin(Yaw * Math.PI / 180), (float)Math.Cos(Yaw * Math.PI / 180));
            TargetX += right * cos + forward * sin;
            TargetZ += forward * cos - right * sin;
            ClampFocus();
        }

        /// <summary>Drags the ground by screen pixels so it follows the fingers (+x right, +y up on screen).</summary>
        public void DragPixels(float px, float py, float screenHeightPx)
        {
            var worldPerPx = 2 * Distance * (float)Math.Tan(S.FovDegrees * Math.PI / 360) / Math.Max(1, screenHeightPx);
            var sinPitch = (float)Math.Sin(Pitch * Math.PI / 180);
            Pan(-px * worldPerPx, -py * worldPerPx / sinPitch); // a ground step of d shows as d*sin(pitch) on screen
        }

        public void Zoom(float logDelta) => TargetLogDist = ClampLog(TargetLogDist + logDelta);

        public void Rotate(float degrees) => TargetYaw += degrees;

        public void Step(float dt)
        {
            var pan = Blend(S.PanRate, dt);
            X += (TargetX - X) * pan;
            Z += (TargetZ - Z) * pan;
            Yaw += (TargetYaw - Yaw) * Blend(S.YawRate, dt);
            LogDist += (TargetLogDist - LogDist) * Blend(S.ZoomRate, dt);
        }

        /// <summary>Camera position and orientation for ground height <paramref name="groundY"/>.</summary>
        public void Evaluate(float groundY, out float px, out float py, out float pz, out float pitch, out float yaw)
        {
            pitch = Pitch; yaw = Yaw;
            var d = Distance;
            var (sp, cp) = ((float)Math.Sin(pitch * Math.PI / 180), (float)Math.Cos(pitch * Math.PI / 180));
            var (sy, cy) = ((float)Math.Sin(yaw * Math.PI / 180), (float)Math.Cos(yaw * Math.PI / 180));
            px = X - sy * cp * d;
            py = groundY + sp * d;
            pz = Z - cy * cp * d;
        }

        private static float Blend(float rate, float dt) => 1 - (float)Math.Exp(-rate * Math.Max(0, dt));

        private float ClampLog(float v) =>
            Math.Min((float)Math.Log(S.MaxDistance), Math.Max((float)Math.Log(S.MinDistance), v));

        private void ClampFocus()
        {
            TargetX = Math.Min(S.MaxX, Math.Max(S.MinX, TargetX));
            TargetZ = Math.Min(S.MaxZ, Math.Max(S.MinZ, TargetZ));
            X = Math.Min(S.MaxX, Math.Max(S.MinX, X));
            Z = Math.Min(S.MaxZ, Math.Max(S.MinZ, Z));
        }
    }
}
