#nullable enable
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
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
        private const string BenchOutputPath = "../build/bench/HussarsBench.app";
        private const string LandscapeOutputPath = "../build/landscape/HussarsLandscape.app";
        public const string BenchScenePath = "Assets/Hussars/Scenes/Bench.unity";
        public const string LandscapeScenePath = "Assets/Hussars/Scenes/Landscape.unity";

        [MenuItem("Hussars/4. Build macOS app (Apple silicon)")]
        public static void BuildMac()
        {
            if (!File.Exists(HussarsSetup.BootScenePath))
                HussarsSetup.CreateBootScene();
            Build(HussarsSetup.BootScenePath, OutputPath);
        }

        /// <summary>Headless: the unit benchmark player (tools/bench_units.sh), .</summary>
        public static void BuildBench()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            PlayerSettings.enableFrameTimingStats = true; // the bench attributes slow frames to CPU or GPU
            new GameObject("Unit Bench").AddComponent<Hussars.Game.Bench.UnitBench>();
            EditorSceneManager.SaveScene(scene, BenchScenePath);
            Build(BenchScenePath, BenchOutputPath);
        }

        /// <summary>Builds a player that displays original mission terrain and placed armies.</summary>
        public static void BuildLandscape()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("Landscape demo").AddComponent<Hussars.Game.Rendering.LandscapeDemo>();
            EditorSceneManager.SaveScene(scene, LandscapeScenePath);
            Build(LandscapeScenePath, LandscapeOutputPath);
        }

        private static void Build(string scenePath, string outputPath)
        {
            HussarsSetup.EnsureSsao();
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
#if UNITY_EDITOR_OSX
            UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.ARM64;
#endif

            var options = new BuildPlayerOptions
            {
                scenes = new[] { scenePath },
                locationPathName = outputPath,
                target = BuildTarget.StandaloneOSX,
                options = BuildOptions.None,
            };

            var report = BuildPipeline.BuildPlayer(options);
            var ok = report.summary.result == BuildResult.Succeeded;
            Debug.Log(ok
                ? $"[Hussars] Build succeeded: {Path.GetFullPath(outputPath)} ({report.summary.totalSize / (1024 * 1024)} MB)"
                : $"[Hussars] Build FAILED: {report.summary.result}, {report.summary.totalErrors} error(s)");

            if (Application.isBatchMode)
                EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}
