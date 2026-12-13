using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Hussars.Formats
{
    /// <summary>An object a pattern places, relative to the pattern's stand point (see docs/formats/pattern.md).</summary>
    public sealed class PatternObject
    {
        public PatternObject(string race, string baseName, float x, float z, float upX, float upZ, float scale)
        {
            Race = race; BaseName = baseName; X = x; Z = z; UpX = upX; UpZ = upZ; Scale = scale;
        }

        public string Race { get; }
        public string BaseName { get; }
        public float X { get; }
        public float Z { get; }
        /// <summary>The object's facing on the ground plane; (1, 0) is the default.</summary>
        public float UpX { get; }
        public float UpZ { get; }
        public float Scale { get; }
    }

    /// <summary>One placement stamp: <c>data/pattern/NAME.pattern</c> plus its section in <c>pattern.lib</c>.</summary>
    public sealed class Pattern
    {
        internal Pattern(string name, int width, int height, bool[] mask, float[] heights, byte[] cells)
        {
            Name = name; Width = width; Height = height; Mask = mask; Heights = heights; Cells = cells;
        }

        public string Name { get; }
        /// <summary>Corner counts; the pattern covers (Width-1) x (Height-1) tiles.</summary>
        public int Width { get; }
        public int Height { get; }
        /// <summary>Per tile, row-major (x fastest), (Width-1) per row.</summary>
        public bool[] Mask { get; }
        /// <summary>Per corner, row-major, Width per row. Relative heights (edges are about 0).</summary>
        public float[] Heights { get; }
        /// <summary>Per tile, 24 bytes like the first 24 of a saved map cell: four corner tile IDs (0 = keep), a seed, padding, four floats.</summary>
        public byte[] Cells { get; }

        public const int CellBytes = 24;

        public bool MaskValue(int row, int col) =>
            row >= 0 && col >= 0 && row < Height - 1 && col < Width - 1 && Mask[row * (Width - 1) + col];

        public bool MaskStand { get; internal set; }
        public bool InverseMaskStand { get; internal set; }
        public bool HeightFieldStand { get; internal set; } = true;
        public bool HeightFieldReplace { get; internal set; }
        public float HeightFieldScale { get; internal set; } = 1;
        public float HeightFieldOffset { get; internal set; }
        public bool HeightFieldSmooth { get; internal set; }
        public int HeightFieldSmoothRadius { get; internal set; }
        public float HeightFieldSmoothFactor { get; internal set; } = 4;
        public bool TilesStand { get; internal set; } = true;
        public bool GameObjectsStand { get; internal set; } = true;
        public float ObjectsScale { get; internal set; } = 1;
        public float OffsetX { get; internal set; }
        public float OffsetZ { get; internal set; }
        public IReadOnlyList<PatternObject> Objects { get; internal set; } = Array.Empty<PatternObject>();
        /// <summary>Water fields of a lake pattern (pattern.lib <c>Waters</c>): position relative to the pattern, size in tiles, surface height Y.</summary>
        public IReadOnlyList<(float X, float Z, int Width, int Height, float Y)> Waters { get; internal set; } = Array.Empty<(float, float, int, int, float)>();
    }

    public static class PatternReader
    {
        /// <summary>
        /// Binary layout, all little-endian: u32 W, u32 H (corners); (W-1)(H-1) mask bytes; W*H f32 heights;
        /// (W-1)(H-1) 24-byte cells; 2(W-1) x 2(H-1) u32 half-tile collision; (W-1)(H-1) 13-byte cell tails.
        /// </summary>
        public static Pattern ReadBinary(byte[] data, string name)
        {
            var r = new BinaryCursor(data, name + ".pattern");
            var width = r.I32();
            var height = r.I32();
            if (width < 2 || height < 2 || width > 1024 || height > 1024) throw r.Error($"implausible pattern size {width}x{height}");
            var tiles = (width - 1) * (height - 1);
            var expected = 8L + tiles + 4L * width * height + (long)Pattern.CellBytes * tiles + 16L * tiles + 13L * tiles;
            if (data.Length != expected) throw r.Error($"size {data.Length}, expected {expected} for {width}x{height}");
            var mask = new bool[tiles];
            for (var i = 0; i < tiles; i++) mask[i] = data[8 + i] != 0;
            r.Position = 8 + tiles;
            var heights = new float[width * height];
            for (var i = 0; i < heights.Length; i++)
            {
                var h = r.F32();
                if (float.IsNaN(h) || float.IsInfinity(h)) throw r.Error("non-finite height");
                heights[i] = h;
            }
            var cells = new byte[Pattern.CellBytes * tiles];
            Buffer.BlockCopy(data, r.Position, cells, 0, cells.Length);
            return new Pattern(name, width, height, mask, heights, cells);
        }
    }

    /// <summary>
    /// The pattern library: settings and objects from <c>data/pattern/pattern.lib</c>, binaries loaded on first use.
    /// </summary>
    public sealed class PatternLibrary
    {
        private readonly StructText _text;
        private readonly Dictionary<string, StructSection> _sections = new Dictionary<string, StructSection>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Pattern?> _loaded = new Dictionary<string, Pattern?>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string>? _problems;

        public PatternLibrary(StructText text, List<string>? problems = null)
        {
            _text = text;
            _problems = problems;
            foreach (var s in text.Sections(@".\data\pattern\pattern.lib"))
            {
                var n = s.Get("Name");
                if (n != null && !_sections.ContainsKey(n)) _sections[n] = s;
            }
        }

        public int Count => _sections.Count;

        /// <summary>The named pattern, or null (and a problem) if its section or binary is missing or unreadable.</summary>
        public Pattern? Get(string name)
        {
            if (_loaded.TryGetValue(name, out var cached)) return cached;
            Pattern? p = null;
            var path = _text.MapPath($@".\data\pattern\{name}.pattern");
            if (!_sections.TryGetValue(name, out var s)) _problems?.Add($"pattern {name}: not in pattern.lib");
            else if (path == null) _problems?.Add($"pattern {name}: no .pattern file");
            else
            {
                try
                {
                    p = PatternReader.ReadBinary(File.ReadAllBytes(path), name);
                    Apply(p, s);
                }
                catch (InvalidDataException e)
                {
                    _problems?.Add(e.Message);
                    p = null;
                }
            }
            _loaded[name] = p;
            return p;
        }

        private static void Apply(Pattern p, StructSection s)
        {
            bool B(string k, bool d) => s.Get(k) is string v ? v.Equals("True", StringComparison.OrdinalIgnoreCase) : d;
            float F(string k, float d) => float.TryParse(s.Get(k), NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : d;
            p.MaskStand = B("PatternMaskStand", false);
            p.InverseMaskStand = B("PatternMaskReverceStand", false);
            p.HeightFieldStand = B("HeightFieldStand", true);
            p.HeightFieldReplace = B("HeightFieldReplace", false);
            p.HeightFieldScale = F("HeightFieldScale", 1);
            p.HeightFieldOffset = F("HeightFieldOffset", 0);
            p.HeightFieldSmooth = B("HeightFieldSmooth", false);
            p.HeightFieldSmoothRadius = (int)F("HeightFieldSmoothRadius", 0);
            p.HeightFieldSmoothFactor = F("HeightFieldSmoothFactor", 4);
            p.TilesStand = B("TilesStand", true);
            p.GameObjectsStand = B("GameObjectsStand", true);
            p.ObjectsScale = F("ObjectsScale", 1);
            p.OffsetX = F("OffsetX", 0);
            p.OffsetZ = F("OffsetZ", 0);
            var objects = new List<PatternObject>();
            for (var i = 0; s.Get($"Objects[{i}].BaseName") is string baseName; i++)
            {
                var o = $"Objects[{i}].";
                objects.Add(new PatternObject(s.Get(o + "RaceName") ?? "env", baseName,
                    F(o + "Position.X", 0), F(o + "Position.Z", 0), F(o + "Up.X", 1), F(o + "Up.Z", 0), F(o + "Scaling.X", 1)));
            }
            p.Objects = objects;
            var waters = new List<(float, float, int, int, float)>();
            for (var i = 0; s.Get($"Waters[{i}].Width") is string; i++)
            {
                var w = $"Waters[{i}].";
                waters.Add((F(w + "Position.X", 0), F(w + "Position.Z", 0), (int)F(w + "Width", 2), (int)F(w + "Height", 2), F(w + "Position.Y", 0)));
            }
            p.Waters = waters;
        }
    }
}
