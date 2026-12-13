using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Hussars.Importer;
using Hussars.Sim.MapGen;

namespace Hussars.Headless
{
    /// <summary><c>hussars-headless mapgen</c>: generate a random map and write a top-down preview PNG.</summary>
    internal static class MapGenCommand
    {
        public const string Usage =
            "  hussars-headless mapgen [--terrain 0-8|name] [--players N] [--seed N] [--size 0-3] [--relief 0-4] [--mines 0-2] [--winter|--desert] [--out map.png] [game-folder]";

        public static int Run(string[] args, Func<string?, GameInstall> findInstall)
        {
            var settings = new MapGenSettings();
            string output = "mapgen.png";
            string? folder = null;
            for (var i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
                switch (args[i])
                {
                    case "--terrain":
                        var t = Next();
                        var named = Array.FindIndex(GeneratorData.TerrainTypeNames, n => n.Equals(t, StringComparison.OrdinalIgnoreCase));
                        settings.TerrainType = named >= 0 ? named : int.Parse(t);
                        break;
                    case "--players": settings.Players = int.Parse(Next()); break;
                    case "--seed": settings.Seed = int.Parse(Next()); break;
                    case "--size": settings.MapSize = int.Parse(Next()); break;
                    case "--relief": settings.Relief = int.Parse(Next()); break;
                    case "--mines": settings.Mines = int.Parse(Next()); break;
                    case "--winter": settings.Winter = true; break;
                    case "--desert": settings.Desert = true; break;
                    case "--out": output = Next(); break;
                    default: folder = args[i]; break;
                }
            }
            var install = findInstall(folder);
            var problems = new List<string>();
            var sw = Stopwatch.StartNew();
            var data = GeneratorData.Load(install.Root, problems);
            var loaded = sw.Elapsed.TotalSeconds;
            var map = MapGenerator.Generate(data, settings);
            var t2 = sw.Elapsed.TotalSeconds - loaded;
            WritePreview(map, output);
            var types = map.Objects.GroupBy(o => o.Type).OrderByDescending(g => g.Count()).Take(8).Select(g => $"{g.Key} {g.Count()}");
            Console.WriteLine($"Map {map.Terrain.Width}x{map.Terrain.Height}, terrain {GeneratorData.TerrainTypeNames[map.TerrainType]} ({Path.GetFileName(map.Mask)}), relief {map.Relief}, mines {map.Mines}, seed {settings.Seed}");
            Console.WriteLine($"  {map.PatternCount} patterns stood, {map.Objects.Count} objects ({string.Join(", ", types)}, ...)");
            Console.WriteLine($"  starts: {string.Join("  ", map.Starts.Select(s => $"({s.X:0},{s.Z:0})"))}");
            foreach (var line in map.Log) Console.WriteLine($"  {line}");
            Console.WriteLine($"  loaded data in {loaded:0.0}s, generated in {t2:0.0}s; {problems.Count} problems");
            foreach (var p in problems.Where(p => !p.StartsWith("structtext", StringComparison.Ordinal)).Take(10)) Console.WriteLine($"    {p}");
            Console.WriteLine($"Wrote {output}");
            return 0;
        }

        /// <summary>Two pixels per tile: hill-shaded height, water by depth, then objects as dots and start points as red squares.</summary>
        private static void WritePreview(GeneratedMap map, string path)
        {
            const int scale = 2;
            var t = map.Terrain;
            int w = t.Width * scale, h = t.Height * scale;
            var rgb = new byte[w * h * 3];
            void Put(int px, int py, int r, int g, int b)
            {
                if (px < 0 || py < 0 || px >= w || py >= h) return;
                var o = ((h - 1 - py) * w + px) * 3; // north (+z) up
                rgb[o] = (byte)r; rgb[o + 1] = (byte)g; rgb[o + 2] = (byte)b;
            }
            for (var py = 0; py < h; py++)
                for (var px = 0; px < w; px++)
                {
                    float wx = (px + 0.5f) / scale - t.Width / 2f, wz = (py + 0.5f) / scale - t.Height / 2f;
                    var height = t.HeightAt(wx, wz);
                    var shade = Math.Max(0.35f, Math.Min(1.3f, 1 + (t.HeightAt(wx - 1, wz) - t.HeightAt(wx + 1, wz) + t.HeightAt(wx, wz - 1) - t.HeightAt(wx, wz + 1)) * 0.6f));
                    int tx = Math.Min(t.Width - 1, px / scale), tz = Math.Min(t.Height - 1, py / scale);
                    if (height < -0.25f && map.WaterTiles[tz * t.Width + tx])
                    {
                        var d = Math.Min(1, (-height - 0.25f) / 2.5f);
                        Put(px, py, (int)(70 - 50 * d), (int)(130 - 60 * d), (int)(170 - 40 * d));
                    }
                    else
                    {
                        var k = Math.Min(1, Math.Max(0, height / 3.5f));
                        Put(px, py, Clamp((110 + 90 * k) * shade), Clamp((140 + 40 * k) * shade), Clamp((70 + 70 * k) * shade));
                    }
                }
            foreach (var o in map.Objects)
            {
                var name = o.Type.ToLowerInvariant();
                var (r, g, b) = name.StartsWith("mine") ? (250, 210, 40)
                    : o.Category == "units" ? (255, 255, 255)
                    : name.Contains("stone") || name.Contains("rock") ? (150, 150, 150)
                    : name.Contains("pine") || name.Contains("fir") || name.Contains("spruce") || name.Contains("oak") || name.Contains("burch") || name.Contains("tree") || name.Contains("palm") ? (25, 70, 30)
                    : (-1, 0, 0);
                if (r < 0) continue;
                int px = (int)((o.X + t.Width / 2f) * scale), py = (int)((o.Z + t.Height / 2f) * scale);
                Put(px, py, r, g, b);
                if (name.StartsWith("mine")) { Put(px + 1, py, r, g, b); Put(px, py + 1, r, g, b); Put(px + 1, py + 1, r, g, b); }
            }
            foreach (var (sx, sz) in map.Starts)
                for (var dy = -4; dy <= 4; dy++)
                    for (var dx = -4; dx <= 4; dx++)
                        Put((int)((sx + t.Width / 2f) * scale) + dx, (int)((sz + t.Height / 2f) * scale) + dy, 220, 30, 30);
            File.WriteAllBytes(path, Png(rgb, w, h));
        }

        private static int Clamp(float v) => (int)Math.Max(0, Math.Min(255, v));

        private static byte[] Png(byte[] rgb, int w, int h)
        {
            using var raw = new MemoryStream();
            using (var z = new ZLibStream(raw, CompressionLevel.Fastest, true))
                for (var y = 0; y < h; y++)
                {
                    z.WriteByte(0);
                    z.Write(rgb, y * w * 3, w * 3);
                }
            using var png = new MemoryStream();
            png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
            var header = new byte[13];
            BE(header, 0, w); BE(header, 4, h); header[8] = 8; header[9] = 2;
            Chunk(png, "IHDR", header);
            Chunk(png, "IDAT", raw.ToArray());
            Chunk(png, "IEND", Array.Empty<byte>());
            return png.ToArray();
        }

        private static void BE(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        private static void Chunk(Stream s, string type, byte[] data)
        {
            var head = new byte[8];
            BE(head, 0, data.Length);
            for (var i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
            s.Write(head);
            s.Write(data);
            var crc = 0xFFFFFFFFu;
            foreach (var b in head.Skip(4).Concat(data))
            {
                crc ^= b;
                for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
            var tail = new byte[4];
            BE(tail, 0, (int)~crc);
            s.Write(tail);
        }
    }
}
