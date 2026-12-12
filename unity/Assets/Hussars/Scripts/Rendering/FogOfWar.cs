#nullable enable
using System.Collections.Generic;
using Hussars.Sim;
using UnityEngine;

namespace Hussars.Game.Rendering
{
    /// <summary>
    /// Player fog of war: reveals tiles around <see cref="Sources"/> and publishes them to the terrain, water and actor
    /// shaders (HussarsFog.hlsl) as a map-sized texture. F toggles it.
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

        private bool _enabled;

        public int VisibleTiles { get; private set; }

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
            Refresh();
        }

        /// <summary>Recomputes what is visible now and uploads it. Explored tiles stay remembered.</summary>
        public void Refresh()
        {
            _grid.BeginFrame();
            foreach (var (position, radius) in Sources)
                _grid.Reveal(position.x - _rect.x, position.z - _rect.y, radius);
            VisibleTiles = 0;
            for (var i = 0; i < _pixels.Length; i++)
            {
                _pixels[i] = (byte)(_grid.Cells[i] * 127.5f); // 0, 127, 255
                if (_grid.Cells[i] == FogGrid.Visible) VisibleTiles++;
            }
            _texture.SetPixelData(_pixels, 0);
            _texture.Apply(false);
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F)) Enabled = !Enabled;
            if (Time.realtimeSinceStartup < _next) return;
            _next = Time.realtimeSinceStartup + 0.1f;
            Refresh();
        }

        private void OnDestroy() => Shader.SetGlobalVector(FogRect, Vector4.zero);
    }
}
