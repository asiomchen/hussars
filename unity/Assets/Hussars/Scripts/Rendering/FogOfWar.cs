#nullable enable
using System.Collections.Generic;
using Hussars.Sim;
using UnityEngine;

namespace Hussars.Game.Rendering
{
    /// <summary>
    /// One player's fog of war (the viewed/skirmish player): builds a <see cref="FogGrid"/> from <see cref="Sources"/>
    /// and publishes its fade to the terrain, water, actor and sprite shaders (HussarsFog.hlsl) through a map-sized texture.
    /// Alt+F toggles it.
    /// </summary>
    public sealed class FogOfWar : MonoBehaviour
    {
        public readonly List<(Vector3 Position, float Radius)> Sources = new List<(Vector3, float)>();
        private static readonly int FogTex = Shader.PropertyToID("_FogTex");
        private static readonly int FogRect = Shader.PropertyToID("_FogRect");
        private FogGrid _grid = null!;
        private Texture2D _texture = null!;
        private byte[] _pixels = null!;
        private Vector4 _rect;
        private float _next;
        private bool _built;

        private bool _enabled;

        /// <summary>Engine LerpFactor default: fog fades at 1 time unit from start to target.</summary>
        public float LerpFactor = 1f;

        /// <summary>When false the owner calls <see cref="Refresh"/> itself (the skirmish does, after filling Sources); Alt+F still toggles.</summary>
        public bool AutoRefresh { get; set; } = true;

        public int VisibleTiles { get; private set; }

        /// <summary>True when the tile under a world position has committed visibility strength &gt; 0 (or fog is off/not initialised).</summary>
        public bool IsVisibleAt(float worldX, float worldZ)
        {
            if (!_enabled || _grid == null) return true;
            return _grid.IsVisibleAt(worldX, worldZ);
        }

        public bool Enabled
        {
            get => _enabled;
            set { _enabled = value; Shader.SetGlobalVector(FogRect, value ? _rect : Vector4.zero); }
        }

        public void Init(int width, int height)
        {
            _grid = new FogGrid(width, height);
            _pixels = new byte[width * height];
            _texture = new Texture2D(width, height, TextureFormat.R8, false, true)
            {
                name = "Fog of war", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            };
            _rect = new Vector4(-width * 0.5f, -height * 0.5f, 1f / width, 1f / height);
            Shader.SetGlobalTexture(FogTex, _texture);
            Enabled = true;
            // Publish an all-fogged texture until the first Refresh builds the grid.
            for (var i = 0; i < _pixels.Length; i++) _pixels[i] = 0;
            _texture.SetPixelData(_pixels, 0);
            _texture.Apply(false);
            _built = false;
        }

        /// <summary>
        /// First call (engine FOWBuildFull): builds and commits immediately, snapping fade to clear/fogged.
        /// Later calls: one engine-style cycle with committed values lagging one refresh.
        /// shortcut: cycles run on the 0.1 s refresh timer with one-refresh commit lag instead of the engine's 3-phase
        /// (seed/X/Y) per-update sweep (~3 frames) and FillMaxNum 1000 object budget; upgrade for timing parity.
        /// </summary>
        public void Refresh()
        {
            if (_grid == null) return;
            var sources = new FogSource[Sources.Count];
            for (var i = 0; i < Sources.Count; i++)
            {
                var source = Sources[i];
                sources[i] = new FogSource(source.Position.x, source.Position.z, source.Radius);
            }
            if (!_built)
            {
                _grid.BuildFull(sources);
                _built = true;
            }
            else
            {
                _grid.Advance(sources);
            }
            _grid.UpdateFade(Time.time, LerpFactor);
            Publish();
        }

        private void Publish()
        {
            var visible = 0;
            for (var i = 0; i < _pixels.Length; i++)
            {
                if (_grid.Committed[i] > 0) visible++;
                _pixels[i] = (byte)Mathf.Clamp(Mathf.RoundToInt((1f - _grid.Fog[i]) * 255f), 0, 255);
            }
            VisibleTiles = visible;
            _texture.SetPixelData(_pixels, 0);
            _texture.Apply(false);
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F) && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))) Enabled = !Enabled;   // debug toggle; plain F fills squads
            if (_enabled && _built && _grid != null && _grid.UpdateFade(Time.time, LerpFactor)) Publish();
            if (!AutoRefresh || Time.realtimeSinceStartup < _next) return;
            _next = Time.realtimeSinceStartup + 0.1f;
            Refresh();
        }

        private void OnDestroy() => Shader.SetGlobalVector(FogRect, Vector4.zero);
    }
}
