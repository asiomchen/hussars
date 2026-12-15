using System;
using System.IO;
using System.Linq;
using Hussars.Formats;
using Hussars.Sim.MapGen;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>Image and pattern readers, and the random map generator on a tiny synthetic install written for these tests.</summary>
    public sealed class MapGeneratorTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "hussars-gen-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }

        [Fact]
        public void ReadsRleTgaBottomUpAndBmp()
        {
            // 2x2 RLE, bottom-left origin: bottom row red red (run), top row blue green (raw)
            var tga = new byte[18];
            tga[2] = 10; tga[12] = 2; tga[14] = 2; tga[16] = 24;
            var body = new byte[] { 0x81, 0, 0, 255, 0x01, 255, 0, 0, 0, 255, 0 };
            var img = ImageReader.ReadTga(tga.Concat(body).ToArray());
            Assert.Equal((0, 0, 255), (img.R(0, 0), img.G(0, 0), img.B(0, 0)));   // top-left blue
            Assert.Equal((0, 255, 0), (img.R(1, 0), img.G(1, 0), img.B(1, 0)));   // top-right green
            Assert.Equal(255, img.R(0, 1));                                        // bottom row red
            Assert.False(img.HasAlpha);

            var bmp = Bmp(2, 1, (x, y) => (x == 0 ? 10 : 20, 0, 0));
            var b = ImageReader.ReadBmp(bmp);
            Assert.Equal(10, b.R(0, 0));
            Assert.Equal(20, b.R(1, 0));
            Assert.Throws<InvalidDataException>(() => ImageReader.ReadTga(tga.Concat(body.Take(5)).ToArray()));
        }

        [Fact]
        public void ReadsPatternLayoutAndRejectsWrongSize()
        {
            var data = PatternBytes(3, 4, mask: i => i == 0, height: (r, c) => r * 10 + c, tile: i => (byte)(i + 1));
            var p = PatternReader.ReadBinary(data, "t");
            Assert.Equal((3, 4), (p.Width, p.Height));
            Assert.True(p.MaskValue(0, 0));
            Assert.False(p.MaskValue(0, 1));
            Assert.False(p.MaskValue(3, 0)); // past the last row
            Assert.Equal(21f, p.Heights[2 * 3 + 1]);
            Assert.Equal(6, p.Cells[5 * Pattern.CellBytes]);
            Assert.Throws<InvalidDataException>(() => PatternReader.ReadBinary(data.Take(data.Length - 1).ToArray(), "t"));
        }

        [Fact]
        public void GeneratesTheSameMapForTheSameSeed()
        {
            WriteInstall();
            var data = GeneratorData.Load(_root);
            var settings = new MapGenSettings { TerrainType = 0, Players = 2, Seed = 5, Relief = 0, Mines = 0, PeasantTypes = new[] { "pea0", "pea1" } };
            var a = MapGenerator.Generate(data, settings);
            var b = MapGenerator.Generate(data, settings);
            Assert.Equal(a.Terrain.Heights, b.Terrain.Heights);
            Assert.Equal(a.Objects.Select(o => (o.Type, o.X, o.Z)), b.Objects.Select(o => (o.Type, o.X, o.Z)));

            Assert.Equal(320, a.Terrain.Width);
            // the two white mask pixels, in world coordinates, assigned to the two players in some order
            Assert.Equal(new[] { (-100f, -60f), (90f, 40f) }, a.Starts.OrderBy(s => s.X).ToArray());
            Assert.Equal(18, a.Objects.Count(o => o.Type == "pea0"));
            // the blue band at the top rows: water fields there, deep terrain, none on the dry left side
            Assert.True(a.WaterTiles[300 * 320 + 100]);
            Assert.False(a.WaterTiles[100 * 320 + 100]);
            Assert.True(a.Terrain.HeightAt(-60, 150) < -1);
            // stones stood at least once: its object exists and its corner tile was written
            Assert.Contains(a.Objects, o => o.Type == "rock");
            Assert.Contains(Enumerable.Range(0, 320 * 320), i => a.Terrain.Cells[i * 37] == 2);

            var other = MapGenerator.Generate(data, new MapGenSettings { TerrainType = 0, Players = 2, Seed = 6, Relief = 0, Mines = 0 });
            Assert.NotEqual(a.Objects.Where(o => o.Type == "rock").Select(o => (o.X, o.Z)), other.Objects.Where(o => o.Type == "rock").Select(o => (o.X, o.Z)));
        }

        [Fact]
        public void FixedSeedGivesAStableGoldenMap()
        {
            WriteInstall();
            var data = GeneratorData.Load(_root);
            var settings = new MapGenSettings { TerrainType = 0, Players = 2, Seed = 5, Relief = 0, Mines = 0, PeasantTypes = new[] { "pea0", "pea1" } };
            var map = MapGenerator.Generate(data, settings);
            Assert.Equal(58, map.PatternCount);
            Assert.Equal(94, map.Objects.Count);
            Assert.Equal(8317137369606791661UL, MapHash(map));
            Assert.Equal(new[] { (-100f, -60f), (90f, 40f) }, map.Starts.OrderBy(s => s.X).ToArray());
        }

        private static ulong MapHash(GeneratedMap map)
        {
            var h = 14695981039346656037UL;
            void Byte(byte b) { h ^= b; h = unchecked(h * 1099511628211UL); }
            void U32(uint v) { for (var i = 0; i < 4; i++) Byte((byte)(v >> (8 * i))); }
            void F32(float f) => U32(BitConverter.ToUInt32(BitConverter.GetBytes(f), 0));
            void Str(string? s) { U32((uint)(s?.Length ?? -1)); if (s != null) foreach (var ch in s) U32(ch); }
            foreach (var height in map.Terrain.Heights) F32(height);
            foreach (var c in map.Collision) Byte(c);
            foreach (var w in map.WaterTiles) Byte((byte)(w ? 1 : 0));
            foreach (var o in map.Objects)
            {
                Str(o.Category); Str(o.Type); Str(o.Owner);
                F32(o.X); F32(o.Z); F32(o.ScaleX); F32(o.ScaleY); F32(o.ScaleZ); F32(o.RotationY); F32(o.RotationW);
            }
            foreach (var s in map.Starts) { F32(s.X); F32(s.Z); }
            U32((uint)map.Objects.Count);
            U32((uint)map.PatternCount);
            return h;
        }

        [Fact]
        public void DesertSwapsTilesAndFillsItsLakes()
        {
            WriteInstall();
            var data = GeneratorData.Load(_root);
            var settings = new MapGenSettings { TerrainType = 0, Players = 2, Seed = 5, Relief = 0, Mines = 0 };
            var summer = MapGenerator.Generate(data, settings);
            settings.Desert = true;
            var desert = MapGenerator.Generate(data, settings);
            // _misc_SetDesert: grass1 (id 0) becomes sandsea5 (id 3) everywhere
            int Sand(GeneratedMap m) => Enumerable.Range(0, 320 * 320).Count(i => m.Terrain.Cells[i * 37] == 3);
            Assert.True(Sand(desert) > Sand(summer) + 320 * 200, $"{Sand(summer)} -> {Sand(desert)}");   // the shore had some already
            // lakes only in the desert: water fields with water collision on dry land (rows below the blue band)
            int Wet(GeneratedMap m) => Enumerable.Range(0, 250 * 320).Count(i => m.WaterTiles[i]);
            Assert.Equal(0, Wet(summer));
            Assert.True(Wet(desert) > 0);
            Assert.Contains(Enumerable.Range(0, 500 * 640), i => desert.Collision[i] == Hussars.Sim.PathGrid.TagWater);
        }

        private void WriteInstall()
        {
            Write(@"data/game/var/generator.cfg", @"generator : section.begin
   TerrainTypesDLC5 : struct.begin
      [*] : struct.begin
         hint = 0.Land
         path = .\data\gen\terrainmasks.dlc5\land
      struct.end
   struct.end
   Patterns : struct.begin
      [*] : struct.begin
         Name = stones
         PatternList : struct.begin
            [*] : struct.begin
               Pattern = stn
               Freq = 1
            struct.end
         struct.end
      struct.end
      [*] : struct.begin
         Name = desert_lake
         PatternList : struct.begin
            [*] : struct.begin
               Pattern = lk
               Freq = 1
            struct.end
         struct.end
      struct.end
   struct.end
section.end
");
            Write(@"data/terrain/tiles/terrain.presets", @"section.begin
   SetName = Summer
   Blocks : struct.begin
      [*].TileBlock = grass1
      [*].TileBlock = sandsea1
      [*].TileBlock = rock1
      [*].TileBlock = sandsea5
   struct.end
section.end
");
            Write(@"data/pattern/pattern.lib", @"section.begin
   Name = stn
   PatternMaskStand = False
   PatternMaskReverceStand = True
   Objects : struct.begin
      [*] : struct.begin
         RaceName = env
         BaseName = rock
         Position : struct.begin
            X = 0.5
            Z = -0.5
         struct.end
         Scaling : struct.begin
            X = 0.4
         struct.end
      struct.end
   struct.end
section.end
section.begin
   Name = lk
   Waters : struct.begin
      [*] : struct.begin
         Width = 2
         Height = 2
         Position : struct.begin
            X = 0
            Y = -0.8
            Z = 0
         struct.end
      struct.end
   struct.end
section.end
");
            WriteBytes("data/pattern/lk.pattern", PatternBytes(4, 4, mask: _ => true, height: (r, c) => -2, tile: _ => 0));
            WriteBytes("data/pattern/stn.pattern", PatternBytes(4, 4, mask: _ => false, height: (r, c) => 0, tile: _ => 2));
            var ground = Bmp(4, 4, (x, y) => (0, 0, 0));
            WriteBytes("data/gen/bitmap/ext/tile_lowground.bmp", ground);
            WriteBytes("data/gen/bitmap/ext/tile_highground.bmp", ground);
            // 320x320 raw TGA, top-left origin: water in rows >= 280, start points at (60,100) and (250,200)
            var tga = new byte[18 + 320 * 320 * 3];
            tga[2] = 2; tga[12] = 64; tga[13] = 1; tga[14] = 64; tga[15] = 1; tga[16] = 24; tga[17] = 0x20;
            for (var y = 280; y < 320; y++)
                for (var x = 0; x < 320; x++) tga[18 + (y * 320 + x) * 3] = 255;
            foreach (var (x, y) in new[] { (60, 100), (250, 200) })
                for (var k = 0; k < 3; k++) tga[18 + (y * 320 + x) * 3 + k] = 255;
            WriteBytes("data/gen/terrainmasks.dlc5/land/2pl_mask_land_0_gauss.tga", tga);
        }

        private static byte[] PatternBytes(int w, int h, Func<int, bool> mask, Func<int, int, float> height, Func<int, byte> tile)
        {
            var tiles = (w - 1) * (h - 1);
            using var s = new MemoryStream();
            using var bw = new BinaryWriter(s);
            bw.Write(w); bw.Write(h);
            for (var i = 0; i < tiles; i++) bw.Write((byte)(mask(i) ? 1 : 0));
            for (var r = 0; r < h; r++)
                for (var c = 0; c < w; c++) bw.Write(height(r, c));
            for (var i = 0; i < tiles; i++)
            {
                var cell = new byte[Pattern.CellBytes];
                cell[0] = cell[1] = cell[2] = cell[3] = tile(i);
                bw.Write(cell);
            }
            bw.Write(new byte[16 * tiles + 13 * tiles]);
            bw.Flush();
            return s.ToArray();
        }

        private static byte[] Bmp(int w, int h, Func<int, int, (int R, int G, int B)> pixel)
        {
            var stride = (w * 3 + 3) & ~3;
            var b = new byte[54 + stride * h];
            b[0] = (byte)'B'; b[1] = (byte)'M';
            BitConverter.GetBytes(54).CopyTo(b, 10);
            BitConverter.GetBytes(40).CopyTo(b, 14);
            BitConverter.GetBytes(w).CopyTo(b, 18);
            BitConverter.GetBytes(h).CopyTo(b, 22);
            BitConverter.GetBytes((short)24).CopyTo(b, 28);
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var (r, g, bl) = pixel(x, h - 1 - y); // stored bottom-up
                    var o = 54 + y * stride + x * 3;
                    b[o] = (byte)bl; b[o + 1] = (byte)g; b[o + 2] = (byte)r;
                }
            return b;
        }

        private void Write(string relative, string text) => WriteBytes(relative, System.Text.Encoding.ASCII.GetBytes(text.Replace("\n", "\r\n")));

        private void WriteBytes(string relative, byte[] bytes)
        {
            var path = Path.Combine(_root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
    }
}
