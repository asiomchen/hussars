#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hussars.Formats;
using Hussars.Importer;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hussars.Game.Rendering
{
    /// <summary>Builds a saved map's heightfield with its summer tile textures, all loaded from the user's game install.</summary>
    public static class MapLandscape
    {
        private const int ChunkSize = 32;
        private const int TextureSize = 512; // source DDS mip 1; one array format for all tile materials

        /// <param name="season">"Summer" or "Winter", a terrain preset name (Autumn and Spring use Summer's tiles in the game).</param>
        public static GameObject Build(MapTerrain map, GameInstall install, string season = "Summer")
        {
            var ids = new SortedSet<byte>();
            for (var i = 0; i < map.Cells.Length; i += 37)
                for (var corner = 0; corner < 4; corner++) ids.Add(map.Cells[i + corner]);
            var layerOf = new int[256];
            var textures = TileTextures(install, ids, layerOf, season);
            var shader = Shader.Find("Hussars/TerrainBlend")
                ?? throw new InvalidOperationException("Hussars/TerrainBlend shader is missing from the player");
            var material = new Material(shader) { name = "Map terrain" };
            material.SetTexture("_TileTex", textures);

            var root = new GameObject("Map landscape");
            for (var x = 0; x < map.Width; x += ChunkSize)
                for (var z = 0; z < map.Height; z += ChunkSize)
                {
                    var endX = Math.Min(x + ChunkSize, map.Width);
                    var endZ = Math.Min(z + ChunkSize, map.Height);
                    var go = new GameObject($"Terrain {x},{z}", typeof(MeshFilter), typeof(MeshRenderer));
                    go.transform.SetParent(root.transform, false);
                    go.GetComponent<MeshFilter>().sharedMesh = Chunk(map, layerOf, x, z, endX, endZ);
                    var renderer = go.GetComponent<MeshRenderer>();
                    renderer.sharedMaterial = material;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = true;
                }
            return root;
        }

        private static Texture2DArray TileTextures(GameInstall install, SortedSet<byte> ids, int[] layerOf, string season)
        {
            var text = new StructText(install.Root);
            var summer = text.Sections(@".\data\terrain\tiles\terrain.presets")
                .First(s => s.Get("SetName") == season);
            var materials = text.Sections(@".\data\terrain\tiles\tiles.mat")
                .Where(s => s.Get("Material.Name") != null)
                .ToDictionary(s => s.Get("Material.Name")!, StringComparer.OrdinalIgnoreCase);
            var array = new Texture2DArray(TextureSize, TextureSize, ids.Count, TextureFormat.DXT1, true, false)
            {
                name = season + " terrain tiles", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Repeat,
                anisoLevel = 4,
            };
            var layer = 0;
            foreach (var id in ids)
            {
                var block = summer.Get($"Blocks[{id}].TileBlock")
                    ?? throw new InvalidDataException($"{season} terrain has no tile {id}");
                if (!materials.TryGetValue(block, out var mat)) throw new InvalidDataException($"No terrain material for {block}");
                var gamePath = mat.Get("Material.Texture.image")
                    ?? throw new InvalidDataException($"No terrain texture for {block}");
                var path = text.MapPath(gamePath)
                    ?? throw new FileNotFoundException($"Terrain texture {gamePath} is missing");
                var dds = DdsReader.Read(path);
                if (dds.Format != DdsFormat.Dxt1 || dds.Width != dds.Height || dds.Width < TextureSize)
                    throw new InvalidDataException($"Unsupported terrain texture {Path.GetFileName(path)}: {dds.Width}x{dds.Height} {dds.Format}");
                var firstMip = 0;
                for (var size = dds.Width; size > TextureSize; size >>= 1) firstMip++;
                if (dds.Width >> firstMip != TextureSize || firstMip + array.mipmapCount > dds.MipCount)
                    throw new InvalidDataException($"Terrain texture {Path.GetFileName(path)} lacks 512px mip chain");
                for (var mip = 0; mip < array.mipmapCount; mip++)
                {
                    var sourceMip = firstMip + mip;
                    var sourceSize = Math.Max(1, dds.Width >> sourceMip);
                    var offset = dds.DataOffset + (int)DdsTexture.MipChainSize(dds.Width, dds.Height, sourceMip, dds.Format);
                    var bytes = (int)DdsTexture.MipChainSize(sourceSize, sourceSize, 1, dds.Format);
                    var pixels = new byte[bytes];
                    Buffer.BlockCopy(dds.Data, offset, pixels, 0, bytes);
                    array.SetPixelData(pixels, mip, layer);
                }
                layerOf[id] = layer++;
            }
            array.Apply(false, true);
            return array;
        }

        private static Mesh Chunk(MapTerrain map, int[] layerOf, int fromX, int fromZ, int toX, int toZ)
        {
            var tiles = (toX - fromX) * (toZ - fromZ);
            var vertices = new Vector3[tiles * 4];
            var normals = new Vector3[tiles * 4];
            var uv = new Vector2[tiles * 4];
            var layers = new Vector4[tiles * 4];
            var triangles = new int[tiles * 6];
            var tile = 0;
            for (var x = fromX; x < toX; x++)
                for (var z = fromZ; z < toZ; z++, tile++)
                {
                    var v = tile * 4;
                    var t = tile * 6;
                    var ids = new Vector4(layerOf[map.TileId(x, z, 0)], layerOf[map.TileId(x, z, 1)],
                                          layerOf[map.TileId(x, z, 2)], layerOf[map.TileId(x, z, 3)]);
                    Vertex(x, z, 0, 0, v);
                    Vertex(x, z + 1, 0, 1, v + 1);
                    Vertex(x + 1, z, 1, 0, v + 2);
                    Vertex(x + 1, z + 1, 1, 1, v + 3);
                    triangles[t] = v; triangles[t + 1] = v + 1; triangles[t + 2] = v + 2;
                    triangles[t + 3] = v + 2; triangles[t + 4] = v + 1; triangles[t + 5] = v + 3;

                    void Vertex(int cx, int cz, int u, int w, int at)
                    {
                        vertices[at] = new Vector3(cx - map.Width * 0.5f, map.CornerHeight(cx, cz), cz - map.Height * 0.5f);
                        var left = map.CornerHeight(Math.Max(0, cx - 1), cz);
                        var right = map.CornerHeight(Math.Min(map.Width, cx + 1), cz);
                        var down = map.CornerHeight(cx, Math.Max(0, cz - 1));
                        var up = map.CornerHeight(cx, Math.Min(map.Height, cz + 1));
                        normals[at] = new Vector3(left - right, 2, down - up).normalized;
                        uv[at] = new Vector2(u, w);
                        layers[at] = ids;
                    }
                }
            var mesh = new Mesh { name = $"terrain {fromX},{fromZ}" };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uv;
            mesh.SetUVs(1, layers);
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
