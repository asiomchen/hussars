using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.Formats;
using Hussars.Sim;

namespace Hussars.Headless.ParityRun
{
    /// <summary>
    /// Numbers that describe a map without needing the same random seed: water share, height spread, trees and stones per 100
    /// tiles, mines and their distance from the start points, and how far apart the start points are. The same function
    /// measures our generated maps and the original's saved <c>.map</c> files (P6, <c>maps.csv</c>).
    /// </summary>
    public static class MapStats
    {
        /// <summary>Corner heights below this are water (the generator's <c>TextureMap</c> cWaterHeight).</summary>
        public const float WaterHeight = -0.25f;

        public static readonly string[] Measures = { "water_share", "height_sd", "trees_per_100", "stones_per_100", "mines", "mine_dist", "start_spacing" };

        public static Dictionary<string, double> Compute(MapTerrain terrain, IReadOnlyList<MapObject> objects, IReadOnlyList<(float X, float Z)> starts)
        {
            var heights = terrain.Heights;
            var water = heights.Count(h => h < WaterHeight);
            var mean = heights.Average();
            var sd = Math.Sqrt(heights.Sum(h => (h - mean) * (double)(h - mean)) / heights.Length);
            var tiles = (double)terrain.Width * terrain.Height;
            var trees = 0; var stones = 0;
            var mines = new List<MapObject>();
            foreach (var o in objects)
            {
                if (IsMine(o.Type)) { mines.Add(o); continue; }
                var kind = World.ResourceTypeOf(o.Type);
                if (kind == PlayerState.Wood) trees++;
                else if (kind == PlayerState.Stone) stones++;
            }
            double mineDist = 0;
            if (mines.Count > 0 && starts.Count > 0)
                mineDist = starts.Average(s => mines.Min(m => Math.Sqrt((m.X - s.X) * (double)(m.X - s.X) + (m.Z - s.Z) * (double)(m.Z - s.Z))));
            double spacing = 0;
            if (starts.Count > 1)
                spacing = starts.Average(s => starts.Where(t => !t.Equals(s)).Min(t => Math.Sqrt((t.X - s.X) * (double)(t.X - s.X) + (t.Z - s.Z) * (double)(t.Z - s.Z))));
            return new Dictionary<string, double>
            {
                ["water_share"] = (double)water / heights.Length,
                ["height_sd"] = sd,
                ["trees_per_100"] = trees / tiles * 100,
                ["stones_per_100"] = stones / tiles * 100,
                ["mines"] = mines.Count,
                ["mine_dist"] = mineDist,
                ["start_spacing"] = spacing,
            };
        }

        public static bool IsMine(string type) => type.StartsWith("mine", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Start points of a saved map: the centre of each owner's units. Our generator knows its starts; the original's file has
        /// only objects, so both sides use the objects' owners where the file has them.
        /// </summary>
        public static List<(float X, float Z)> StartsFromUnits(IReadOnlyList<MapObject> objects) =>
            objects.Where(o => o.Category.Equals("units", StringComparison.OrdinalIgnoreCase) && o.Owner != "")
                .GroupBy(o => o.Owner).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => (g.Average(o => o.X), g.Average(o => o.Z))).ToList();
    }
}
