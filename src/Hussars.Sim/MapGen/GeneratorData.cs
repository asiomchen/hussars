using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Hussars.Formats;

namespace Hussars.Sim.MapGen
{
    /// <summary>A pattern group from <c>generator.cfg</c>: candidate patterns with selection weights.</summary>
    public sealed class PatternGroup
    {
        public PatternGroup(string name, IReadOnlyList<(string Pattern, double Freq)> patterns)
        {
            Name = name; Patterns = patterns;
        }

        public string Name { get; }
        public IReadOnlyList<(string Pattern, double Freq)> Patterns { get; }
    }

    /// <summary>Everything the random map generator reads from the user's install. Load once, generate many maps.</summary>
    public sealed class GeneratorData
    {
        private GeneratorData(StructText text, PatternLibrary patterns, IReadOnlyList<string> terrainTypes,
            IReadOnlyList<PatternGroup> groups, IReadOnlyDictionary<string, int> tiles, int tileCount, RgbaImage low, RgbaImage high)
        {
            Text = text; Patterns = patterns; TerrainTypes = terrainTypes; Groups = groups; Tiles = tiles; TileCount = tileCount;
            LowGround = low; HighGround = high;
        }

        public StructText Text { get; }
        public PatternLibrary Patterns { get; }
        /// <summary>Mask folders (game paths) by terrain type: 0 Land … 8 Rivers (<c>TerrainTypesDLC5</c>, used since data version 91).</summary>
        public IReadOnlyList<string> TerrainTypes { get; }
        public IReadOnlyList<PatternGroup> Groups { get; }
        /// <summary>Summer tile block name to tile ID (index in <c>terrain.presets</c>).</summary>
        public IReadOnlyDictionary<string, int> Tiles { get; }
        public int TileCount { get; }
        /// <summary><c>gen/bitmap/ext/tile_lowground.bmp</c> and <c>tile_highground.bmp</c>: base tile ID = red / 2.</summary>
        public RgbaImage LowGround { get; }
        public RgbaImage HighGround { get; }

        public static readonly string[] TerrainTypeNames =
            { "Land", "Mediterranean", "Peninsulas", "Islands", "Continents", "Continent", "Coastal", "Lakes", "Rivers" };

        /// <param name="root">The game root (the folder containing <c>data</c>).</param>
        public static GeneratorData Load(string root, List<string>? problems = null)
        {
            var text = new StructText(root, problems);
            var gen = text.Sections(@".\data\game\var\generator.cfg").FirstOrDefault(s => s.Name == "generator")
                ?? throw new InvalidDataException("generator.cfg has no generator section");
            var types = new List<string>();
            for (var i = 0; gen.Get($"TerrainTypesDLC5[{i}].path") is string p; i++) types.Add(p);
            if (types.Count == 0) throw new InvalidDataException("generator.cfg lists no terrain types");
            var groups = new List<PatternGroup>();
            for (var g = 0; gen.Get($"Patterns[{g}].Name") is string name; g++)
            {
                var list = new List<(string, double)>();
                for (var k = 0; gen.Get($"Patterns[{g}].PatternList[{k}].Pattern") is string pattern; k++)
                {
                    var f = gen.Get($"Patterns[{g}].PatternList[{k}].Freq");
                    // _misc_GetOrCreateGeneratorParser: a missing Freq counts as 1
                    list.Add((pattern, double.TryParse(f, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 1));
                }
                groups.Add(new PatternGroup(name, list));
            }
            var presets = text.Sections(@".\data\terrain\tiles\terrain.presets").FirstOrDefault(s => s.Get("SetName") == "Summer")
                ?? throw new InvalidDataException("terrain.presets has no Summer set");
            var tiles = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var count = 0;
            for (; presets.Get($"Blocks[{count}].TileBlock") is string block; count++)
                if (!tiles.ContainsKey(block)) tiles[block] = count;
            RgbaImage Bitmap(string game) => ImageReader.Read(text.MapPath(game) ?? throw new FileNotFoundException(game));
            return new GeneratorData(text, new PatternLibrary(text, problems), types, groups, tiles, count,
                Bitmap(@".\data\gen\bitmap\ext\tile_lowground.bmp"), Bitmap(@".\data\gen\bitmap\ext\tile_highground.bmp"));
        }

        /// <summary>The mask files (full paths, sorted) in a terrain type's folder.</summary>
        public IReadOnlyList<string> MaskFiles(int terrainType)
        {
            var dir = Text.MapPath(TerrainTypes[terrainType]);
            if (dir == null || !Directory.Exists(dir)) return Array.Empty<string>();
            return Directory.EnumerateFiles(dir)
                .Where(f => f.EndsWith(".tga", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
