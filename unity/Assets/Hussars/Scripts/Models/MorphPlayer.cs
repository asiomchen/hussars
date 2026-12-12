#nullable enable
using System.Collections.Generic;
using System.Linq;
using Hussars.Formats;
using UnityEngine;
using AafClip = Hussars.Formats.AnimationClip;

namespace Hussars.Game.Models
{
    /// <summary>
    /// Plays one .aaf clip of a vertex-morph .osm (ship sails, building banners, balloons): every frame is a full set
    /// of vertex positions, interpolated linearly between frames at 32 fps, looping like <see cref="ClipPlayer"/>.
    /// Normals are recomputed from the posed triangles each pose (the meshes have 200 to 1,400 vertices, so it is cheap).
    /// </summary>
    public sealed class MorphPlayer : MonoBehaviour
    {
        private OsmMesh _osm = null!;
        private MeshCorners _corners = null!;
        private Mesh _mesh = null!;
        private Vector3[] _vertices = System.Array.Empty<Vector3>();
        private List<AafClip> _clips = new List<AafClip>();
        private AafClip? _clip;

        /// <summary>Seconds since the clip started; advanced in Update while playing.</summary>
        public float Time { get; set; }
        public bool Playing { get; set; } = true;
        public string? ClipName => _clip?.Name;
        public IReadOnlyList<AafClip> Clips => _clips;

        public void Init(OsmMesh osm, MeshCorners corners, Mesh mesh, List<AafClip> clips)
        {
            _osm = osm;
            _corners = corners;
            _mesh = mesh;
            _clips = clips;
            _vertices = new Vector3[corners.PositionOf.Length];
            mesh.MarkDynamic();
            // Loop clips: walking for moving things (a ship's sail only billows underway), else idle, else the first one.
            Play(new[] { "walk", "idle" }.FirstOrDefault(n => clips.Any(c => c.Name == n)) ?? clips.FirstOrDefault()?.Name);
        }

        /// <summary>Selects a clip by name (null: frame 0). Returns false if the mesh has no such clip.</summary>
        public bool Play(string? name)
        {
            _clip = name == null ? null : _clips.FirstOrDefault(c => c.Name == name);
            Time = 0;
            Pose();
            return _clip != null || name == null;
        }

        private void Update()
        {
            if (!Playing) return;
            Time += UnityEngine.Time.deltaTime;
            Pose();
        }

        /// <summary>Applies the shape for <see cref="Time"/> (looping the clip).</summary>
        public void Pose()
        {
            if (_osm == null) return;
            var (f0, f1, k) = ClipPlayer.Sample(_clip, _osm.Frames.Length, Time);
            var a = _osm.Frames[f0];
            var b = _osm.Frames[f1];
            for (var i = 0; i < _vertices.Length; i++)
            {
                var p = _corners.PositionOf[i];
                _vertices[i] = ModelBuilder.ToUnity(System.Numerics.Vector3.Lerp(a[p], b[p], k));
            }
            _mesh.vertices = _vertices;
            _mesh.RecalculateNormals();
            _mesh.RecalculateBounds();
        }
    }
}
