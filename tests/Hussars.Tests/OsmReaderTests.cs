using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using Hussars.Formats;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>A one-triangle, two-frame .osm built byte by byte for the test (no game content).</summary>
    public sealed class OsmReaderTests
    {
        private static byte[] Build(bool colors = false)
        {
            const int verts = 3, uvs = 3, tris = 1, frames = 2, frameSize = 16 + 16 * verts;
            var b = new List<byte>(Encoding.ASCII.GetBytes("IDP2"));
            void I(int v) => b.AddRange(BitConverter.GetBytes(v));
            void F(float v) => b.AddRange(BitConverter.GetBytes(v));
            int ofsUvs = 68 + 64, ofsTris = ofsUvs + 8 * uvs, ofsFrames = ofsTris + 24 * tris, ofsEnd = ofsFrames + frameSize * frames;
            foreach (var v in new[] { 8, 256, 256, frameSize, 1, verts, uvs, tris, 0, frames, 68, ofsUvs, ofsTris, ofsFrames, ofsEnd, ofsEnd }) I(v);
            b.AddRange(new byte[64]);                                  // skin name
            F(0); F(0); F(1); F(0); F(0); F(1);                        // uvs
            I(0); I(1); I(2); I(2); I(1); I(0);                        // triangle: positions, then uvs
            for (var f = 0; f < frames; f++)
            {
                b.AddRange(new byte[16]);                              // frame name
                for (var v = 0; v < verts; v++) { F(v); F(f); F(0); I(1); }
            }
            if (colors) for (var v = 0; v < verts; v++) { F(0.5f); F(0.5f); F(0.5f); F(1); }
            return b.ToArray();
        }

        [Fact]
        public void ReadsFramesTrianglesAndOptionalColours()
        {
            var mesh = OsmReader.Read(Build());
            Assert.Equal(2, mesh.Frames.Length);
            Assert.Equal(new Vector3(2, 1, 0), mesh.Frames[1][2]);
            Assert.Equal(new[] { 0, 1, 2 }, mesh.TrianglePositions);
            Assert.Equal(new[] { 2, 1, 0 }, mesh.TriangleUvs);
            Assert.Null(mesh.Colors);
            Assert.Equal(new Vector4(0.5f, 0.5f, 0.5f, 1), OsmReader.Read(Build(colors: true)).Colors![1]);
        }

        [Fact]
        public void RejectsBadFiles()
        {
            var bytes = Build();
            Assert.Throws<InvalidDataException>(() => OsmReader.Read(bytes[..^1]));
            var extra = new byte[bytes.Length + 4];
            bytes.CopyTo(extra, 0);
            Assert.Throws<InvalidDataException>(() => OsmReader.Read(extra));
            bytes[68 + 64 + 24] = 7; // first triangle position index -> 7 of 3
            Assert.Throws<InvalidDataException>(() => OsmReader.Read(bytes));
        }
    }
}
