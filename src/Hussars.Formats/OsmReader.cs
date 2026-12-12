using System.IO;
using System.Numerics;

namespace Hussars.Formats
{
    /// <summary>
    /// A static or vertex-morph mesh (data/actors/**/*.osm): a modified Quake II MD2. Positions per frame (Z up),
    /// triangles with separate position and UV indices, optional per-vertex colours. Layout: docs/formats/osm.md.
    /// </summary>
    public sealed class OsmMesh
    {
        internal OsmMesh(Vector3[][] frames, int[] trianglePositions, Vector2[] uvs, int[] triangleUvs, Vector4[]? colors)
        {
            Frames = frames;
            TrianglePositions = trianglePositions;
            Uvs = uvs;
            TriangleUvs = triangleUvs;
            Colors = colors;
        }

        /// <summary>Vertex positions per frame; one frame for static meshes. .aaf ranges index this axis.</summary>
        public Vector3[][] Frames { get; }
        public int[] TrianglePositions { get; }
        public Vector2[] Uvs { get; }
        public int[] TriangleUvs { get; }
        /// <summary>RGBA per vertex (trees and bushes; likely baked shading), or null.</summary>
        public Vector4[]? Colors { get; }
    }

    public static class OsmReader
    {
        private const int HeaderSize = 68;

        public static OsmMesh Read(string path) => Read(File.ReadAllBytes(path), Path.GetFileName(path));

        /// <summary>Parses a .osm file; throws <see cref="InvalidDataException"/> unless every byte is accounted for.</summary>
        public static OsmMesh Read(byte[] data, string name = ".osm")
        {
            var r = new BinaryCursor(data, name);
            if (r.FixedString(4) != "IDP2") throw r.Error("not an IDP2 mesh");
            var h = new int[16];
            for (var i = 0; i < h.Length; i++) h[i] = r.I32();
            int frameSize = h[3], skins = h[4], verts = h[5], uvCount = h[6], tris = h[7], glCommands = h[8], frameCount = h[9];
            int ofsSkins = h[10], ofsUvs = h[11], ofsTris = h[12], ofsFrames = h[13], ofsGl = h[14], ofsEnd = h[15];

            // Sections are contiguous in header order, each count is non-negative, and nothing overlaps.
            void Expect(bool ok, string what) { if (!ok) throw r.Error(what); }
            Expect(verts >= 0 && uvCount >= 0 && tris >= 0 && frameCount >= 0 && skins >= 0 && glCommands >= 0, "negative count");
            Expect(frameSize == 16 + 16L * verts, "frame size isn't 16 + 16 per vertex");
            Expect(ofsSkins == HeaderSize, "skins don't follow the header");
            Expect(ofsUvs == ofsSkins + 64L * skins, "UV offset");
            Expect(ofsTris == ofsUvs + 8L * uvCount, "triangle offset");
            Expect(ofsFrames == ofsTris + 24L * tris, "frame offset");
            Expect(ofsGl == ofsFrames + (long)frameSize * frameCount, "GL command offset");
            Expect(ofsEnd == ofsGl + 4L * glCommands && ofsEnd <= data.Length, "end offset");
            var tail = data.Length - ofsEnd;
            Expect(tail == 0 || tail == 16L * verts, $"{tail} unexplained bytes at the end");

            r.Position = ofsUvs;
            var uvs = new Vector2[uvCount];
            for (var i = 0; i < uvCount; i++) uvs[i] = new Vector2(r.F32(), r.F32());

            var triPos = new int[tris * 3];
            var triUv = new int[tris * 3];
            for (var t = 0; t < tris; t++)
            {
                var p = r.Indices(3, verts);
                var u = r.Indices(3, uvCount);
                p.CopyTo(triPos, t * 3);
                u.CopyTo(triUv, t * 3);
            }

            var frames = new Vector3[frameCount][];
            for (var f = 0; f < frameCount; f++)
            {
                r.Position += 16; // frame name: always a placeholder
                var positions = new Vector3[verts];
                for (var v = 0; v < verts; v++)
                {
                    positions[v] = new Vector3(r.F32(), r.F32(), r.F32());
                    r.U32(); // always 1, meaning unknown
                }
                frames[f] = positions;
            }

            Vector4[]? colors = null;
            if (tail > 0)
            {
                r.Position = ofsEnd;
                colors = new Vector4[verts];
                for (var v = 0; v < verts; v++) colors[v] = new Vector4(r.F32(), r.F32(), r.F32(), r.F32());
            }
            return new OsmMesh(frames, triPos, uvs, triUv, colors);
        }
    }
}
