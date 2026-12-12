#nullable enable
using System.Runtime.InteropServices;
using Hussars.Importer;
using Hussars.Sim;
using UnityEngine;

namespace Hussars.Game
{
    /// <summary>
    /// P0 boot screen: proves the app runs natively and the engine libraries load.
    /// Shows the engine version, CPU architecture and the detected Cossacks 3 install.
    /// </summary>
    public sealed class Bootstrap : MonoBehaviour
    {
        private string _status = "";
        private GUIStyle? _style;

        private void Awake()
        {
            // Unity remembers the last screen mode per app, so force a window at startup.
            if (!Application.isEditor)
                Screen.SetResolution(1280, 800, FullScreenMode.Windowed);

            var install = InstallLocator.Find();
            var installText = install != null
                ? $"Cossacks 3 found: {install.Root}"
                : "Cossacks 3 not found. Set COSSACKS3_PATH or install the game via Steam.";

            _status =
                $"{EngineInfo.Title}\n" +
                $"Architecture: {RuntimeInformation.ProcessArchitecture}\n" +
                $"OS: {SystemInfo.operatingSystem}\n" +
                $"GPU: {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType})\n\n" +
                installText +
                "\n\nPress Esc to quit.";

            Debug.Log("[Hussars] " + _status.Replace("\n", " | "));
        }

        private void Update()
        {
            // Esc quits (Cmd+Q also works). Fullscreen toggle: Cmd+Ctrl+F (macOS default).
            if (Input.GetKeyDown(KeyCode.Escape))
                Application.Quit();
        }

        private void OnGUI()
        {
            _style ??= new GUIStyle(GUI.skin.label) { fontSize = 24, wordWrap = true };
            GUI.Label(new Rect(40, 40, Screen.width - 80, Screen.height - 80), _status, _style);
        }
    }
}
