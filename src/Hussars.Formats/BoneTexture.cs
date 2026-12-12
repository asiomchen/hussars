using System;
using System.Linq;
using System.Numerics;

namespace Hussars.Formats
{
    /// <summary>
    /// Layout for GPU skinning of an .oss mesh, already in Unity axes (x, y, z) -> (x, z, y).
    /// The bone texture is RGBA float, <see cref="Width"/> = frames, <see cref="Height"/> = 2 * bones:
    /// texel (frame, 2b) = translation (xyz, 0), texel (frame, 2b + 1) = rotation (xyzw). A vertex is posed by
    /// <c>rotate(q, v) + t</c> per influence (the game's inverse rotation is baked into q; see ModelBuilder.ToUnityInverse).
    /// </summary>
    public static class BoneTexture
    {
        public const int MaxInfluences = 4;

        public static int Width(OssMesh oss) => oss.FrameCount;
        public static int Height(OssMesh oss) => oss.BoneCount * 2;

        /// <summary>Width * Height texels of 4 floats, row-major (bottom row first, as Texture2D.SetPixelData wants).</summary>
        public static float[] Build(OssMesh oss)
        {
            var w = Width(oss);
            var data = new float[w * Height(oss) * 4];
            for (var b = 0; b < oss.BoneCount; b++)
                for (var f = 0; f < w; f++)
                {
                    var t = oss.Transform(b, f);
                    var i = (2 * b * w + f) * 4;
                    data[i] = t.Translation.X; data[i + 1] = t.Translation.Z; data[i + 2] = t.Translation.Y;
                    i += w * 4;
                    data[i] = t.Rotation.X; data[i + 1] = t.Rotation.Z; data[i + 2] = t.Rotation.Y; data[i + 3] = t.Rotation.W;
                }
            return data;
        }

        /// <summary>
        /// The (up to 4) heaviest influences of a vertex as bone indices and weights re-normalised to 1; unused slots are
        /// bone 0 with weight 0. shortcut: a 5th influence is dropped (15 of 150k vertices in the shipped data), upgrade if joints show.
        /// </summary>
        public static (Vector4 Bones, Vector4 Weights) Influences(BoneWeight[] skin)
        {
            var top = skin.OrderByDescending(s => s.Weight).Take(MaxInfluences).ToArray();
            var sum = top.Sum(s => s.Weight);
            var bones = new float[MaxInfluences];
            var weights = new float[MaxInfluences];
            for (var i = 0; i < top.Length; i++)
            {
                bones[i] = top[i].Bone;
                weights[i] = sum > 0 ? top[i].Weight / sum : 0;
            }
            return (new Vector4(bones[0], bones[1], bones[2], bones[3]), new Vector4(weights[0], weights[1], weights[2], weights[3]));
        }
    }
}
