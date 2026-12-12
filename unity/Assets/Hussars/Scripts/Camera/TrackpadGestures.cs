#nullable enable
using System;
using System.Runtime.InteropServices;

namespace Hussars.Game.Cameras
{
    /// <summary>One frame of trackpad events, summed. Magnify is a fraction (0.1 = 10% bigger); scroll is in points.</summary>
    public struct GestureFrame
    {
        public float Magnify, RotateDegrees, ScrollX, ScrollY;
        public bool PreciseScroll; // trackpad / Magic Mouse; false for a notched mouse wheel
    }

    /// <summary>
    /// Pinch, rotate and trackpad scroll on macOS. Unity's player ignores magnify/rotate, so a small native plugin
    /// (tools/native/HussarsGestures.m, built by tools/build_native_mac.sh) watches the app's NSEvents.
    /// Everywhere else, or without the dylib, <see cref="Available"/> is false.
    /// </summary>
    public static class TrackpadGestures
    {
        public static bool Available { get; private set; }

#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
        private const string Lib = "HussarsGestures";
        [DllImport(Lib)] private static extern void HussarsGesturesStart();
        [DllImport(Lib)] private static extern int HussarsGesturesPoll(out float magnify, out float rotate, out float sx, out float sy, out int precise);
        [DllImport(Lib)] private static extern float HussarsGesturesPixelsPerPoint(int screenWidthPixels);

        public static void Start()
        {
            try { HussarsGesturesStart(); Available = true; }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException)
            {
                UnityEngine.Debug.LogWarning("[Hussars] Trackpad plugin missing (run tools/build_native_mac.sh): pinch and rotate are off. " + e.Message);
            }
        }

        public static bool Poll(out GestureFrame f)
        {
            f = default;
            if (!Available || HussarsGesturesPoll(out f.Magnify, out f.RotateDegrees, out f.ScrollX, out f.ScrollY, out var p) == 0) return false;
            f.PreciseScroll = p != 0;
            return true;
        }

        /// <summary>Screen pixels per scroll point in the key window (2 on a Retina player, 1 otherwise).</summary>
        public static float PixelsPerPoint(int screenWidthPixels) => Available ? HussarsGesturesPixelsPerPoint(screenWidthPixels) : 1;
#else
        public static void Start() { }
        public static bool Poll(out GestureFrame f) { f = default; return false; }
        public static float PixelsPerPoint(int screenWidthPixels) => 1;
#endif
    }
}
