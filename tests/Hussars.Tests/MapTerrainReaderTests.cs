using System.IO;
using Hussars.Formats;
using Xunit;

namespace Hussars.Tests
{
    public sealed class MapTerrainReaderTests
    {
        [Fact]
        public void ReadsCornerHeightsAndTileIds()
        {
            using var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream, System.Text.Encoding.ASCII, true))
            {
                w.Write(new byte[9]); // other map sections may precede TerrainMap
                w.Write(15); w.Write(System.Text.Encoding.ASCII.GetBytes("TerrainMapBegin"));
                w.Write(2); w.Write(2); w.Write(1); w.Write((byte)0x40);
                w.Write(new byte[64]); // half-tile collision tags
                w.Write(new byte[44]);
                w.Write(2); w.Write(2);
                for (var x = 0; x <= 2; x++)
                    for (var reversedZ = 0; reversedZ <= 2; reversedZ++)
                        w.Write((float)(x + 10 * (2 - reversedZ)));
                for (var x = 0; x < 2; x++)
                    for (var z = 0; z < 2; z++)
                    {
                        w.Write(new byte[] { (byte)(x + 10 * z), 1, 2, 3 });
                        w.Write(new byte[33]);
                    }
                Marker(w, "PlayersBegin");
                Marker(w, "GameObjectBegin");
                String(w, "units"); String(w, "musketeer");
                w.Write(0.25f); w.Write(5.5f); w.Write(-0.5f);
                String(w, "musketeer1"); String(w, "musketeer"); String(w, "units"); String(w, "player0");
                w.Write(0.25f); w.Write(5.5f); w.Write(-0.5f); w.Write(-1f);
                w.Write(0.5f); w.Write(0.5f); w.Write(0.5f);
                w.Write(new byte[5]); w.Write(0.6f); w.Write(new byte[4]); w.Write(0.8f);
                Marker(w, "GameObjectEnd");
                Marker(w, "PlayersEnd");
            }
            var bytes = stream.ToArray();
            var t = MapTerrainReader.Read(bytes);
            Assert.Equal(2, t.Width);
            Assert.Equal(2, t.Height);
            Assert.Equal(21, t.CornerHeight(1, 2));
            Assert.Equal(5.5f, t.HeightAt(-0.5f, -0.5f));
            Assert.Equal(11, t.TileId(1, 1, 0));
            var obj = Assert.Single(MapTerrainReader.ReadObjects(bytes));
            Assert.Equal("musketeer", obj.Type);
            Assert.Equal("player0", obj.Owner);
            Assert.Equal(0.25f, obj.X);
            Assert.Equal(0.5f, obj.ScaleX);
            Assert.Equal(0.6f, obj.RotationY);
        }

        [Fact]
        public void RejectsTruncatedTerrain()
        {
            var bytes = new byte[] { 15, 0, 0, 0, (byte)'T' };
            Assert.Throws<InvalidDataException>(() => MapTerrainReader.Read(bytes));
        }

        private static void Marker(BinaryWriter w, string value)
        {
            w.Write(value.Length);
            w.Write(System.Text.Encoding.ASCII.GetBytes(value));
        }

        private static void String(BinaryWriter w, string value) => Marker(w, value);
    }
}
