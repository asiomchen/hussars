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
        private readonly int[] _extra;    // overlap counts of stamped buildings and trees
        private byte[]? _tags;
        private readonly Dictionary<int, PathGrid> _water = new Dictionary<int, PathGrid>();
        private readonly Dictionary<int, FieldSearch> _fields = new Dictionary<int, FieldSearch>();

        /// <param name="blocked">Row-major by z: index cz * width + cx, cell (0,0) at world (-width/4, -height/4).</param>
        public PathGrid(int width, int height, bool[] blocked)
        {
            if (blocked.Length != width * height) throw new ArgumentException("blocked must have width * height cells", nameof(blocked));
            Width = width; Height = height; _blocked = blocked; _extra = new int[blocked.Length];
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

        /// <summary>Takes a dynamic block on <paramref name="cell"/>; several obstacles may share a cell, each removes its own.</summary>
        public void AddBlock(int cell)
        {
            if (cell < 0 || cell >= _extra.Length) return;
            if (_extra[cell]++ == 0) _fields.Clear();
        }

        /// <summary>Releases one dynamic block from <paramref name="cell"/>; terrain blocks are unaffected.</summary>
        public void RemoveBlock(int cell)
        {
            if (cell < 0 || cell >= _extra.Length || _extra[cell] == 0) return;
            if (--_extra[cell] == 0) _fields.Clear();
        }

        private bool BlockedCell(int cell) => _blocked[cell] || _extra[cell] > 0;

        /// <summary>Outside the map counts as blocked; includes stamped buildings, trees and stones.</summary>
        public bool Blocked(float x, float z)
        {
            var c = CellOf(x, z);
            return c < 0 || BlockedCell(c);
        }

        /// <summary>Base terrain/water collision only (no dynamic obstacles), for placement checks.</summary>
        public bool TerrainBlocked(float x, float z)
        {
            var c = CellOf(x, z);
            return c < 0 || _blocked[c];
        }

        /// <summary>Whether a cell index is blocked, including dynamic obstacles; out-of-range counts as blocked.</summary>
        public bool Blocked(int cell) => cell < 0 || cell >= _extra.Length || BlockedCell(cell);

        /// <summary>
        /// Cost to reach <paramref name="goal"/> from every cell (Dijkstra, 8 neighbours, no corner cutting); cached per goal.
        /// The search is resumable: it settles only as far as <paramref name="need"/> (a cell; -1 = the whole map), so a walker 20 tiles
        /// from its goal does not pay for the whole 640 x 640 grid. Settled cells hold their final cost; the rest must not be read
        /// (<see cref="NextCell"/> only looks at cells cheaper than the one asked about, and those are settled).
        /// </summary>
        public int[] Field(int goal, int need = -1)
        {
            if (!_fields.TryGetValue(goal, out var search))
            {
                // shortcut: the cache is dropped whole when it grows; an LRU or shared hierarchical fields when many goals are live (P7 orders)
                if (_fields.Count >= 64) _fields.Clear();
                _fields[goal] = search = new FieldSearch(_blocked.Length, goal);
            }
            Expand(search, need);
            return search.Cost;
        }

        private sealed class FieldSearch
        {
            public readonly int[] Cost;
            public readonly List<int>[] Bucket = new List<int>[Diagonal + 1];   // Dial's queue: costs in the frontier differ by at most 7
            public int Level = -1;   // every cell of true cost <= Level is settled
            public int Pending = 1;  // queued entries, stale ones included

            public FieldSearch(int cells, int goal)
            {
                Cost = new int[cells];
                Array.Fill(Cost, Unreachable);
                for (var i = 0; i < Bucket.Length; i++) Bucket[i] = new List<int>();
                Cost[goal] = 0;
                Bucket[0].Add(goal);
            }
        }

        private void Expand(FieldSearch s, int need)
        {
            while (s.Pending > 0 && (need < 0 || s.Cost[need] > s.Level))
            {
                var level = ++s.Level;
                var list = s.Bucket[level % s.Bucket.Length];
                for (var k = 0; k < list.Count; k++)   // steps are >= 5, so nothing lands in the list being read
                {
                    var cell = list[k];
                    if (s.Cost[cell] != level) continue;   // a cheaper way was found after this entry was queued
                    int cx = cell % Width, cz = cell / Width;
                    foreach (var (dx, dz, step) in Neighbours)
                    {
                        int nx = cx + dx, nz = cz + dz;
                        if (nx < 0 || nz < 0 || nx >= Width || nz >= Height) continue;
                        var n = nz * Width + nx;
                        if (BlockedCell(n) || (dx != 0 && dz != 0 && (BlockedCell(cz * Width + nx) || BlockedCell(nz * Width + cx)))) continue;
                        var c = level + step;
                        if (c >= s.Cost[n]) continue;
                        s.Cost[n] = c;
                        s.Bucket[c % s.Bucket.Length].Add(n);
                        s.Pending++;
                    }
                }
                s.Pending -= list.Count;
                list.Clear();
            }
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
                if (BlockedCell(n) || field[n] >= bestCost) continue;
                if (dx != 0 && dz != 0 && (BlockedCell(cz * Width + nx) || BlockedCell(nz * Width + cx))) continue;
                best = n; bestCost = field[n];
            }
            return best;
        }
    }
}
