#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Hussars.Formats;
using Hussars.Importer;
using Hussars.Sim;
using UnityEngine;

namespace Hussars.Game.Rendering
{
    /// <summary>
    /// The ground plate under a building (the paved yard of a mill or town hall). The original adds a decal to every building that has a <c>Decal</c> block in
    /// <c>data/game/var/objcustom.cfg</c> (scripts/units/building.inc/initial.inc, <c>_unit_AddDecoration</c> in lib/unit.script): the texture is
    /// <c>terrain/decals/buildings/&lt;sid&gt;d.dds</c> (<c>...dw.dds</c> in winter), a square of <c>scale * object scale</c> tiles turned by the building's roll plus the block's angle,
    /// moved by (offx, offy). Here it is a grid of quads laid on the terrain and drawn with the alpha-blended sprite shader.
    /// shortcut: the 1.3 texture margin of the original is not drawn (the texture spans the square), and the light on it is a flat tint instead of the terrain's lighting.
    /// </summary>
    public sealed class BuildingDecals
    {
        private const int Cells = 12;
        private const float Lift = 0.06f;   // above the ground; the sprite shader does not write depth
        private static readonly Color Tint = new Color(0.82f, 0.79f, 0.72f, 1);

        private sealed class Plate { public Mesh Mesh = null!; public Material Material = null!; public Unit Unit = null!; }

        private readonly Dictionary<string, (float Scale, float OffX, float OffY, float Angle)> _custom = new Dictionary<string, (float, float, float, float)>();
        private readonly Dictionary<string, Material?> _materials = new Dictionary<string, Material?>();
        private readonly Dictionary<Unit, Plate?> _plates = new Dictionary<Unit, Plate?>();
        private readonly string _dir;
        private readonly bool _winter;
        private readonly MapTerrain _terrain;
        private readonly Func<string, Texture2D?> _texture;

        /// <param name="texture">Loads a .dds by full path (the model builder's loader).</param>
        public BuildingDecals(GameInstall install, MapTerrain terrain, bool winter, Func<string, Texture2D?> texture)
        {
            _terrain = terrain; _winter = winter; _texture = texture;
            _dir = Path.Combine(install.DataDir, "terrain", "decals", "buildings");
            var file = Path.Combine(install.DataDir, "game", "var", "objcustom.cfg");
            if (File.Exists(file)) ParseCustom(File.ReadAllLines(file));
        }

        /// <summary>The entries are <c>[*] : struct.begin</c> blocks with <c>sid = x</c> and a nested <c>Decal : struct.begin</c> of scale, offx, offy, angle.</summary>
        private void ParseCustom(string[] lines)
        {
            string? sid = null;
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.StartsWith("sid =", StringComparison.Ordinal)) { sid = line.Substring(5).Trim(); continue; }
                if (sid == null || !line.StartsWith("Decal : struct.begin", StringComparison.Ordinal)) continue;
                float scale = 0, ox = 0, oy = 0, angle = 0;
                for (var j = i + 1; j < lines.Length && !lines[j].Trim().StartsWith("struct.end", StringComparison.Ordinal); j++)
                {
                    var m = Regex.Match(lines[j], @"^\s*(scale|offx|offy|angle)\s*=\s*(-?[\d.]+)");
                    if (!m.Success || !float.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) continue;
                    switch (m.Groups[1].Value) { case "scale": scale = v; break; case "offx": ox = v; break; case "offy": oy = v; break; default: angle = v; break; }
                }
                if (scale > 0) _custom[sid] = (scale, ox, oy, angle);
            }
        }

        private Material? MaterialOf(string sid)
        {
            if (_materials.TryGetValue(sid, out var cached)) return cached;
            Material? material = null;
            var path = Path.Combine(_dir, sid + "d" + (_winter ? "w" : "") + ".dds");
            if (!File.Exists(path)) path = Path.Combine(_dir, sid + "d.dds");
            var texture = File.Exists(path) ? _texture(path) : null;
            var shader = Shader.Find("Hussars/Sprite");
            if (texture != null && shader != null)
            {
                texture.wrapMode = TextureWrapMode.Clamp;
                material = new Material(shader) { name = sid + "d", renderQueue = 2990 };   // below the other transparent effects, above the opaque ground
                material.SetTexture("_BaseMap", texture);
                material.SetColor("_Tint", Tint);
            }
            _materials[sid] = material;
            return material;
        }

        /// <summary>Draws the plate of every standing or building site; <paramref name="scaleYaw"/> gives the building's model scale and yaw (the yaw is 90 - roll).</summary>
        public void Draw(IEnumerable<Unit> units, Func<string, (float Scale, float Yaw)> scaleYaw)
        {
            foreach (var u in units)
            {
                if (u.Dead || !u.Type.IsBuilding) continue;
                if (!_plates.TryGetValue(u, out var plate))
                {
                    plate = null;
                    if (_custom.TryGetValue(u.Type.Sid, out var c) && MaterialOf(u.Type.Sid) is Material material)
                    {
                        var (scale, yaw) = scaleYaw(u.Type.Sid);
                        plate = new Plate { Unit = u, Material = material, Mesh = Build(u, c.Scale * scale, yaw - c.Angle, c.OffX, c.OffY) };
                    }
                    _plates[u] = plate;
                }
                if (plate != null) Graphics.DrawMesh(plate.Mesh, Matrix4x4.identity, plate.Material, 0);
            }
            // a destroyed building takes its plate away
            List<Unit>? gone = null;
            foreach (var kv in _plates) if (kv.Key.Dead) (gone ??= new List<Unit>()).Add(kv.Key);
            if (gone != null) foreach (var u in gone) { if (_plates[u] is Plate p) UnityEngine.Object.Destroy(p.Mesh); _plates.Remove(u); }
        }

        private Mesh Build(Unit u, float size, float yaw, float offX, float offY)
        {
            var turn = Quaternion.Euler(0, yaw, 0);
            var centre = new Vector3(u.X, 0, u.Z) + turn * new Vector3(offX, 0, offY);
            var vertices = new Vector3[(Cells + 1) * (Cells + 1)];
            var uvs = new Vector2[vertices.Length];
            for (var iz = 0; iz <= Cells; iz++)
                for (var ix = 0; ix <= Cells; ix++)
                {
                    float fx = ix / (float)Cells, fz = iz / (float)Cells;
                    var p = centre + turn * new Vector3((fx - 0.5f) * size, 0, (fz - 0.5f) * size);
                    p.y = _terrain.HeightAt(p.x, p.z) + Lift;
                    vertices[iz * (Cells + 1) + ix] = p;
                    uvs[iz * (Cells + 1) + ix] = new Vector2(fx, fz);
                }
            var indices = new List<int>(Cells * Cells * 6);
            for (var iz = 0; iz < Cells; iz++)
                for (var ix = 0; ix < Cells; ix++)
                {
                    int a = iz * (Cells + 1) + ix, b = a + 1, c = a + Cells + 1, d = c + 1;
                    indices.AddRange(new[] { a, c, d, a, d, b });
                }
            var mesh = new Mesh { name = u.Type.Sid + " decal", vertices = vertices, uv = uvs };
            mesh.SetIndices(indices, MeshTopology.Triangles, 0);
            mesh.bounds = new Bounds(centre, new Vector3(size * 1.5f, 20, size * 1.5f));
            return mesh;
        }
    }
}
