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
        // Shadows fall to the left, about as long as the building is wide (measured on the original's Poland town hall, 2026-12-15); the old (-0.6, 0.8, -0.3) cast short shadows to the right and lit the wrong walls.
        public static readonly Vector3 TowardSun = new Vector3(1f, 0.55f, 0.12f).normalized;

        private static float Env(string name, float fallback) =>
            float.TryParse(System.Environment.GetEnvironmentVariable(name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;

        /// <summary>
        /// Scripted tuning runs: HUSSARS_SUN=x,y,z (direction toward the sun), HUSSARS_SUNI and HUSSARS_AMBI (intensity multipliers), HUSSARS_SHADOWSTR (0..1).
        /// Look pass 2026-12-16 adds HUSSARS_DIRTSOFT (0..1, default 0.82), HUSSARS_GROUNDVAR (macro variation 1), HUSSARS_GROUNDDRY (dry streaks 1),
        /// HUSSARS_FOLIAGESHADOW (minimum foliage shadow attenuation 0.55) and HUSSARS_FOLIAGEVAR (per-object tint variation 1).
        /// </summary>
        public static Light AddSun()
        {
            var toward = TowardSun;
            var parts = (System.Environment.GetEnvironmentVariable("HUSSARS_SUN") ?? "").Split(',');
            if (parts.Length == 3)
                toward = new Vector3(Env3(parts[0]), Env3(parts[1]), Env3(parts[2])).normalized;
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = Sun * Env("HUSSARS_SUNI", 1.5f);   // the lower sun halves the ground's N.L (0.8 -> 0.5); x1.5 brings the ground back to the original's brightness (measured 2026-12-15)
            sun.shadows = LightShadows.Soft;   // the original's shadow edges are soft
            sun.shadowStrength = Env("HUSSARS_SHADOWSTR", 0.7f);   // the original's shadows are lighter: grass and walls stay readable in them (reference-play-2026-12-16 frames 06, 10)
            sun.transform.rotation = Quaternion.LookRotation(-toward);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = Ambient * Env("HUSSARS_AMBI", 0.85f);
            Shader.SetGlobalFloat("_DirtSoft", Env("HUSSARS_DIRTSOFT", 0.82f));   // 0.65 still left the dark brown cracks visibly blotchy in the 2026-12-16 scripted shots
            Shader.SetGlobalFloat("_TerrainMipBias", Env("HUSSARS_TERRAINBIAS", 1f));
            Shader.SetGlobalFloat("_GroundVar", Env("HUSSARS_GROUNDVAR", 1f));
            Shader.SetGlobalFloat("_GroundDry", Env("HUSSARS_GROUNDDRY", 1f));
            Shader.SetGlobalFloat("_FoliageShadowMin", Env("HUSSARS_FOLIAGESHADOW", 0.55f));
            Shader.SetGlobalFloat("_FoliageTintVar", Env("HUSSARS_FOLIAGEVAR", 1f));
            return sun;
        }

        private static float Env3(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Global post-processing: bloom, contrast 0.95 and vignette as in posteffects.lib, plus a tone-mapper to keep lit textures from clipping.</summary>
        public static void AddPostProcessing(Camera camera, bool winter = false)
        {
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;   // smooths thin edges MSAA misses (pike shafts, branches, ring edges)
            data.antialiasingQuality = AntialiasingQuality.High;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;   // ground and walls seen at a grazing angle stay sharp
            var volume = new GameObject("Post-processing").AddComponent<Volume>();
            volume.isGlobal = true;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var bloom = profile.Add<Bloom>();
            bloom.intensity.Override(Env("HUSSARS_BLOOM", 0.35f));
            bloom.threshold.Override(0.9f);
            var tone = profile.Add<Tonemapping>();
            tone.mode.Override(TonemappingMode.Neutral);
            var adjust = profile.Add<ColorAdjustments>();
            adjust.contrast.Override(winter ? -20f : Env("HUSSARS_CONTRAST", 5f)); // game: 0.95 around mid-grey, 0.8 for the "winter" item
            // posteffects.lib has ContrastSaturate 1 (no change), so 0; the earlier -9 was a fit to video frames, whose colours are shifted by the capture.
            // Vignette: the original's inner 0.9 / outer 1.9 only touches the corners.
            adjust.saturation.Override(winter ? 0f : Env("HUSSARS_SAT", 0f));
            adjust.postExposure.Override(Env("HUSSARS_EXPO", 0.9f));
            var vignette = profile.Add<Vignette>();
            vignette.intensity.Override(Env("HUSSARS_VIGN", 0.12f));
            vignette.smoothness.Override(0.6f);
            volume.profile = profile;
        }
    }
}
