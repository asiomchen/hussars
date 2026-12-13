#nullable enable
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEditor.SceneManagement;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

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
        // The Input System is added later (P7): installing it asks for an editor restart.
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

        // ---------------------------------------------------------------- render pipeline

        public const string UrpAssetPath = "Assets/Hussars/Settings/HussarsURP.asset";

        /// <summary>
        /// Creates (once) a URP asset tuned for an RTS and makes it the pipeline for every quality level.
        /// Entities Graphics needs an SRP; the built-in pipeline cannot draw 10k instanced units.
        /// </summary>
        [MenuItem("Hussars/3. Configure URP")]
        public static void ConfigureUrp()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UrpAssetPath)!);
            var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpAssetPath);
            if (asset == null)
            {
                var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, Path.ChangeExtension(UrpAssetPath, null) + "_Renderer.asset");
                asset = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(asset, UrpAssetPath);
            }

            asset.msaaSampleCount = 4;
            asset.supportsHDR = false;                 // LDR is enough for this art style
            asset.supportsCameraDepthTexture = false;  // no soft particles/SSAO yet
            asset.supportsCameraOpaqueTexture = false;
            asset.mainLightShadowmapResolution = 2048;
            asset.shadowDistance = 150;                // RTS camera is 40-110 m above the ground; units beyond that are a few pixels
            asset.shadowCascadeCount = 2;
            asset.useSRPBatcher = true;
            // Internal setters: one sun and nothing else, no per-pixel extra lights, hard shadows (cheaper).
            var so = new SerializedObject(asset);
            so.FindProperty("m_AdditionalLightsRenderingMode").intValue = (int)LightRenderingMode.Disabled;
            so.FindProperty("m_SoftShadowsSupported").boolValue = false;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);

            GraphicsSettings.defaultRenderPipeline = asset;
            var current = QualitySettings.GetQualityLevel();
            for (var i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, applyExpensiveChanges: false);
                QualitySettings.renderPipeline = asset;
            }
            QualitySettings.SetQualityLevel(current, applyExpensiveChanges: false);
            // Actor materials are built at run time with Shader.Find, which only sees shaders that are in the build.
            var actor = Shader.Find("Hussars/Actor");
            var always = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]).FindProperty("m_AlwaysIncludedShaders");
            if (actor != null && !Enumerable.Range(0, always.arraySize).Any(i => always.GetArrayElementAtIndex(i).objectReferenceValue == actor))
            {
                always.InsertArrayElementAtIndex(always.arraySize);
                always.GetArrayElementAtIndex(always.arraySize - 1).objectReferenceValue = actor;
                always.serializedObject.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[Hussars] URP configured: " + UrpAssetPath);
        }

        /// <summary>
        /// Adds URP's screen-space ambient occlusion to the renderer (idempotent) and sets it on or off: env HUSSARS_SSAO=1 turns it on (default off).
        /// After-opaque mode multiplies the occlusion over the finished image, so our custom shaders need nothing for it.
        /// </summary>
        public static void EnsureSsao()
        {
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(Path.ChangeExtension(UrpAssetPath, null) + "_Renderer.asset");
            if (renderer == null) return;
            // A renderer made with CreateInstance has no post-processing resources, so every Volume effect (bloom, tonemapping,
            // contrast, vignette) was silently skipped until this was set.
            if (renderer.postProcessData == null)
                renderer.postProcessData = AssetDatabase.LoadAssetAtPath<PostProcessData>("Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
            var ssao = renderer.rendererFeatures.OfType<ScreenSpaceAmbientOcclusion>().FirstOrDefault();
            if (ssao == null)
            {
                ssao = ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>();
                ssao.name = "Screen Space Ambient Occlusion";
                AssetDatabase.AddObjectToAsset(ssao, renderer);
                renderer.rendererFeatures.Add(ssao);
            }
            // The settings class is internal, so go through the serialized fields.
            var so = new SerializedObject(ssao);
            var settings = so.FindProperty("m_Settings");
            void Set(string name, System.Action<SerializedProperty> apply)
            {
                var property = settings.FindPropertyRelative(name);
                if (property == null) Debug.LogWarning("[Hussars] SSAO setting not found: " + name); else apply(property);
            }
            Set("AfterOpaque", p => p.boolValue = true);
            Set("Source", p => p.intValue = 0); // depth only: our shaders have no normals pass
            Set("Intensity", p => p.floatValue = 1.2f);
            Set("Radius", p => p.floatValue = 0.8f);
            Set("DirectLightingStrength", p => p.floatValue = 0.1f);
            so.ApplyModifiedPropertiesWithoutUndo();
            ssao.SetActive(System.Environment.GetEnvironmentVariable("HUSSARS_SSAO") == "1"); // off by default: it changed no pixel in tests, see docs/PLAN.md
            // Rebuilds the renderer's feature map (it was empty, so features were not registered); the method is internal.
            typeof(ScriptableRendererData).GetMethod("OnValidate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.Invoke(renderer, null);
            EditorUtility.SetDirty(ssao);
            EditorUtility.SetDirty(renderer);
            AssetDatabase.SaveAssets();
        }

        /// <summary>Headless: synchronous, safe with -quit.</summary>
        public static void ConfigureUrpBatch()
        {
            ConfigureUrp();
            EditorApplication.Exit(0);
        }
    }
}
