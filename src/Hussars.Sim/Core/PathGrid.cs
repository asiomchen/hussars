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

        public const byte TagWater = 2;   // MapGenerator collision byte: 1 steep slope, 2 water (not an engine collision tag)
        // Engine collision tags (gc_collisiontag_* in prop/script data) and the path probes that read them:
        // land path uses gc_top_PathPriority = 70 with ctpoGreater, so a cell passes iff tag < 70; water path uses
        // ctpoEqual with 87; the topology zone build probe uses gc_top_TopologyPriority = 90.
        public const int LandPathPriority = 70, TopologyPriority = 90;
        public const int CollisionTagLand = 0, CollisionTagBridge = 10, CollisionTagBuilding = 80, CollisionTagStretchland = 85,
            CollisionTagWater = 87, CollisionTagWall = 95, CollisionTagTerrain = 101, CollisionTagLandBorder = 109, CollisionTagWaterBorder = 110;
        private readonly bool[] _blocked;
        private readonly int[] _extra;    // overlap counts of dynamic obstacles: building masks (tag 80) and locally approximated tree/stone cells (no tag)
        private readonly int[] _tagMax;   // highest engine collision tag stamped dynamically on each cell
        private readonly Dictionary<int, List<(int Tag, int Count)>> _cellTags = new Dictionary<int, List<(int Tag, int Count)>>();
        private byte[]? _tags;
        private readonly Dictionary<int, PathGrid> _water = new Dictionary<int, PathGrid>();
        private const long FieldCacheBudgetBytes = 128L * 1024 * 1024;   // 81 fields at 640x640, 20 at 1280x1280
        private readonly Dictionary<int, FieldSearch> _fields = new Dictionary<int, FieldSearch>();
        private readonly List<int> _staleFields = new List<int>();
        private readonly int _maxFields;
        private long _fieldClock;

        /// <param name="blocked">Row-major by z: index cz * width + cx, cell (0,0) at world (-width/4, -height/4).</param>
        public PathGrid(int width, int height, bool[] blocked)
        {
            if (blocked.Length != width * height) throw new ArgumentException("blocked must have width * height cells", nameof(blocked));
            Width = width; Height = height; _blocked = blocked; _extra = new int[blocked.Length]; _tagMax = new int[blocked.Length];
            _maxFields = (int)Math.Max(8, Math.Min(128, FieldCacheBudgetBytes / ((long)blocked.Length * sizeof(int))));
        }

        /// <summary>Land path probe priority 70 (gc_top_PathPriority) with ctpoGreater: a cell passes iff its effective tag is below 70.</summary>
        public static bool PassesLandPath(int collisionTag) => collisionTag < LandPathPriority;
        /// <summary>Water path probe uses ctpoEqual with tag 87.</summary>
        public static bool PassesWaterPath(int collisionTag) => collisionTag == CollisionTagWater;
        /// <summary>Topology zone build probe priority 90 (gc_top_TopologyPriority) with ctpoGreater.</summary>
        public static bool PassesTopology(int collisionTag) => collisionTag < TopologyPriority;
        /// <summary>Maps the generated map's collision byte (0 land, 1 steep slope, 2 water) to its engine collision tag.</summary>
        public static int CollisionTagOfMapCollision(byte collision) =>
            collision == 0 ? CollisionTagLand : collision == TagWater ? CollisionTagWater : CollisionTagTerrain;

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
                            open = x >= 0 && z >= 0 && x < Width && z < Height && PassesWaterPath(CollisionTagAt(z * Width + x));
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

        /// <summary>
        /// Takes a dynamic block on <paramref name="cell"/>; several obstacles may share a cell, each removes its own.
        /// <paramref name="collisionTag"/> is the engine tag the obstacle writes (buildings 80); tree/stone locality blocks pass none.
        /// </summary>
        public void AddBlock(int cell, int collisionTag = CollisionTagLand)
        {
            if (cell < 0 || cell >= _extra.Length) return;
            if (_extra[cell]++ == 0 && !_blocked[cell]) BlockChanged(cell, added: true);
            if (collisionTag <= 0) return;
            if (!_cellTags.TryGetValue(cell, out var layers)) _cellTags[cell] = layers = new List<(int Tag, int Count)>();
            for (var i = 0; i < layers.Count; i++)
                if (layers[i].Tag == collisionTag)
                {
                    layers[i] = (collisionTag, layers[i].Count + 1);
                    if (collisionTag > _tagMax[cell]) _tagMax[cell] = collisionTag;
                    return;
                }
            layers.Add((collisionTag, 1));
            if (collisionTag > _tagMax[cell]) _tagMax[cell] = collisionTag;
        }

        /// <summary>Releases one dynamic block from <paramref name="cell"/>; terrain blocks are unaffected.</summary>
        public void RemoveBlock(int cell, int collisionTag = CollisionTagLand)
        {
            if (cell < 0 || cell >= _extra.Length || _extra[cell] == 0) return;
            if (--_extra[cell] == 0 && !_blocked[cell]) BlockChanged(cell, added: false);
            if (collisionTag <= 0 || !_cellTags.TryGetValue(cell, out var layers)) return;
            for (var i = 0; i < layers.Count; i++)
            {
                if (layers[i].Tag != collisionTag) continue;
                if (layers[i].Count > 1) layers[i] = (collisionTag, layers[i].Count - 1);
                else layers.RemoveAt(i);
                break;
            }
            if (layers.Count == 0) { _cellTags.Remove(cell); _tagMax[cell] = 0; return; }
            var max = 0;
            foreach (var layer in layers) if (layer.Tag > max) max = layer.Tag;
            _tagMax[cell] = max;
        }

        /// <summary>Engine collision tag of a cell: base terrain/water tag plus the highest stamped layer (GetMapCollisionTag, layers included); 0 out of bounds.</summary>
        public int CollisionTagAt(int cell)
        {
            if (cell < 0 || cell >= _extra.Length) return CollisionTagLand;
            var tag = _tags != null ? CollisionTagOfMapCollision(_tags[cell]) : (_blocked[cell] ? CollisionTagTerrain : CollisionTagLand);
            return Math.Max(tag, _tagMax[cell]);
        }

        public int CollisionTagAt(float x, float z)
        {
            var cell = CellOf(x, z);
            return cell < 0 ? CollisionTagLand : CollisionTagAt(cell);
        }

        private bool BlockedCell(int cell) => _blocked[cell] || _extra[cell] > 0;

        /// <summary>
        /// Keeps cached fields whose settled region (true cost &lt;= Level) is untouched by a dynamic block change.
        /// That region is final for the old grid; if the cell nor any of its 8 neighbours is settled, no settled cost,
        /// shortest-path edge or already-expanded frontier step can depend on the cell, and later expansion reads
        /// <see cref="BlockedCell"/> live. An added block must still drop an unsettled tentative cost so Expand cannot
        /// later settle a blocked cell.
        /// </summary>
        private void BlockChanged(int cell, bool added)
        {
            int cx = cell % Width, cz = cell / Width;
            _staleFields.Clear();
            foreach (var pair in _fields)
            {
                var search = pair.Value;
                var touched = false;
                for (var dz = -1; dz <= 1 && !touched; dz++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        int nx = cx + dx, nz = cz + dz;
                        if (nx < 0 || nz < 0 || nx >= Width || nz >= Height) continue;
                        if (search.IsSettled(nz * Width + nx)) { touched = true; break; }
                    }
                if (touched) { _staleFields.Add(pair.Key); continue; }
                if (added && search.Cost[cell] != Unreachable) search.Cost[cell] = Unreachable;
            }
            foreach (var goal in _staleFields) _fields.Remove(goal);
        }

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
                if (_fields.Count >= _maxFields)
                {
                    var oldestGoal = 0;
                    var oldestUsed = long.MaxValue;
                    foreach (var pair in _fields)
                        if (pair.Value.LastUsed < oldestUsed) { oldestUsed = pair.Value.LastUsed; oldestGoal = pair.Key; }
                    _fields.Remove(oldestGoal);
                }
                _fields[goal] = search = new FieldSearch(_blocked.Length, goal);
            }
            search.LastUsed = ++_fieldClock;
            Expand(search, need);
            return search.Cost;
        }

        private sealed class FieldSearch
        {
            public readonly int[] Cost;
            public readonly List<int>[] Bucket = new List<int>[Diagonal + 1];   // Dial's queue: costs in the frontier differ by at most 7
            public int Level = -1;   // every cell of true cost <= Level is settled
            public int Pending = 1;  // queued entries, stale ones included
            public long LastUsed;

            public FieldSearch(int cells, int goal)
            {
                Cost = new int[cells];
                Array.Fill(Cost, Unreachable);
                for (var i = 0; i < Bucket.Length; i++) Bucket[i] = new List<int>();
                Cost[goal] = 0;
                Bucket[0].Add(goal);
            }

            public bool IsSettled(int cell) => Level >= 0 && Cost[cell] <= Level;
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
