#nullable enable
using System;
using System.IO;
using UnityEngine;

namespace Hussars.Game
{
    /// <summary>
    /// Debug aid for the player: with HUSSARS_SHOTS=&lt;folder&gt; the app writes a screenshot (menus and the game's own UI included) every
    /// HUSSARS_SHOT_EVERY seconds (default 4) as shot_000.png, shot_001.png ... in any scene. Without the variable it does nothing.
    /// </summary>
    public sealed class DebugShots : MonoBehaviour
    {
        private string _dir = "";
        private float _every = 4, _next;
        private int _n;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            var dir = Environment.GetEnvironmentVariable("HUSSARS_SHOTS");
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir!);
            var go = new GameObject("Debug shots");
            DontDestroyOnLoad(go);
            var shots = go.AddComponent<DebugShots>();
            shots._dir = dir!;
            if (float.TryParse(Environment.GetEnvironmentVariable("HUSSARS_SHOT_EVERY"), out var every)) shots._every = every;
        }

        private void Update()
        {
            if (Time.realtimeSinceStartup < _next) return;
            _next = Time.realtimeSinceStartup + _every;
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, $"shot_{_n++:000}.png"));
        }
    }
}
