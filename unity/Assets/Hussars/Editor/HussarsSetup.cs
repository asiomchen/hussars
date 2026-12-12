#nullable enable
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEditor.SceneManagement;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Hussars.EditorTools
{
    /// <summary>
    /// One-time project setup. Use the "Hussars" menu in the editor, or run headless
    /// with tools/setup_unity.sh (which calls the *Batch methods below).
    /// </summary>
    // Editor-only state for one setup run; must not be reset by Play Mode.
    [NoAutoStaticsCleanup]
    public static class HussarsSetup
    {
        public const string BootScenePath = "Assets/Hussars/Scenes/Boot.unity";

        // No versions: in Unity 6.4+ these are core packages whose version follows
        // the editor, so the Package Manager picks the right one.
        // The Input System is added later (P6): installing it asks for an editor restart.
        private static readonly string[] Packages =
        {
            "com.unity.entities",
            "com.unity.entities.graphics",
            "com.unity.burst",
            "com.unity.collections",
            "com.unity.mathematics",
            "com.unity.render-pipelines.universal",
        };

        private const double TimeoutSeconds = 900; // first resolve downloads a lot

        private static AddAndRemoveRequest? s_request;
        private static double s_deadline;
        private static bool s_batch;

        // ---------------------------------------------------------------- packages

        [MenuItem("Hussars/1. Install packages (DOTS, URP)")]
        public static void InstallPackages() => StartInstall(batch: false);

        /// <summary>Headless: run WITHOUT -quit; this method exits the editor itself.</summary>
        public static void InstallPackagesBatch() => StartInstall(batch: true);

        private static void StartInstall(bool batch)
        {
            if (s_request != null)
            {
                Debug.LogWarning("[Hussars] Package install already running.");
                return;
            }
            s_batch = batch;
            Debug.Log("[Hussars] Installing packages: " + string.Join(", ", Packages));
            s_request = UnityEditor.PackageManager.Client.AddAndRemove(Packages, null);
            s_deadline = EditorApplication.timeSinceStartup + TimeoutSeconds;
            EditorApplication.update += WaitForPackages;
        }

        private static void WaitForPackages()
        {
            if (s_request == null)
                return;

            if (!s_request.IsCompleted)
            {
                if (EditorApplication.timeSinceStartup > s_deadline)
                {
                    EditorApplication.update -= WaitForPackages;
                    Debug.LogError("[Hussars] Timed out waiting for the Package Manager.");
                    s_request = null;
                    if (s_batch) EditorApplication.Exit(2);
                }
                return;
            }

            EditorApplication.update -= WaitForPackages;
            var ok = s_request.Status == StatusCode.Success;
            if (ok)
            {
                var resolved = s_request.Result.Select(p => $"{p.name}@{p.version}");
                Debug.Log("[Hussars] Packages installed: " + string.Join(", ", resolved));
            }
            else
            {
                Debug.LogError("[Hussars] Package install failed: " + s_request.Error?.message);
            }
            s_request = null;
            if (s_batch) EditorApplication.Exit(ok ? 0 : 1);
        }

        // ---------------------------------------------------------------- boot scene

        [MenuItem("Hussars/2. Create boot scene")]
        public static void CreateBootScene()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(BootScenePath)!);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var go = new GameObject("Hussars Bootstrap");
            go.AddComponent<Hussars.Game.Bootstrap>();
            EditorSceneManager.SaveScene(scene, BootScenePath);

            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(BootScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("[Hussars] Boot scene created and added to the build.");
        }

        /// <summary>Headless: synchronous, safe with -quit.</summary>
        public static void CreateBootSceneBatch()
        {
            CreateBootScene();
            EditorApplication.Exit(0);
        }
    }
}
