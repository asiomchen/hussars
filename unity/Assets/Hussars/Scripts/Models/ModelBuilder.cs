#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hussars.Formats;
using Hussars.Importer;
using Unity.Collections;
using UnityEngine;
using AafClip = Hussars.Formats.AnimationClip;
using UnityEngine.Rendering;

namespace Hussars.Game.Models
{
    /// <summary>
    /// Builds Unity objects from the original game's actors (catalog entry → meshes, textures, bone animation).
    /// Axes: the game is Z-up; Unity is Y-up, so (x, y, z) → (x, z, y). That swap mirrors, which flips
    /// triangle winding: .oss meshes then need their triangles reversed, .osm meshes already wind the other way
    /// (measured by signed volume over the shipped files; see docs/formats/oss.md and osm.md).
    /// </summary>
    public sealed partial class ModelBuilder
    {
        private readonly IReadOnlyDictionary<string, ObjectVisual> _catalog;
        private readonly Dictionary<string, Texture2D?> _textures = new Dictionary<string, Texture2D?>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Material> _materials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
        private readonly Shader _shader;

        public List<string> Problems { get; } = new List<string>();

        /// <summary>
        /// Colour for player-colour masked materials built from now on.
        /// shortcut: one colour per builder; per-object colours (a MaterialPropertyBlock) come with the game view.
        /// </summary>
        public Color PlayerColor { get; set; } = Color.white;

        public ModelBuilder(IReadOnlyDictionary<string, ObjectVisual> catalog)
        {
            _catalog = catalog;
            _shader = Shader.Find("Hussars/Actor")
                ?? Shader.Find(GraphicsSettings.currentRenderPipeline != null ? "Universal Render Pipeline/Lit" : "Standard");
        }

        public static Vector3 ToUnity(System.Numerics.Vector3 v) => new Vector3(v.X, v.Z, v.Y);

        /// <summary>
        /// The game rotates a vertex by the inverse of the stored quaternion; mirrored into Unity axes that is (x, z, y, w).
        /// </summary>
        public static Quaternion ToUnityInverse(System.Numerics.Quaternion q) => new Quaternion(q.X, q.Z, q.Y, q.W);

        /// <summary>The object and its attached children (e.g. a rider's horse), mesh 0 at LOD 0. Null if it has no actor.</summary>
        public GameObject? Build(string sid, MaterialRef? materialOverride = null)
        {
            if (!_catalog.TryGetValue(sid, out var visual) || visual.Meshes.Count == 0)
            {
                Problems.Add($"{sid}: no actor or mesh in the catalog");
                return null;
            }
            // shortcut: the finished mesh at LOD 0; construction/death stages (MeshRole) and LODs come with the game view.
            var mesh = visual.Meshes.FirstOrDefault(m => m.Role == MeshRole.Finished) ?? visual.Meshes[0];
            var file = BestLod(mesh);
            if (file == null || !File.Exists(file))
            {
                Problems.Add($"{sid}: mesh file missing");
                return null;
            }

            var go = new GameObject(sid);
            var material = MaterialFor(materialOverride ?? SeasonMaterial(mesh));
            if (file.EndsWith(".oss", StringComparison.OrdinalIgnoreCase)) BuildSkinned(go, OssReader.Read(file), material, visual);
            else BuildStatic(go, OsmReader.Read(file), material, visual);

            // Children from autochildrenproperty, plus the ones the game's scripts attach by name (building banners and
            // ship sails; unit.script / building.inc). The scripts set no matrix for these: they sit at the parent's origin.
            var attached = visual.Children.Where(c => c.ParentMesh == 0).Select(c => (c.Sid, c.Material)).ToList();
            var actor = visual.ActorName ?? sid;
            if (visual.Category == "buildings") attached.AddRange(new[] { actor + "anim", actor + "anim2" }.Where(_catalog.ContainsKey).Select(n => (n, (MaterialRef?)null)));
            else if (visual.Category == "units" && _catalog.ContainsKey(actor + "_sail")) attached.Add((actor + "_sail", null));
            foreach (var (childSid, childMaterial) in attached)
            {
                var c = Build(childSid, childMaterial);
                if (c != null) c.transform.SetParent(go.transform, worldPositionStays: false);
            }
            return go;
        }

        private static void BuildStatic(GameObject go, OsmMesh osm, Material material, ObjectVisual visual)
        {
            var corners = MeshCorners.Build(osm.TrianglePositions, osm.TriangleUvs);
            // Ore deposits (minegold/mineiron/minecoal): the mesh is a crater bowl below the ground plate. Flat terrain would hide the
            // pit, and lifting the whole mesh raised the plate into a floating disk; instead fold the negative depth up into a low,
            // ground-hugging rubble/cracked patch and keep the outer plate flush with the terrain (SkirmishGame.MineLift = 0).
            var ore = visual.Category == "env" && visual.Sid.StartsWith("mine", StringComparison.OrdinalIgnoreCase);
            Vector3 MinePoint(int i)
            {
                var p = osm.Frames[0][corners.PositionOf[i]];
                if (ore && p.Z < 0) p = new System.Numerics.Vector3(p.X, p.Y, -p.Z * 0.45f);
                return ToUnity(p);
            }
            Func<int, Vector3> point = ore ? MinePoint : i => ToUnity(osm.Frames[0][corners.PositionOf[i]]);
            var mesh = NewMesh(go.name, corners, point, osm.Uvs, flipWinding: false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            // More than one frame: a vertex-morph mesh (sail, banner, balloon); the clips come from the object's .aaf.
            if (osm.Frames.Length > 1) go.AddComponent<MorphPlayer>().Init(osm, corners, mesh, LoadClips(visual));
        }

        private static void BuildSkinned(GameObject go, OssMesh oss, Material material, ObjectVisual visual)
        {
            var corners = MeshCorners.Build(oss.TrianglePositions, oss.TriangleUvs);
            var mesh = NewMesh(go.name, corners, i => ToUnity(oss.Positions[corners.PositionOf[i]]), oss.Uvs, flipWinding: true);

            var counts = new NativeArray<byte>(corners.PositionOf.Length, Allocator.Temp);
            var weights = new List<BoneWeight1>();
            for (var i = 0; i < counts.Length; i++)
            {
                var skin = oss.Skin[corners.PositionOf[i]].OrderByDescending(w => w.Weight).ToArray(); // Unity wants heaviest first
                counts[i] = (byte)skin.Length;
                foreach (var w in skin) weights.Add(new BoneWeight1 { boneIndex = w.Bone, weight = w.Weight });
            }
            var weightArray = new NativeArray<BoneWeight1>(weights.ToArray(), Allocator.Temp);
            mesh.SetBoneWeights(counts, weightArray);
            counts.Dispose();
            weightArray.Dispose();

            // Each bone is a rigid transform about the model origin, so bones are flat children of the root
            // with identity bind poses.
            var bones = new Transform[oss.BoneCount];
            for (var b = 0; b < bones.Length; b++)
            {
                bones[b] = new GameObject("bone" + b).transform;
                bones[b].SetParent(go.transform, worldPositionStays: false);
            }
            mesh.bindposes = Enumerable.Repeat(Matrix4x4.identity, bones.Length).ToArray();

            var renderer = go.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = bones;
            renderer.sharedMaterial = material;
            renderer.quality = SkinQuality.Auto;
            renderer.updateWhenOffscreen = true; // bounds follow the pose; cheap at viewer scale

            var player = go.AddComponent<ClipPlayer>();
            player.Init(oss, bones, LoadClips(visual));
        }

        internal static List<AafClip> LoadClips(ObjectVisual visual)
        {
            if (visual.AnimationsFile == null || !File.Exists(visual.AnimationsFile)) return new List<AafClip>();
            return AafReader.Parse(GameEncoding.ReadText(visual.AnimationsFile), visual.AnimationsFile, new List<string>());
        }

        internal static Mesh NewMesh(string name, MeshCorners corners, Func<int, Vector3> position, System.Numerics.Vector2[] uvs, bool flipWinding)
        {
            var n = corners.PositionOf.Length;
            var vertices = new Vector3[n];
            var uv = new Vector2[n];
            for (var i = 0; i < n; i++)
            {
                vertices[i] = position(i);
                var t = uvs[corners.UvOf[i]];
                // V flipped: raw DDS rows (top row first) land at Unity's v = 0, but the game's v = 0 is the bottom of the image.
                // Checked on data: sampling a building atlas at 1 - v puts 0.1% of triangles on its black (unused) texels, v as stored 11%.
                uv[i] = new Vector2(t.X, 1 - t.Y);
            }
            var indices = (int[])corners.Indices.Clone();
            if (flipWinding)
                for (var i = 0; i < indices.Length; i += 3) (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);

            var mesh = new Mesh { name = name, indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = indices;
            mesh.RecalculateNormals(); // shortcut: normals split at UV seams; smooth across them if seams show in lighting
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// The most detailed LOD file. Buildings of 104 actors (the Dutch, Danish and Saxon ones among them) list a 24-vertex stub
        /// (<c>...b.osm</c>) as LOD 0 and the real model as LOD 1, so "first LOD" drew nothing. The biggest file is the real one.
        /// </summary>
        internal static string? BestLod(MeshVisual mesh) =>
            mesh.Lods.Select(l => l.File).Where(File.Exists).OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();

        /// <summary>Winter swaps materials only (docs/formats/buildings.md): the mesh's winter entry at the index of its default summer one.</summary>
        public bool Winter;

        internal MaterialRef? SeasonMaterial(MeshVisual mesh)
        {
            if (!Winter || mesh.Material == null) return mesh.Material;
            var at = 0;
            for (var i = 0; i < mesh.SummerMaterials.Count; i++)
                if (mesh.SummerMaterials[i].Name == mesh.Material.Name) { at = i; break; }
            return at < mesh.WinterMaterials.Count ? mesh.WinterMaterials[at] : mesh.Material;
        }

        internal Material MaterialFor(MaterialRef? reference)
        {
            var key = (reference?.Name ?? "") + "|" + (reference?.Texture ?? "") + "|" + PlayerColor;
            if (_materials.TryGetValue(key, out var cached)) return cached;
            var material = new Material(_shader) { name = reference?.Name ?? "untextured" };
            if (material.HasProperty("_PlayerColor"))
            {
                // docs/formats/materials.md: alpha is a player-colour mask on tfRGBA opaque materials, opacity on bmAlphaTest50.
                var c = PlayerColor;
                material.SetColor("_PlayerColor", new Color(c.r, c.g, c.b, reference?.PlayerColorMask == true ? 1 : 0));
                material.SetFloat("_AlphaTest", reference?.AlphaTest == true ? 1 : 0);
                if (reference?.AlphaTest == true)
                {
                    material.EnableKeyword("_ALPHATEST_ON");
                    material.SetFloat("_AlphaToMask", 1);
                    material.SetFloat("_Cutoff", 0.44f);   // fuller crowns: the default 0.5 left conifers and leaf cards thin and spiky at gameplay distance
                }
                material.SetFloat("_Cull", reference?.DoubleSided == true ? (float)CullMode.Off : (float)CullMode.Back);
                // Ore plates are alpha-tested cut-outs like foliage, but must keep their raw texture colours (no foliage mip boost, grade or tint).
                var plainCutout = reference?.Name != null && reference.Name.StartsWith("mine", StringComparison.OrdinalIgnoreCase);
                if (material.HasProperty("_Foliage")) material.SetFloat("_Foliage", reference?.EmissionOnly == true || plainCutout ? 0f : 1f);
                if (plainCutout && material.HasProperty("_Cutoff")) material.SetFloat("_Cutoff", 0.5f);
                // not applied: scaling ambient by the data value (0.157 buildings, 0.25 units/trees) darkened trees to black and left the hall flat (2026-12-15); _LightMul stays at its default 1
                // diffuse 0 + emission (the fields): unlit, texture x emission (alpha 1 switches the shader's lighting off).
                // The original multiplies raw sRGB texels by the emission; Unity decodes the texture first, so convert the
                // emission to linear to keep the same product, and cut fields hard at 0.5 instead of the foliage 0.44.
                if (reference?.EmissionOnly == true)
                {
                    static float Linear(float v) => v <= 0.04045f ? v / 12.92f : (float)Math.Pow((v + 0.055f) / 1.055f, 2.4f);
                    material.SetColor("_Emission", new Color(Linear(reference.Emission[0]), Linear(reference.Emission[1]), Linear(reference.Emission[2]), 1));
                    material.SetFloat("_Cutoff", 0.5f);
                }
            }
            var texture = reference?.Texture != null ? Texture(reference.Texture) : null;
            if (texture != null)
            {
                material.mainTexture = texture;
                if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            }
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.1f);
            _materials[key] = material;
            return material;
        }

        internal Texture2D? Texture(string path)
        {
            if (_textures.TryGetValue(path, out var cached)) return cached;
            Texture2D? texture = null;
            try
            {
                var dds = DdsReader.Read(path);
                byte[] data;
                TextureFormat format;
                if (dds.Format == DdsFormat.Dxt3)
                {
                    // Unity has no DXT3 (6 pine textures): decode to RGBA32. Both paths keep the file's row order.
                    data = DdsReader.DecodeDxt3(dds);
                    format = TextureFormat.RGBA32;
                }
                else
                {
                    format = dds.Format == DdsFormat.Dxt1 ? TextureFormat.DXT1 : TextureFormat.DXT5;
                    data = new byte[(int)DdsTexture.MipChainSize(dds.Width, dds.Height, dds.MipCount, dds.Format)];
                    Buffer.BlockCopy(dds.Data, dds.DataOffset, data, 0, data.Length);
                }
                texture = new Texture2D(dds.Width, dds.Height, format, dds.MipCount, linear: false) { name = Path.GetFileName(path) };
                texture.LoadRawTextureData(data);
                texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            }
            catch (Exception e)
            {
                Problems.Add($"{Path.GetFileName(path)}: {e.Message}");
            }
            _textures[path] = texture;
            return texture;
        }
    }
}
