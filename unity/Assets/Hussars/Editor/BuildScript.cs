#nullable enable
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Hussars.EditorTools
{
    /// <summary>
    /// Builds the native Apple silicon app. Used from the "Hussars" menu, or from
    /// tools/build_mac.sh via: -executeMethod Hussars.EditorTools.BuildScript.BuildMac
    /// </summary>
    public static class BuildScript
    {
        private const string OutputPath = "../build/mac/Hussars.app";

        [MenuItem("Hussars/3. Build macOS app (Apple silicon)")]
        public static void BuildMac()
        {
            if (!File.Exists(HussarsSetup.BootScenePath))
                HussarsSetup.CreateBootScene();

            PlayerSettings.productName = "Hussars";
            PlayerSettings.companyName = "Hussars Engine contributors";
            PlayerSettings.bundleVersion = Hussars.Sim.EngineInfo.Version;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, "org.hussars.engine");

            // Start in a normal, resizable macOS window (Unity's default is fullscreen).
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultIsNativeResolution = false;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 800;
            PlayerSettings.resizableWindow = true;

            // Native arm64 only (no Intel slice, no Rosetta).
            UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.ARM64;

            var options = new BuildPlayerOptions
            {
                scenes = new[] { HussarsSetup.BootScenePath },
                locationPathName = OutputPath,
                target = BuildTarget.StandaloneOSX,
                options = BuildOptions.None,
            };

            var report = BuildPipeline.BuildPlayer(options);
            var ok = report.summary.result == BuildResult.Succeeded;
            Debug.Log(ok
                ? $"[Hussars] Build succeeded: {Path.GetFullPath(OutputPath)} ({report.summary.totalSize / (1024 * 1024)} MB)"
                : $"[Hussars] Build FAILED: {report.summary.result}, {report.summary.totalErrors} error(s)");

            if (Application.isBatchMode)
                EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}
