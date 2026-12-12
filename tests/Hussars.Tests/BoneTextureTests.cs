using System;
using System.Collections.Generic;
using System.Numerics;
using Hussars.Formats;
using Xunit;

namespace Hussars.Tests
{
    public sealed class BoneTextureTests
    {
        // Same synthetic two-bone .oss as OssReaderTests: bone 0 moves +10 in x, bone 1 rotates (stored +90 degrees about Z).
        private static OssMesh Mesh()
        {
            var b = new List<byte>();
            void U(uint v) => b.AddRange(BitConverter.GetBytes(v));
            void F(float v) => b.AddRange(BitConverter.GetBytes(v));
            U(2); U(30); U(2); U(3); U(1); U(3);
            F(1); F(0); F(0); F(0); F(1); F(0); F(0); F(0); F(1);
            U(0); U(1); U(2); F(0); F(0); F(1); F(0); F(0); F(1); U(2); U(1); U(0);
            U(1); U(0); F(1); U(1); U(1); F(1); U(2); U(0); F(0.5f); U(1); F(0.5f);
            F(0); F(0); F(0); F(0); F(0); F(0); F(1); F(10); F(0); F(0); F(0); F(0); F(0); F(1);
            var s = (float)Math.Sqrt(0.5);
            F(0); F(0); F(0); F(0); F(0); F(0); F(1); F(0); F(0); F(0); F(0); F(0); F(s); F(s);
            return OssReader.Read(b.ToArray());
        }

        [Fact]
        public void TextureSkinningMatchesTheGamePose()
        {
            var oss = Mesh();
            var tex = BoneTexture.Build(oss);
            Assert.Equal(oss.FrameCount * oss.BoneCount * 2 * 4, tex.Length);
            Vector4 Texel(int frame, int row) { var i = (row * BoneTexture.Width(oss) + frame) * 4; return new Vector4(tex[i], tex[i + 1], tex[i + 2], tex[i + 3]); }

            for (var frame = 0; frame < oss.FrameCount; frame++)
            {
                var game = oss.Pose(frame);
                for (var v = 0; v < game.Length; v++)
                {
                    var p = oss.Positions[v];
                    var unityV = new Vector3(p.X, p.Z, p.Y);
                    var (bones, weights) = BoneTexture.Influences(oss.Skin[v]);
                    var sum = Vector3.Zero;
                    for (var k = 0; k < 4; k++)
                    {
                        var w = new[] { weights.X, weights.Y, weights.Z, weights.W }[k];
                        if (w == 0) continue;
                        var bone = (int)new[] { bones.X, bones.Y, bones.Z, bones.W }[k];
                        var t = Texel(frame, 2 * bone);
                        var q = Texel(frame, 2 * bone + 1);
                        sum += w * (Vector3.Transform(unityV, new Quaternion(q.X, q.Y, q.Z, q.W)) + new Vector3(t.X, t.Y, t.Z));
                    }
                    var expected = new Vector3(game[v].X, game[v].Z, game[v].Y);
                    Assert.True(Vector3.Distance(expected, sum) < 1e-5f, $"frame {frame} vertex {v}: {sum} vs {expected}");
                }
            }
        }

        [Fact]
        public void KeepsFourHeaviestInfluencesNormalised()
        {
            var skin = new[] { new BoneWeight(1, 0.1f), new BoneWeight(2, 0.4f), new BoneWeight(3, 0.3f), new BoneWeight(4, 0.15f), new BoneWeight(5, 0.05f) };
            var (bones, weights) = BoneTexture.Influences(skin);
            Assert.Equal(new Vector4(2, 3, 4, 1), bones);
            Assert.Equal(1f, weights.X + weights.Y + weights.Z + weights.W, 5);
            Assert.Equal(0.4f / 0.95f, weights.X, 5);
        }
    }
}
