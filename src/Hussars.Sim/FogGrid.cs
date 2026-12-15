using System;
using System.Collections.Generic;

namespace Hussars.Sim
{
    /// <summary>A vision source in map-centred tile coordinates; <see cref="Radius"/> is in tiles (script floor value).</summary>
    public readonly struct FogSource
    {
        public readonly float X;
        public readonly float Z;
        public readonly float Radius;

        public FogSource(float x, float z, float radius)
        {
            X = x;
            Z = z;
            Radius = radius;
        }
    }

    /// <summary>
    /// One player's fog of war, matching the engine's tile strength grid: one cell per full map tile,
    /// centred mapping cell = Floor(mapDim/2 + worldCoord), strength = max over sources of
    /// max(0, R - Round(Euclidean distance in cells)). A cell is visible iff committed strength &gt; 0.
    /// No explored/remembered state: each cycle recomputes every cell. Use one grid per player/team.
    /// Row-major by z, so <see cref="Fog"/> and <see cref="Committed"/> index as [tz * Width + tx].
    /// </summary>
    public sealed class FogGrid
    {
        public int Width { get; }
        public int Height { get; }

        /// <summary>Committed strength per cell (what visibility queries/GetFOWLOSData see).</summary>
        public int[] Committed { get; }

        /// <summary>Strength computed by the latest cycle; committed at the start of the next cycle.</summary>
        public int[] Current { get; }

        /// <summary>Per-cell renderer fade: 0 clear .. 1 fogged (engine TFOWLerpInfo current fog).</summary>
        public float[] Fog { get; }

        private readonly float[] _fadeStart;
        private readonly float[] _fadeTarget;
        private readonly float[] _fadeTime;

        public FogGrid(int width, int height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Grid must be non-empty");
            Width = width;
            Height = height;
            var n = width * height;
            Committed = new int[n];
            Current = new int[n];
            Fog = new float[n];
            _fadeStart = new float[n];
            _fadeTarget = new float[n];
            _fadeTime = new float[n];
        }

        /// <summary>Engine cell X mapping: Floor(mapWidth/2 + worldX), world tiles from the map centre.</summary>
        public int CellX(float worldX) => (int)Math.Floor(Width * 0.5 + worldX);

        /// <summary>Engine cell Z mapping: Floor(mapHeight/2 + worldZ), world tiles from the map centre.</summary>
        public int CellZ(float worldZ) => (int)Math.Floor(Height * 0.5 + worldZ);

        /// <summary>Committed strength at a world tile position; out of bounds is 0.</summary>
        public int StrengthAt(float worldX, float worldZ) => Strength(CellX(worldX), CellZ(worldZ));

        /// <summary>Committed strength at a cell; out of bounds is 0.</summary>
        public int Strength(int tx, int tz) =>
            tx >= 0 && tz >= 0 && tx < Width && tz < Height ? Committed[tz * Width + tx] : 0;

        /// <summary>True when the world tile position is in current sight (committed strength &gt; 0).</summary>
        public bool IsVisibleAt(float worldX, float worldZ) => StrengthAt(worldX, worldZ) > 0;

        /// <summary>True when the cell is in current sight (committed strength &gt; 0).</summary>
        public bool IsVisible(int tx, int tz) => Strength(tx, tz) > 0;

        /// <summary>
        /// One engine fog cycle: commit the previous cycle's values, then compute the new strength grid.
        /// Visibility queries keep returning the previous commit until the next <see cref="Advance"/>.
        /// </summary>
        public void Advance(IReadOnlyList<FogSource> sources)
        {
            Array.Copy(Current, Committed, Current.Length);
            Compute(sources);
        }

        /// <summary>Engine FOWBuildFull: compute and commit immediately, and snap the fade to its targets.</summary>
        public void BuildFull(IReadOnlyList<FogSource> sources)
        {
            Compute(sources);
            Array.Copy(Current, Committed, Current.Length);
            SnapFade();
        }

        private void Compute(IReadOnlyList<FogSource> sources)
        {
            Array.Clear(Current, 0, Current.Length);
            for (var s = 0; s < sources.Count; s++)
            {
                var source = sources[s];
                var radius = (int)Math.Floor(source.Radius);
                if (radius <= 0) continue;   // dead/hidden/unbuilt objects return 0 from _unit_GetVision and never seed
                var sx = CellX(source.X);
                var sz = CellZ(source.Z);
                if (sx < 0 || sz < 0 || sx >= Width || sz >= Height) continue;
                var x0 = Math.Max(0, sx - radius);
                var x1 = Math.Min(Width - 1, sx + radius);
                var z0 = Math.Max(0, sz - radius);
                var z1 = Math.Min(Height - 1, sz + radius);
                for (var tz = z0; tz <= z1; tz++)
                    for (var tx = x0; tx <= x1; tx++)
                    {
                        var dx = tx - sx;
                        var dz = tz - sz;
                        var d = (int)Math.Round(Math.Sqrt(dx * dx + dz * dz));
                        var value = radius - d;
                        var i = tz * Width + tx;
                        if (value > Current[i]) Current[i] = value;
                    }
            }
        }

        /// <summary>Engine FOWBuildFull init: fade cells start at their current target with no transition.</summary>
        public void SnapFade()
        {
            for (var i = 0; i < Fog.Length; i++)
            {
                var target = Committed[i] > 0 ? 0f : 1f;
                Fog[i] = target;
                _fadeStart[i] = target;
                _fadeTarget[i] = target;
                _fadeTime[i] = 0f;
            }
        }

        /// <summary>
        /// Updates the per-cell fade target (0 clear when committed strength &gt; 0, else 1 fogged) and the timestamp
        /// lerp frac = clamp((now - startTime) * lerpFactor, 0, 1), clamped between start and target.
        /// Returns true when any cell changed.
        /// </summary>
        public bool UpdateFade(float now, float lerpFactor = 1f)
        {
            var changed = false;
            for (var i = 0; i < Fog.Length; i++)
            {
                var target = Committed[i] > 0 ? 0f : 1f;
                if (target != _fadeTarget[i])
                {
                    _fadeStart[i] = Fog[i];
                    _fadeTarget[i] = target;
                    _fadeTime[i] = now;
                    changed = true;
                }
                var frac = Math.Min(1f, Math.Max(0f, (now - _fadeTime[i]) * lerpFactor));
                var start = _fadeStart[i];
                var end = _fadeTarget[i];
                var value = start + (end - start) * frac;
                if (end < start) value = Math.Max(end, value);
                else if (end > start) value = Math.Min(end, value);
                if (value != Fog[i])
                {
                    Fog[i] = value;
                    changed = true;
                }
            }
            return changed;
        }
    }
}
