#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hussars.Formats;
using Hussars.Importer;
using UnityEngine;

namespace Hussars.Game.Models
{
    /// <summary>A skinned actor prepared for GPU skinning: shared mesh, a material with the bone texture, clip ranges.</summary>
    public sealed class GpuActor
    {
        public string Sid = "";
        public Mesh Mesh = null!;
        public Material Material = null!;
        public int FrameCount;
        /// <summary>Clip name -> (first frame, frame count), clamped to the frames the file has.</summary>
        public Dictionary<string, (int Start, int Count)> Clips = new Dictionary<string, (int, int)>();
        /// <summary>Attached skinned meshes that play the same clip (a rider's horse).</summary>
        public List<GpuActor> Attached = new List<GpuActor>();
    }

    public sealed partial class ModelBuilder
    {
        /// <summary>A GPU actor with a named seasonal material from its prop (fields: field1..field4 growing, field/field5/field6 ripe stages, field7 stubble).</summary>
        public GpuActor? BuildGpuWithMaterial(string sid, string materialName, string? meshName = null)
        {
            if (!_catalog.TryGetValue(sid, out var visual) || visual.Meshes.Count == 0) return null;
            var mesh = (meshName == null ? null : visual.Meshes.FirstOrDefault(m => string.Equals(m.Name, meshName, StringComparison.OrdinalIgnoreCase)))
                ?? visual.Meshes.FirstOrDefault(m => string.Equals(m.Name, visual.DefaultMeshName, StringComparison.OrdinalIgnoreCase))
                ?? visual.Meshes.FirstOrDefault(m => m.Role == MeshRole.Finished) ?? visual.Meshes[0];
            MaterialRef? chosen = null;
            for (var i = 0; i < mesh.SummerMaterials.Count; i++)
                if (string.Equals(mesh.SummerMaterials[i].Name, materialName, StringComparison.OrdinalIgnoreCase))
                {
                    chosen = Winter && i < mesh.WinterMaterials.Count ? mesh.WinterMaterials[i] : mesh.SummerMaterials[i];
                    break;
                }
            if (chosen == null && mesh.Material != null && string.Equals(mesh.Material.Name, materialName, StringComparison.OrdinalIgnoreCase)) chosen = SeasonMaterial(mesh);
            return BuildGpu(sid, chosen ?? SeasonMaterial(mesh), meshName: mesh.Name);
        }

        /// <summary>
        /// Like <see cref="Build"/> without GameObjects: .oss uses a bone texture, while .osm uses its first static frame.
        /// </summary>
        public GpuActor? BuildGpu(string sid, MaterialRef? materialOverride = null, int constructionStage = 0, string? meshName = null)
        {
            if (!_catalog.TryGetValue(sid, out var visual) || visual.Meshes.Count == 0) return null;
            var mesh = (meshName == null ? null : visual.Meshes.FirstOrDefault(m => string.Equals(m.Name, meshName, StringComparison.OrdinalIgnoreCase)))
                ?? (constructionStage > 0 ? visual.Meshes.FirstOrDefault(m => m.Role == MeshRole.Construction && m.Stage == constructionStage) : null)
                ?? visual.Meshes.FirstOrDefault(m => string.Equals(m.Name, visual.DefaultMeshName, StringComparison.OrdinalIgnoreCase))
                ?? visual.Meshes.FirstOrDefault(m => m.Role == MeshRole.Finished) ?? visual.Meshes[0];
            var file = BestLod(mesh);
            if (file == null || !File.Exists(file))
            {
                Problems.Add($"{sid}: mesh file missing");
                return null;
            }

            OssMesh? oss = null;
            Mesh unityMesh;
            var frameCount = 1;
            if (file.EndsWith(".oss", StringComparison.OrdinalIgnoreCase))
            {
                oss = OssReader.Read(file);
                var corners = MeshCorners.Build(oss.TrianglePositions, oss.TriangleUvs);
                unityMesh = NewMesh(sid, corners, i => ToUnity(oss.Positions[corners.PositionOf[i]]), oss.Uvs, flipWinding: true);
                var bones = new List<Vector4>(corners.PositionOf.Length);
                var weights = new List<Vector4>(corners.PositionOf.Length);
                foreach (var p in corners.PositionOf)
                {
                    var (b, w) = BoneTexture.Influences(oss.Skin[p]);
                    bones.Add(new Vector4(b.X, b.Y, b.Z, b.W));
                    weights.Add(new Vector4(w.X, w.Y, w.Z, w.W));
                }
                unityMesh.SetUVs(1, bones);
                unityMesh.SetUVs(2, weights);
                // Conservative bind-pose margin until bounds can be measured over all animation frames.
                unityMesh.bounds = new Bounds(unityMesh.bounds.center, unityMesh.bounds.size + Vector3.one * 1.5f);
                frameCount = oss.FrameCount;
            }
            else if (file.EndsWith(".osm", StringComparison.OrdinalIgnoreCase))
            {
                var osm = OsmReader.Read(file);
                var corners = MeshCorners.Build(osm.TrianglePositions, osm.TriangleUvs);
                var ore = visual.Category == "env" && visual.Sid.StartsWith("mine", StringComparison.OrdinalIgnoreCase);
                Func<int, Vector3> orePoint = i =>
                {
                    var p = osm.Frames[0][corners.PositionOf[i]];
                    if (p.Z < 0) p = new System.Numerics.Vector3(p.X, p.Y, -p.Z * 0.45f);
                    return ToUnity(p);
                };
                unityMesh = NewMesh(sid, corners, ore ? orePoint : i => ToUnity(osm.Frames[0][corners.PositionOf[i]]), osm.Uvs, flipWinding: false);
                if (osm.Frames.Length > 1) Problems.Add($"{sid}: morph animation frozen at its first frame in GPU scene");
            }
            else
            {
                Problems.Add($"{sid}: unsupported mesh {Path.GetExtension(file)}");
                return null;
            }

            var material = new Material(MaterialFor(materialOverride ?? SeasonMaterial(mesh))) { name = sid };
            if (oss != null)
            {
                var boneTexture = new Texture2D(BoneTexture.Width(oss), BoneTexture.Height(oss), TextureFormat.RGBAFloat, false, linear: true)
                {
                    name = sid + " bones", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
                };
                boneTexture.SetPixelData(BoneTexture.Build(oss), 0);
                boneTexture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                material.EnableKeyword("_GPUSKIN");
                material.SetTexture("_BoneTex", boneTexture);
            }
            material.SetVector("_Anim", new Vector4(0, 1, 0, 1));

            var actor = new GpuActor { Sid = sid, Mesh = unityMesh, Material = material, FrameCount = frameCount };
            if (oss != null) foreach (var clip in LoadClips(visual))
            {
                var start = Mathf.Clamp(clip.Start, 0, oss.FrameCount - 1);
                var end = Mathf.Clamp(clip.End, start, oss.FrameCount - 1);
                actor.Clips[clip.Name] = (start, end - start + 1);
            }
            foreach (var child in visual.Children.Where(c => c.ParentMesh == 0))
            {
                var c = BuildGpu(child.Sid, child.Material);
                if (c != null) actor.Attached.Add(c);
            }
            // building.inc adds <actor>anim / <actor>anim2 (mill sails, banners) once a building stands; under construction they are absent
            if (visual.Category == "buildings" && constructionStage == 0)
                foreach (var name in new[] { (visual.ActorName ?? sid) + "anim", (visual.ActorName ?? sid) + "anim2" }.Where(_catalog.ContainsKey))
                {
                    var c = BuildGpu(name);
                    if (c != null) actor.Attached.Add(c);
                }
            return actor;
        }
    }
}
