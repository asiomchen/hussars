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
        private static readonly string Building = Environment.GetEnvironmentVariable("HUSSARS_PREVIEW_BUILDING") ?? "auscen"; // debug: any building sid
        private const string Banner = "ausbla"; // the blacksmith, with a script-attached ausblaanim morph (the town centre has none)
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
            builder.PlayerColor = new Color(0.15f, 0.35f, 0.95f); // blue, to make player-colour areas obvious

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
                if (Environment.GetEnvironmentVariable("HUSSARS_PREVIEW_NOCULL") != null) // debug: are some faces wound the wrong way?
                    foreach (var r in building.GetComponentsInChildren<MeshRenderer>()) r.sharedMaterial.SetFloat("_Cull", 0);
                building.transform.position = new Vector3(40, 0, 0);
                Shoot(camera, new Vector3(40 - 28, 18, -38), new Vector3(40, 8, 0), Path.Combine(dir, Building + ".png"));
                Shoot(camera, new Vector3(40 + 30, 16, -30), new Vector3(40, 8, 0), Path.Combine(dir, Building + "_b.png"));
            }

            // Morph animation (ship sail, blacksmith) at two times, and a pine with a DXT3 texture.
            var extras = true;
            extras &= ShootMorph(builder, camera, "battleship", new Vector3(80, 0, 0), new Vector3(-20, 14, -26), new Vector3(0, 5, 0), dir, 0.9f);
            extras &= ShootMorph(builder, camera, Banner, new Vector3(120, 0, 0), new Vector3(-9, 7, -13), new Vector3(1, 2.5f, 0), dir, 1.2f);
            extras &= ShootMorph(builder, camera, "pine1", new Vector3(160, 0, 0), new Vector3(-10, 6, -16), new Vector3(0, 4, 0), dir, 0);
            if (!extras) Debug.LogWarning("[Hussars] a morph or pine preview object was not built");

            foreach (var p in builder.Problems) Debug.LogWarning("[Hussars] " + p);
            Debug.Log($"[Hussars] Preview written to {dir} ({builder.Problems.Count} problems)");
            return building != null && players.Count >= 4 && extras; // peasant, musketeer, hussar, horse
        }

        /// <summary>
        /// Builds <paramref name="sid"/> at <paramref name="at"/> and shoots it to {sid}_t0.png; if it has morph players
        /// (and <paramref name="later"/> > 0), also at that many seconds into the clip, to {sid}_t1.png.
        /// </summary>
        private static bool ShootMorph(ModelBuilder builder, Camera camera, string sid, Vector3 at, Vector3 eye, Vector3 look, string dir, float later)
        {
            var go = builder.Build(sid);
            if (go == null) return false;
            go.transform.position = at;
            var morphs = go.GetComponentsInChildren<MorphPlayer>();
            foreach (var m in morphs) Debug.Log($"[Hussars] {m.gameObject.name}: morph clip {m.ClipName ?? "(none)"} of [{string.Join(", ", System.Linq.Enumerable.Select(m.Clips, c => c.Name))}]");
            foreach (var t in new[] { 0f, later })
            {
                if (t > 0 && morphs.Length == 0) break;
                foreach (var m in morphs) { m.Time = t; m.Pose(); }
                if (morphs.Length > 0) Debug.Log($"[Hussars] {sid} t={t}: {morphs[0].gameObject.name} bounds {morphs[0].GetComponent<MeshFilter>().sharedMesh.bounds.size.ToString("F3")}");
                Shoot(camera, at + eye, at + look, Path.Combine(dir, $"{sid}_t{(t > 0 ? 1 : 0)}.png"));
            }
            return true;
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
