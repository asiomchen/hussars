using System;
using System.IO;
using System.Linq;
using Hussars.Formats;
using Hussars.Sim.MapGen;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>Allies Nearby start points on a tiny synthetic install with a 4-player mask of two close pairs.</summary>
    public sealed class MapTeamsTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "hussars-teams-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }

        [Fact]
        public void NearbyTeamsPickAdjacentStartPointsDeterministically()
        {
            WriteInstall();
            var data = GeneratorData.Load(_root);
            var teams = new[] { 1, 1, 2, 2 };
            var anyDifferent = false;
            for (var seed = 1; seed <= 8; seed++)
            {
                var random = MapGenerator.Generate(data, Settings(seed, teams, nearby: false));
                var near = MapGenerator.Generate(data, Settings(seed, teams, nearby: true));
                var nearAgain = MapGenerator.Generate(data, Settings(seed, teams, nearby: true));
                Assert.Equal(near.Starts, nearAgain.Starts);

                // the mask has close pairs at (-100,-60)/(-90,-60) and (90,40)/(80,40)
                double Within(GeneratedMap m, int a, int b) => Dist2(m.Starts[a], m.Starts[b]);
                Assert.True(Within(near, 0, 1) < 20 * 20, $"seed {seed}: pair 0/1 not adjacent");
                Assert.True(Within(near, 2, 3) < 20 * 20, $"seed {seed}: pair 2/3 not adjacent");
                foreach (var a in new[] { 0, 1 })
                    foreach (var b in new[] { 2, 3 })
                        Assert.True(Dist2(near.Starts[a], near.Starts[b]) > 100 * 100, $"seed {seed}: cross pair {a}/{b} too close");

                var randomWithin = Within(random, 0, 1) + Within(random, 2, 3);
                var nearWithin = Within(near, 0, 1) + Within(near, 2, 3);
                Assert.True(nearWithin <= randomWithin, $"seed {seed}: nearby {nearWithin} > random {randomWithin}");
                if (nearWithin < randomWithin) anyDifferent = true;
            }
            Assert.True(anyDifferent, "nearby never differed from random over the seeds");
        }

        [Fact]
        public void DefaultPathIgnoresTeamsAndKeepsTheDrawSequence()
        {
            WriteInstall();
            var data = GeneratorData.Load(_root);
            for (var seed = 1; seed <= 4; seed++)
            {
                var plain = MapGenerator.Generate(data, Settings(seed, teams: null, nearby: false));
                var withTeams = MapGenerator.Generate(data, Settings(seed, teams: new[] { 1, 1, 2, 2 }, nearby: false));
                var ffaNearby = MapGenerator.Generate(data, Settings(seed, teams: new[] { 0, 0, 0, 0 }, nearby: true));
                Assert.Equal(plain.Starts, withTeams.Starts);
                Assert.Equal(plain.Starts, ffaNearby.Starts);
            }
        }

        private static MapGenSettings Settings(int seed, int[]? teams, bool nearby) => new MapGenSettings
        {
            TerrainType = 0, Players = 4, Seed = seed, Relief = 0, Mines = 0,
            AlliesNearby = nearby, Teams = teams,
        };

        private static double Dist2((float X, float Z) a, (float X, float Z) b)
        {
            double dx = a.X - b.X, dz = a.Z - b.Z;
            return dx * dx + dz * dz;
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
            // 320x320 raw TGA, top-left origin: water in rows >= 280, four start points in two close pairs
            var tga = new byte[18 + 320 * 320 * 3];
            tga[2] = 2; tga[12] = 64; tga[13] = 1; tga[14] = 64; tga[15] = 1; tga[16] = 24; tga[17] = 0x20;
            for (var y = 280; y < 320; y++)
                for (var x = 0; x < 320; x++) tga[18 + (y * 320 + x) * 3] = 255;
            foreach (var (x, y) in new[] { (60, 100), (70, 100), (250, 200), (240, 200) })
                for (var k = 0; k < 3; k++) tga[18 + (y * 320 + x) * 3 + k] = 255;
            WriteBytes("data/gen/terrainmasks.dlc5/land/4pl_mask_land_0_gauss.tga", tga);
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
                    var (r, g, bl) = pixel(x, h - 1 - y);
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
