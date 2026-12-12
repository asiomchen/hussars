using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Hussars.Formats;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>A two-bone, one-triangle .oss built byte by byte for the test (no game content).</summary>
    public sealed class OssReaderTests
    {
        private static byte[] Build(Action<List<byte>>? tamper = null)
        {
            var b = new List<byte>();
            void U(uint v) => b.AddRange(BitConverter.GetBytes(v));
            void F(float v) => b.AddRange(BitConverter.GetBytes(v));
            U(2); U(30); U(2); U(3); U(1); U(3);            // frames, word4, bones, verts, tris, uvs
            F(1); F(0); F(0); F(0); F(1); F(0); F(0); F(0); F(1); // positions
            U(0); U(1); U(2);                                // triangle positions
            F(0); F(0); F(1); F(0); F(0); F(1);              // uvs
            U(2); U(1); U(0);                                // triangle uvs
            U(1); U(0); F(1);                                // v0: bone 0
            U(1); U(1); F(1);                                // v1: bone 1
            U(2); U(0); F(0.5f); U(1); F(0.5f);              // v2: half and half
            // bone 0: frame 0 identity, frame 1 moved +10 in x
            F(0); F(0); F(0); F(0); F(0); F(0); F(1);
            F(10); F(0); F(0); F(0); F(0); F(0); F(1);
            // bone 1: frame 0 identity, frame 1 stored as +90° about Z (applied inversely)
            F(0); F(0); F(0); F(0); F(0); F(0); F(1);
            var s = (float)Math.Sqrt(0.5);
            F(0); F(0); F(0); F(0); F(0); F(s); F(s);
            tamper?.Invoke(b);
            return b.ToArray();
        }

        [Fact]
        public void ReadsAndPoses()
        {
            var mesh = OssReader.Read(Build());
            Assert.Equal(2, mesh.FrameCount);
            Assert.Equal(new[] { 2, 1, 0 }, mesh.TriangleUvs);
            Assert.Equal(mesh.Positions, mesh.Pose(0)); // frame 0 is the bind pose

            var p = mesh.Pose(1);
            Assert.Equal(new Vector3(11, 0, 0), p[0]);
            // (0,1,0) rotated by the inverse of +90° about Z -> (1,0,0)
            Assert.True(Vector3.Distance(new Vector3(1, 0, 0), p[1]) < 1e-5f);
            Assert.True(Vector3.Distance(new Vector3(5, 0, 1), p[2]) < 1e-5f);
        }

        [Fact]
        public void RejectsBadFiles()
        {
            Assert.Throws<InvalidDataException>(() => OssReader.Read(Build(b => b.Add(0))));           // trailing byte
            Assert.Throws<InvalidDataException>(() => OssReader.Read(Build(b => b.RemoveAt(b.Count - 1)))); // truncated
            Assert.Throws<InvalidDataException>(() => OssReader.Read(Build(b => b[60] = 9)));          // position index 9 of 3
        }
    }
}
