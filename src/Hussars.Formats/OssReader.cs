using System;
using System.IO;
using System.Numerics;

namespace Hussars.Formats
{
    /// <summary>One bone influence on a vertex.</summary>
    public readonly struct BoneWeight
    {
        public BoneWeight(int bone, float weight) { Bone = bone; Weight = weight; }
        public int Bone { get; }
        public float Weight { get; }
    }

    /// <summary>A bone's rigid transform at one frame: rotate by the inverse of <see cref="Rotation"/>, then add <see cref="Translation"/>.</summary>
    public readonly struct BoneTransform
    {
        public BoneTransform(Vector3 translation, Quaternion rotation) { Translation = translation; Rotation = rotation; }
        public Vector3 Translation { get; }
        public Quaternion Rotation { get; }

        public Vector3 Apply(Vector3 v) => Vector3.Transform(v, Quaternion.Conjugate(Rotation)) + Translation;
    }

    /// <summary>
    /// A skinned unit mesh (data/actors/**/*.oss): bind-pose positions (Z up), triangles with separate
    /// position and UV indices, per-vertex bone weights, and per-bone rigid transforms for every frame.
    /// Layout: docs/formats/oss.md.
    /// </summary>
    public sealed class OssMesh
    {
        internal OssMesh(int frames, int header30, Vector3[] positions, int[] trianglePositions, Vector2[] uvs,
            int[] triangleUvs, BoneWeight[][] skin, BoneTransform[] transforms, int bones)
        {
            FrameCount = frames;
            HeaderWord4 = header30;
            Positions = positions;
            TrianglePositions = trianglePositions;
            Uvs = uvs;
            TriangleUvs = triangleUvs;
            Skin = skin;
            BoneCount = bones;
            _transforms = transforms;
        }

        private readonly BoneTransform[] _transforms; // bone-major: bone * FrameCount + frame

        /// <summary>Frames in the file; frame 0 is the bind pose. .aaf clip ranges index this axis.</summary>
        public int FrameCount { get; }
        /// <summary>Header word at offset 4; 30 in every known file, meaning unknown.</summary>
        public int HeaderWord4 { get; }
        public int BoneCount { get; }
        public Vector3[] Positions { get; }
        /// <summary>3 position indices per triangle.</summary>
        public int[] TrianglePositions { get; }
        public Vector2[] Uvs { get; }
        /// <summary>3 UV indices per triangle, parallel to <see cref="TrianglePositions"/>.</summary>
        public int[] TriangleUvs { get; }
        /// <summary>Influences per vertex (weights sum to 1).</summary>
        public BoneWeight[][] Skin { get; }

        public BoneTransform Transform(int bone, int frame) => _transforms[bone * FrameCount + frame];

        /// <summary>Vertex positions at a frame (weighted sum over the vertex's bones).</summary>
        public Vector3[] Pose(int frame)
        {
            if (frame < 0 || frame >= FrameCount) throw new ArgumentOutOfRangeException(nameof(frame));
            var result = new Vector3[Positions.Length];
            for (var v = 0; v < Positions.Length; v++)
            {
                var p = Vector3.Zero;
                foreach (var w in Skin[v]) p += Transform(w.Bone, frame).Apply(Positions[v]) * w.Weight;
                result[v] = p;
            }
            return result;
        }
    }

    public static class OssReader
    {
        public static OssMesh Read(string path) => Read(File.ReadAllBytes(path), Path.GetFileName(path));

        /// <summary>Parses a .oss file; throws <see cref="InvalidDataException"/> if counts, indices or size don't add up.</summary>
        public static OssMesh Read(byte[] data, string name = ".oss")
        {
            var r = new BinaryCursor(data, name);
            var frames = r.Count();
            var word4 = (int)r.U32();
            var bones = r.Count();
            var verts = r.Count();
            var tris = r.Count();
            var uvCount = r.Count();

            var positions = new Vector3[verts];
            for (var i = 0; i < verts; i++) positions[i] = new Vector3(r.F32(), r.F32(), r.F32());
            var triPos = r.Indices(tris * 3, verts);
            var uvs = new Vector2[uvCount];
            for (var i = 0; i < uvCount; i++) uvs[i] = new Vector2(r.F32(), r.F32());
            var triUv = r.Indices(tris * 3, uvCount);

            var skin = new BoneWeight[verts][];
            for (var v = 0; v < verts; v++)
            {
                var n = r.Count();
                var influences = new BoneWeight[n];
                for (var k = 0; k < n; k++)
                {
                    var bone = (int)r.U32();
                    if (bone >= bones) throw r.Error($"vertex {v} uses bone {bone} of {bones}");
                    influences[k] = new BoneWeight(bone, r.F32());
                }
                skin[v] = influences;
            }

            var transforms = new BoneTransform[checked(bones * frames)];
            for (var i = 0; i < transforms.Length; i++)
            {
                var t = new Vector3(r.F32(), r.F32(), r.F32());
                transforms[i] = new BoneTransform(t, new Quaternion(r.F32(), r.F32(), r.F32(), r.F32()));
            }
            if (r.Remaining != 0) throw r.Error($"{r.Remaining} unexplained bytes at the end");
            return new OssMesh(frames, word4, positions, triPos, uvs, triUv, skin, transforms, bones);
        }
    }
}
