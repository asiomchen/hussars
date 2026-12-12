#nullable enable
using System;
using System.IO;
using Hussars.Game.Cameras;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Hussars.EditorTools
{
    /// <summary>
    /// P3 camera test bench. Menu: builds Assets/Hussars/Scenes/CameraDemo.unity (press Play and use the trackpad).
    /// Headless: tools/camera_demo.sh runs scripted input through the rig, checks the maths and writes screenshots.
    /// </summary>
    public static class CameraDemo
    {
        private const string ScenePath = "Assets/Hussars/Scenes/CameraDemo.unity";

        [MenuItem("Hussars/Camera demo scene (P3)")]
        public static void CreateScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cam = new GameObject("Camera", typeof(Camera), typeof(AudioListener), typeof(RtsCameraController));
            cam.tag = "MainCamera";
            cam.GetComponent<Camera>().clearFlags = CameraClearFlags.SolidColor;
            cam.GetComponent<Camera>().backgroundColor = new Color(0.55f, 0.62f, 0.7f);
            cam.GetComponent<Camera>().farClipPlane = 2000;
            new GameObject("Demo world", typeof(CameraDemoWorld));
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[Hussars] Saved " + ScenePath + ". Press Play.");
        }

        /// <summary>Headless: -executeMethod Hussars.EditorTools.CameraDemo.RenderBatch; output dir from HUSSARS_CAMERA_OUT.</summary>
        public static void RenderBatch()
        {
            var code = 0;
            try
            {
                var dir = Environment.GetEnvironmentVariable("HUSSARS_CAMERA_OUT") ?? Path.Combine(Path.GetTempPath(), "hussars-camera");
                code = Run(dir) ? 0 : 1;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                code = 2;
            }
            EditorApplication.Exit(code);
        }

        private static bool Run(string dir)
        {
            Directory.CreateDirectory(dir);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var go = new GameObject("Camera", typeof(Camera), typeof(RtsCameraController));
            var cam = go.GetComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.55f, 0.62f, 0.7f);
            cam.farClipPlane = 2000;
            CameraDemoWorld.Build(120); // matches the map rectangle below
            var rig = go.GetComponent<RtsCameraController>();
            rig.ScreenHeightOverride = 640;
            rig.Settings.MinX = rig.Settings.MinZ = -120; // a tighter map so the clamp shows up in the shots
            rig.Settings.MaxX = rig.Settings.MaxZ = 120;
            rig.Init();
            var s = rig.Model.S;
            Debug.Log($"[Hussars] camera settings: distance {s.MinDistance}..{s.MaxDistance}, pitch {s.PitchNear}..{s.PitchFar}, keyPan {s.KeyPanSpeed}, keyYaw {s.KeyYawSpeed}");

            TrackpadGestures.Start();
            Debug.Log($"[Hussars] trackpad gesture plugin loaded: {TrackpadGestures.Available}");
            var ok = SelfCheck() && (TrackpadGestures.Available || Application.platform != RuntimePlatform.OSXEditor);

            Shot(cam, dir, "00_start");

            // Two-finger scroll: drag the map for 0.5 s (content follows the fingers: right and up on screen).
            Run(rig, 0.5f, 1 / 60f, new CameraInput { DragPixels = new Vector2(10, 6) });
            Settle(rig);
            Shot(cam, dir, "01_pan_scroll");

            // Pinch out = zoom in, then pinch in = zoom out.
            Run(rig, 0.3f, 1 / 60f, new CameraInput { ZoomLog = -0.05f });
            Settle(rig);
            var closePitch = rig.Model.Pitch;
            Shot(cam, dir, "02_zoom_in_close");
            Run(rig, 0.6f, 1 / 60f, new CameraInput { ZoomLog = 0.06f });
            Settle(rig);
            var farPitch = rig.Model.Pitch;
            Shot(cam, dir, "03_zoom_out_far");
            ok &= Check(closePitch < farPitch, $"pitch is flatter when close ({closePitch:F1} < {farPitch:F1})");

            // Rotate gesture, 60 degrees.
            Run(rig, 1 / 60f, 1 / 60f, new CameraInput { YawDegrees = 60 });
            Settle(rig);
            Shot(cam, dir, "04_rotate_60");

            // WASD forward for 6 s runs into the map edge.
            Run(rig, 6, 1 / 60f, new CameraInput { Move = Vector2.up });
            Settle(rig);
            Shot(cam, dir, "05_keys_to_edge");
            ok &= Check(Mathf.Abs(rig.Model.X) <= 120.01f && Mathf.Abs(rig.Model.Z) <= 120.01f,
                $"focus stays inside bounds ({rig.Model.X:F1}, {rig.Model.Z:F1})");

            Debug.Log($"[Hussars] Camera shots written to {dir}; checks {(ok ? "PASSED" : "FAILED")}");
            return ok;
        }

        private static bool SelfCheck()
        {
            var ok = true;
            // Same motion at 30 fps and 240 fps must end in nearly the same place (frame-rate independence).
            float Final(float dt)
            {
                var m = new RtsCameraModel(new RtsCameraSettings(), 0, 0, 0, 40);
                for (var t = 0f; t < 0.5f - 1e-4f; t += dt) { m.Pan(0, 0.5f * dt * 60); m.Step(dt); }
                for (var t = 0f; t < 1f; t += dt) m.Step(dt);
                return m.Z;
            }
            var a = Final(1 / 30f);
            var b = Final(1 / 240f);
            ok &= Check(Mathf.Abs(a - b) < 0.35f && a > 1, $"damping is frame-rate independent (30 fps: {a:F2}, 240 fps: {b:F2})");

            var m1 = new RtsCameraModel(new RtsCameraSettings(), 0, 0, 90, 40);
            m1.Pan(0, 10); // facing +X after a 90 degree yaw: forward is +X
            ok &= Check(Mathf.Abs(m1.TargetX - 10) < 1e-3f && Mathf.Abs(m1.TargetZ) < 1e-3f, "forward follows yaw");
            m1.Zoom(-100);
            ok &= Check(Mathf.Abs(Mathf.Exp(m1.TargetLogDist) - m1.S.MinDistance) < 1e-3f, "zoom clamps to the minimum distance");
            m1.Zoom(+100);
            ok &= Check(Mathf.Abs(Mathf.Exp(m1.TargetLogDist) - m1.S.MaxDistance) < 1e-2f, "zoom clamps to the maximum distance");
            ok &= Check(Mathf.Abs(m1.PitchAt(Mathf.Log(m1.S.MinDistance)) - m1.S.PitchNear) < 1e-3f
                        && Mathf.Abs(m1.PitchAt(Mathf.Log(m1.S.MaxDistance)) - m1.S.PitchFar) < 1e-3f, "pitch curve hits both ends");
            return ok;
        }

        private static bool Check(bool cond, string what)
        {
            Debug.Log($"[Hussars] check {(cond ? "ok  " : "FAIL")}: {what}");
            return cond;
        }

        private static void Run(RtsCameraController rig, float seconds, float dt, CameraInput input)
        {
            for (var t = 0f; t < seconds - 1e-4f; t += dt) rig.Apply(input, dt);
        }

        private static void Settle(RtsCameraController rig) => Run(rig, 2, 1 / 60f, default);

        private static void Shot(Camera camera, string dir, string name)
        {
            const int w = 960, h = 640;
            var rt = new RenderTexture(w, h, 24) { antiAliasing = 4 };
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var image = new Texture2D(w, h, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            image.Apply();
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), image.EncodeToPNG());
            RenderTexture.active = null;
            camera.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(image);
        }
    }
}
