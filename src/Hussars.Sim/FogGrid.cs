using System;

namespace Hussars.Sim
{
    /// <summary>
    /// One player's fog of war on a tile grid. Tiles are unit squares; (x, z) is in tile units from the map corner.
    /// Row-major by z, so <see cref="Cells"/> uploads straight into a texture.
    /// </summary>
    public sealed class FogGrid
    {
        public const byte Unexplored = 0, Explored = 1, Visible = 2;

        public int Width { get; }
        public int Height { get; }
        public byte[] Cells { get; }

        public FogGrid(int width, int height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Grid must be non-empty");
            Width = width; Height = height;
            Cells = new byte[width * height];
        }

        /// <summary>Start of a visibility pass: what was visible is now only remembered.</summary>
        public void BeginFrame()
        {
            for (var i = 0; i < Cells.Length; i++)
                if (Cells[i] == Visible) Cells[i] = Explored;
        }

        /// <summary>True when the tile (tx, tz) is in current sight (not only remembered).</summary>
        public bool IsVisible(int tx, int tz) => tx >= 0 && tz >= 0 && tx < Width && tz < Height && Cells[tz * Width + tx] == Visible;

        /// <summary>Makes every tile whose centre lies within <paramref name="radius"/> of (x, z) visible.</summary>
        public void Reveal(float x, float z, float radius)
        {
            var r2 = radius * radius;
            var z0 = Math.Max(0, (int)Math.Floor(z - radius));
            var z1 = Math.Min(Height - 1, (int)Math.Ceiling(z + radius));
            var x0 = Math.Max(0, (int)Math.Floor(x - radius));
            var x1 = Math.Min(Width - 1, (int)Math.Ceiling(x + radius));
            for (var tz = z0; tz <= z1; tz++)
                for (var tx = x0; tx <= x1; tx++)
                {
                    float dx = tx + 0.5f - x, dz = tz + 0.5f - z;
                    if (dx * dx + dz * dz <= r2) Cells[tz * Width + tx] = Visible;
                }
        }
    }
}
