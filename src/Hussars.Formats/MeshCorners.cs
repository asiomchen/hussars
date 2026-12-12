using System.Collections.Generic;

namespace Hussars.Formats
{
    /// <summary>
    /// The game indexes positions and UVs separately per triangle corner; GPUs need one index per vertex.
    /// This merges each distinct (position, UV) pair into one output vertex.
    /// </summary>
    public sealed class MeshCorners
    {
        private MeshCorners(int[] positionOf, int[] uvOf, int[] indices)
        {
            PositionOf = positionOf;
            UvOf = uvOf;
            Indices = indices;
        }

        /// <summary>Source position index of each output vertex (use it to look up positions, poses and skin).</summary>
        public int[] PositionOf { get; }
        /// <summary>Source UV index of each output vertex.</summary>
        public int[] UvOf { get; }
        /// <summary>3 output vertex indices per triangle, in the file's corner order.</summary>
        public int[] Indices { get; }

        public static MeshCorners Build(int[] trianglePositions, int[] triangleUvs)
        {
            var map = new Dictionary<long, int>();
            var positionOf = new List<int>();
            var uvOf = new List<int>();
            var indices = new int[trianglePositions.Length];
            for (var i = 0; i < indices.Length; i++)
            {
                var key = ((long)trianglePositions[i] << 32) | (uint)triangleUvs[i];
                if (!map.TryGetValue(key, out var v))
                {
                    v = positionOf.Count;
                    map.Add(key, v);
                    positionOf.Add(trianglePositions[i]);
                    uvOf.Add(triangleUvs[i]);
                }
                indices[i] = v;
            }
            return new MeshCorners(positionOf.ToArray(), uvOf.ToArray(), indices);
        }
    }
}
