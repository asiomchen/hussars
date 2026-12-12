#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Hussars.Game.Models;
using Hussars.Importer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Hussars.EditorTools
{
    /// <summary>
    /// P2 exit check: builds a peasant, a musketeer, a hussar (rider + horse) and a town centre from the user's
    /// install, and renders walk frames to PNG. Headless: tools/preview_models.sh. In the editor: Hussars menu.
    /// </summary>
    public static class ModelPreview
    {
        private static readonly string[] Units = { "peaaus", "musketeeraus", "hussar" };
        private const string Building = "auscen";
        private static readonly int[] Frames = { 0, 6, 12, 18 }; // clip frames into "walk"

        [MenuItem("Hussars/Preview models (P2)")]
        public static void Menu()
        {
            var dir = Path.Combine(Path.GetTempPath(), "hussars-preview");
            Render(dir);
            EditorUtility.RevealInFinder(dir);
        }

        /// <summary>Headless: -executeMethod Hussars.EditorTools.ModelPreview.RenderBatch; output dir from HUSSARS_PREVIEW_OUT.</summary>
        public static void RenderBatch()
        {
            var code = 0;
            try
            {
                var dir = Environment.GetEnvironmentVariable("HUSSARS_PREVIEW_OUT") ?? Path.Combine(Path.GetTempPath(), "hussars-preview");
                code = Render(dir) ? 0 : 1;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                code = 2;
            }
            EditorApplication.Exit(code);
        }

        private static bool Render(string dir)
        {
            Directory.CreateDirectory(dir);
            var install = InstallLocator.Find() ?? throw new InvalidOperationException("Cossacks 3 install not found (set COSSACKS3_PATH)");
            var catalogProblems = new List<string>();
            var builder = new ModelBuilder(ActorCatalog.Load(install, catalogProblems));

            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var camera = Camera.main!;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.55f, 0.62f, 0.7f);

            var players = new List<ClipPlayer>();
            var x = -2.5f;
            foreach (var sid in Units)
            {
                var go = builder.Build(sid);
                if (go == null) continue;
                go.transform.position = new Vector3(x, 0, 0);
                x += 2.5f;
                players.AddRange(go.GetComponentsInChildren<ClipPlayer>());
                // Edit mode has no player loop, so re-skin on every manual Camera.Render().
                foreach (var r in go.GetComponentsInChildren<SkinnedMeshRenderer>()) r.forceMatrixRecalculationPerRender = true;
            }
            foreach (var p in players) Debug.Log($"[Hussars] {p.gameObject.name}: clip {p.ClipName ?? "(none)"} of [{string.Join(", ", System.Linq.Enumerable.Select(p.Clips, c => c.Name))}]");

            // Units: three-quarter view from the front-left; one image per walk frame, plus a back view.
            camera.fieldOfView = 30;
            foreach (var frame in Frames)
            {
                foreach (var p in players) { p.Time = frame / ClipPlayer.FramesPerSecond; p.Pose(); }
                Shoot(camera, new Vector3(-4, 3.5f, -9), new Vector3(0, 1, 0), Path.Combine(dir, $"units_walk{frame:00}.png"));
            }
            Shoot(camera, new Vector3(4, 3.5f, 9), new Vector3(0, 1, 0), Path.Combine(dir, "units_back.png"));

            var building = builder.Build(Building);
            if (building != null)
            {
                building.transform.position = new Vector3(40, 0, 0);
                Shoot(camera, new Vector3(40 - 28, 18, -38), new Vector3(40, 8, 0), Path.Combine(dir, "auscen.png"));
            }

            foreach (var p in builder.Problems) Debug.LogWarning("[Hussars] " + p);
            Debug.Log($"[Hussars] Preview written to {dir} ({builder.Problems.Count} problems)");
            return building != null && players.Count >= 4; // peasant, musketeer, hussar, horse
        }

        private static void Shoot(Camera camera, Vector3 from, Vector3 at, string path)
        {
            camera.transform.position = from;
            camera.transform.LookAt(at);
            const int w = 960, h = 640;
            var rt = new RenderTexture(w, h, 24) { antiAliasing = 4 };
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var image = new Texture2D(w, h, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            image.Apply();
            File.WriteAllBytes(path, image.EncodeToPNG());
            RenderTexture.active = null;
            camera.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(image);
        }
    }
}
