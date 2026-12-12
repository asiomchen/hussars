#nullable enable
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Hussars.Game.Rendering
{
    /// <summary>
    /// The original's lighting and post-effect values, read from its install (data/env/lights/light.cfg and
    /// data/posteffects/posteffects.lib, "default" item): a warm sun and ambient, a little contrast and vignette, and bloom.
    /// The values are ours to apply, not game content: they are numbers, and nothing is copied into the repo.
    /// </summary>
    public static class GameLook
    {
        public static readonly Color Ambient = new Color(0.40f, 0.38f, 0.33f);   // GL global 0.2 + light ambient (0.196, 0.184, 0.129)
        public static readonly Color Sun = new Color(0.812f, 0.780f, 0.694f);    // light diffuse
        public static readonly Vector3 TowardSun = new Vector3(-0.6f, 0.8f, -0.3f).normalized; // shadows fall right and toward the camera

        public static Light AddSun()
        {
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = Sun;
            sun.shadows = LightShadows.Hard;
            sun.transform.rotation = Quaternion.LookRotation(-TowardSun);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = Ambient;
            return sun;
        }

        /// <summary>Global post-processing: bloom, contrast 0.95 and vignette as in posteffects.lib, plus a tone-mapper to keep lit textures from clipping.</summary>
        public static void AddPostProcessing(Camera camera, bool winter = false)
        {
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            var volume = new GameObject("Post-processing").AddComponent<Volume>();
            volume.isGlobal = true;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var bloom = profile.Add<Bloom>();
            bloom.intensity.Override(0.35f);
            bloom.threshold.Override(0.9f);
            var tone = profile.Add<Tonemapping>();
            tone.mode.Override(TonemappingMode.Neutral);
            var adjust = profile.Add<ColorAdjustments>();
            adjust.contrast.Override(winter ? -20f : 5f); // game: 0.95 around mid-grey, 0.8 for the "winter" item
            // Measured against the reference frames (ffmpeg signalstats of whole frames): ours was ~15% more saturated (19.5 vs 16.5)
            // and its brightest tenth of pixels was lower (Y 92 vs 100 to 113); hue of the grass already matched.
            adjust.saturation.Override(winter ? 0f : -9f);
            adjust.postExposure.Override(0.9f);
            var vignette = profile.Add<Vignette>();
            vignette.intensity.Override(0.25f);
            vignette.smoothness.Override(0.6f);
            volume.profile = profile;
        }
    }
}
