using System;
using System.Collections.Generic;

namespace Hussars.Sim
{
    /// <summary>
    /// Land (or, from <see cref="ForWater"/>, water) passability on the game's half-tile collision grid (map.md, mapgen.md), with flow fields to a goal cell.
    /// World coordinates are tiles from the map centre, like everything else in the simulation.
    /// </summary>
    public sealed class PathGrid
    {
        public const float CellSize = 0.5f;
        private const int Straight = 5, Diagonal = 7;   // integer costs keep fields identical on every run
        public const int Unreachable = int.MaxValue;

        private static readonly (int Dx, int Dz, int Cost)[] Neighbours =
        {
            (1, 0, Straight), (-1, 0, Straight), (0, 1, Straight), (0, -1, Straight),
            (1, 1, Diagonal), (-1, 1, Diagonal), (1, -1, Diagonal), (-1, -1, Diagonal),
        };

        public const byte TagWater = 2;   // MapGenerator: 1 steep slope, 2 water
        private readonly bool[] _blocked;
        private byte[]? _tags;
        private readonly Dictionary<int, PathGrid> _water = new Dictionary<int, PathGrid>();
        private readonly Dictionary<int, int[]> _fields = new Dictionary<int, int[]>();

        /// <param name="blocked">Row-major by z: index cz * width + cx, cell (0,0) at world (-width/4, -height/4).</param>
        public PathGrid(int width, int height, bool[] blocked)
        {
            if (blocked.Length != width * height) throw new ArgumentException("blocked must have width * height cells", nameof(blocked));
            Width = width; Height = height; _blocked = blocked;
        }

        /// <summary>A generated map's collision: water and steep slopes block (byte != 0).</summary>
        public static PathGrid FromCollision(int mapWidth, int mapHeight, byte[] collision)
        {
            var blocked = new bool[collision.Length];
            for (var i = 0; i < blocked.Length; i++) blocked[i] = collision[i] != 0;
            return new PathGrid(2 * mapWidth, 2 * mapHeight, blocked) { _tags = collision };
        }

        /// <summary>
        /// Where ships go: water cells with water everywhere within <paramref name="clearance"/> cells (a disc), so a hull of
        /// that radius fits. Built once per clearance from the collision tags; without tags (a hand-made grid) nothing is water.
        /// </summary>
        public PathGrid ForWater(int clearance)
        {
            if (_water.TryGetValue(clearance, out var grid)) return grid;
            var blocked = new bool[_blocked.Length];
            for (var cz = 0; cz < Height; cz++)
                for (var cx = 0; cx < Width; cx++)
                {
                    var open = _tags != null;
                    for (var dz = -clearance; open && dz <= clearance; dz++)
                        for (var dx = -clearance; open && dx <= clearance; dx++)
                        {
                            if (dx * dx + dz * dz > clearance * clearance) continue;
                            int x = cx + dx, z = cz + dz;
                            open = x >= 0 && z >= 0 && x < Width && z < Height && _tags![z * Width + x] == TagWater;
                        }
                    blocked[cz * Width + cx] = !open;
                }
            return _water[clearance] = new PathGrid(Width, Height, blocked);
        }

        public int Width { get; }
        public int Height { get; }

        public int CellOf(float x, float z)
        {
            int cx = (int)Math.Floor(x / CellSize + Width / 2), cz = (int)Math.Floor(z / CellSize + Height / 2);
            return cx < 0 || cz < 0 || cx >= Width || cz >= Height ? -1 : cz * Width + cx;
        }

        public (float X, float Z) CentreOf(int cell) =>
            ((cell % Width - Width / 2 + 0.5f) * CellSize, (cell / Width - Height / 2 + 0.5f) * CellSize);

        /// <summary>Outside the map counts as blocked.</summary>
        public bool Blocked(float x, float z)
        {
            var c = CellOf(x, z);
            return c < 0 || _blocked[c];
        }

        /// <summary>Cost to reach <paramref name="goal"/> from every cell (Dijkstra, 8 neighbours, no corner cutting); cached per goal.</summary>
        public int[] Field(int goal)
        {
            if (_fields.TryGetValue(goal, out var field)) return field;
            // shortcut: the cache is dropped whole when it grows; an LRU or shared hierarchical fields when many goals are live (P7 orders)
            if (_fields.Count >= 64) _fields.Clear();
            field = new int[_blocked.Length];
            for (var i = 0; i < field.Length; i++) field[i] = Unreachable;
            var open = new SortedSet<(int Cost, int Cell)>();
            field[goal] = 0;
            open.Add((0, goal));
            while (open.Count > 0)
            {
                var (cost, cell) = open.Min;
                open.Remove(open.Min);
                if (cost > field[cell]) continue;
                int cx = cell % Width, cz = cell / Width;
                foreach (var (dx, dz, step) in Neighbours)
                {
                    int nx = cx + dx, nz = cz + dz;
                    if (nx < 0 || nz < 0 || nx >= Width || nz >= Height) continue;
                    var n = nz * Width + nx;
                    if (_blocked[n] || (dx != 0 && dz != 0 && (_blocked[cz * Width + nx] || _blocked[nz * Width + cx]))) continue;
                    var c = cost + step;
                    if (c >= field[n]) continue;
                    open.Remove((field[n], n));
                    field[n] = c;
                    open.Add((c, n));
                }
            }
            _fields[goal] = field;
            return field;
        }

        /// <summary>The neighbour of <paramref name="cell"/> that is cheapest towards the goal, or -1 when none is (unreachable or already there).</summary>
        public int NextCell(int[] field, int cell)
        {
            int cx = cell % Width, cz = cell / Width, best = -1, bestCost = field[cell];
            foreach (var (dx, dz, _) in Neighbours)
            {
                int nx = cx + dx, nz = cz + dz;
                if (nx < 0 || nz < 0 || nx >= Width || nz >= Height) continue;
                var n = nz * Width + nx;
                if (field[n] >= bestCost) continue;
                if (dx != 0 && dz != 0 && (_blocked[cz * Width + nx] || _blocked[nz * Width + cx])) continue;
                best = n; bestCost = field[n];
            }
            return best;
        }
    }
}
