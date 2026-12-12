#nullable enable
using UnityEngine;
using UnityEngine.Rendering;

namespace Hussars.Game.Rendering
{
    /// <summary>
    /// Musket fire: an additive flash and a few drifting smoke puffs per shot, as particles.
    /// The flash uses the install's <c>pfx/textures/musketflash.dds</c> (2x2 frames, read at run time). The game's smoke sheet is packed
    /// for its own shader (one channel per layer), so the smoke is a generated soft puff instead.
    /// </summary>
    public sealed class BattleEffects : MonoBehaviour
    {
        private ParticleSystem _smoke = null!;
        private ParticleSystem _flash = null!;

        public void Init(Texture2D? flashSheet)
        {
            var shader = Shader.Find("Hussars/Sprite") ?? throw new System.InvalidOperationException("Hussars/Sprite shader is missing from the player");
            _smoke = Create("Smoke", shader, PuffTexture(), BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, new Color(0.92f, 0.9f, 0.86f, 0.35f), 4000);
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(new Color(0.75f, 0.75f, 0.75f), 1) },
                         new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.12f), new GradientAlphaKey(0, 1) });
            var colour = _smoke.colorOverLifetime;
            colour.enabled = true;
            colour.color = fade;
            var size = _smoke.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.EaseInOut(0, 0.5f, 1, 1.6f));

            _flash = Create("Muzzle flash", shader, flashSheet != null ? flashSheet : Texture2D.blackTexture, BlendMode.One, BlendMode.One, Color.white, 2000);
            var main = _flash.main;
            main.startSize3D = true;
            var sheet = _flash.textureSheetAnimation;
            sheet.enabled = true;
            sheet.mode = ParticleSystemAnimationMode.Grid;
            sheet.numTilesX = 2;
            sheet.numTilesY = 2;
            sheet.frameOverTime = 0;
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0, 0.75f);
        }

        /// <summary>One shot: flash and smoke at <paramref name="muzzle"/>, travelling along <paramref name="direction"/> (world, flat).</summary>
        public void Fire(Vector3 muzzle, Vector3 direction)
        {
            direction.y = 0;
            direction = direction.sqrMagnitude < 1e-4f ? Vector3.forward : direction.normalized;
            var camera = Camera.main;
            var angle = 0f;
            if (camera != null)
            {
                var a = camera.WorldToScreenPoint(muzzle);
                var b = camera.WorldToScreenPoint(muzzle + direction);
                angle = Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg;
            }
            _flash.Emit(new ParticleSystem.EmitParams
            {
                position = muzzle + direction * 0.5f,
                startLifetime = 0.12f,
                startSize3D = new Vector3(1.2f, 0.6f, 1),
                rotation = -angle,
                startColor = Color.white,
            }, 1);
            for (var i = 0; i < 2; i++)
                _smoke.Emit(new ParticleSystem.EmitParams
                {
                    position = muzzle + direction * Random.Range(0.4f, 0.9f),
                    velocity = direction * Random.Range(0.4f, 1.2f) + new Vector3(Random.Range(-0.15f, 0.15f), Random.Range(0.15f, 0.4f), Random.Range(-0.15f, 0.15f)),
                    startLifetime = Random.Range(1.5f, 2.5f),
                    startSize = Random.Range(0.5f, 0.9f),
                    rotation = Random.Range(0f, 360f),
                    startColor = Color.white,
                }, 1);
        }

        private ParticleSystem Create(string name, Shader shader, Texture texture, BlendMode src, BlendMode dst, Color tint, int max)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var system = go.AddComponent<ParticleSystem>();
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = system.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = max;
            var emission = system.emission;
            emission.enabled = false;
            var shape = system.shape;
            shape.enabled = false;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            var material = new Material(shader) { name = name };
            material.SetTexture("_BaseMap", texture);
            material.SetColor("_Tint", tint);
            material.SetFloat("_Src", (float)src);
            material.SetFloat("_Dst", (float)dst);
            renderer.sharedMaterial = material;
            system.Play();
            return system;
        }

        /// <summary>Soft round puff with a little noise in its edge.</summary>
        private static Texture2D PuffTexture()
        {
            const int n = 64;
            var texture = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (var y = 0; y < n; y++)
                for (var x = 0; x < n; x++)
                {
                    var d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n / 2f, n / 2f)) / (n / 2f);
                    var noise = Mathf.PerlinNoise(x * 0.18f + 3, y * 0.18f + 7);
                    var a = Mathf.Clamp01(1 - d * (0.9f + 0.5f * noise));
                    texture.SetPixel(x, y, new Color(1, 1, 1, a * a));
                }
            texture.Apply();
            return texture;
        }
    }
}
