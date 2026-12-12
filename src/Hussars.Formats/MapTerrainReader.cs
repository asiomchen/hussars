using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Hussars.Formats
{
    /// <summary>The terrain portion of a Cossacks 3 .map, in game world coordinates (origin at the centre).</summary>
    public sealed class MapTerrain
    {
        internal MapTerrain(int width, int height, float[] heights, byte[] cells)
        {
            Width = width;
            Height = height;
            Heights = heights;
            Cells = cells;
        }

        public int Width { get; }
        public int Height { get; }
        /// <summary>Corner heights, indexed as x * (Height + 1) + (Height - z).</summary>
        public float[] Heights { get; }
        /// <summary>37 bytes per tile, indexed as (x * Height + z) * 37. The first four bytes are corner tile IDs.</summary>
        public byte[] Cells { get; }

        public float CornerHeight(int x, int z) => Heights[x * (Height + 1) + Height - z];

        public byte TileId(int x, int z, int corner) => Cells[(x * Height + z) * 37 + corner];

        public float HeightAt(float worldX, float worldZ)
        {
            var fx = Math.Max(0, Math.Min(Width, worldX + Width * 0.5f));
            var fz = Math.Max(0, Math.Min(Height, worldZ + Height * 0.5f));
            var x = Math.Min(Width - 1, (int)fx);
            var z = Math.Min(Height - 1, (int)fz);
            var dx = fx - x;
            var dz = fz - z;
            return CornerHeight(x, z) * (1 - dx) * (1 - dz)
                 + CornerHeight(x + 1, z) * dx * (1 - dz)
                 + CornerHeight(x, z + 1) * (1 - dx) * dz
                 + CornerHeight(x + 1, z + 1) * dx * dz;
        }
    }

    /// <summary>A saved map object's header. The rest of its game state is not needed for rendering placement.</summary>
    public sealed class MapObject
    {
        internal MapObject(string category, string type, string owner, float x, float y, float z)
        {
            Category = category; Type = type; Owner = owner; X = x; Y = y; Z = z;
        }

        public string Category { get; }
        public string Type { get; }
        public string Owner { get; }
        public float X { get; }
        public float Y { get; }
        public float Z { get; }
        public float ScaleX { get; internal set; } = 1;
        public float ScaleY { get; internal set; } = 1;
        public float ScaleZ { get; internal set; } = 1;
        public float RotationY { get; internal set; }
        public float RotationW { get; internal set; } = 1;
    }

    /// <summary>Reads only TerrainMap from a saved .map; other game-state sections are left untouched.</summary>
    public static class MapTerrainReader
    {
        private const string MarkerName = "TerrainMapBegin";
        private const int CellBytes = 37;

        public static MapTerrain Read(string path) => Read(File.ReadAllBytes(path), Path.GetFileName(path));

        public static MapTerrain Read(byte[] data, string name = ".map")
        {
            var r = new BinaryCursor(data, name);
            var at = FindMarker(data, MarkerName, 0, data.Length);
            if (at < 0) throw new InvalidDataException($"{name}: missing {MarkerName}");
            r.Position = at + 4 + MarkerName.Length;
            var width = r.I32();
            var height = r.I32();
            r.U32(); // collision channels
            if (width <= 0 || height <= 0 || width > 2048 || height > 2048)
                throw r.Error($"implausible terrain size {width}x{height}");
            r.Position++; // 0x40 tag
            var typeBytes = 16L * width * height; // half-tile collision tags
            var heightBytes = 4L * (width + 1) * (height + 1);
            var cellBytes = (long)CellBytes * width * height;
            if (typeBytes + 44 + 8 + heightBytes + cellBytes > r.Remaining)
                throw r.Error("truncated terrain payload");
            r.Position += (int)typeBytes + 44;
            if (r.I32() != width || r.I32() != height)
                throw r.Error("height block size differs from terrain size");
            var heights = new float[(width + 1) * (height + 1)];
            for (var i = 0; i < heights.Length; i++)
            {
                var h = r.F32();
                if (float.IsNaN(h) || float.IsInfinity(h)) throw r.Error("non-finite height");
                heights[i] = h;
            }
            var cells = new byte[(int)cellBytes];
            Buffer.BlockCopy(data, r.Position, cells, 0, cells.Length);
            return new MapTerrain(width, height, heights, cells);
        }

        /// <summary>Reads object positions and actor IDs from the Players section; opaque object state is skipped.</summary>
        public static IReadOnlyList<MapObject> ReadObjects(byte[] data, string name = ".map")
        {
            var players = FindMarker(data, "PlayersBegin", 0, data.Length);
            if (players < 0) throw new InvalidDataException($"{name}: missing PlayersBegin");
            var end = FindMarker(data, "PlayersEnd", players + 16, data.Length);
            if (end < 0) throw new InvalidDataException($"{name}: missing PlayersEnd");
            var objects = new List<MapObject>();
            var next = players + 16;
            while (true)
            {
                var at = FindMarker(data, "GameObjectBegin", next, end);
                if (at < 0) break;
                var close = FindMarker(data, "GameObjectEnd", at + 19, end);
                if (close < 0) throw new InvalidDataException($"{name}: unterminated GameObject at {at}");
                var r = new BinaryCursor(data, name) { Position = at + 19 };
                var category = ReadString(r);
                var type = ReadString(r);
                var positionAt = r.Position;
                var x = r.F32(); var y = r.F32(); var z = r.F32();
                ReadString(r); // object instance name
                ReadString(r); // repeated type
                ReadString(r); // repeated category
                var owner = ReadString(r);
                if (r.Position > close) throw r.Error("object header extends past GameObjectEnd");
                if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z) ||
                    float.IsInfinity(x) || float.IsInfinity(y) || float.IsInfinity(z))
                    throw r.Error("non-finite object position");
                var obj = new MapObject(category, type, owner, x, y, z);
                // The saved transform repeats xyz followed by -1, then scale and a Y-axis quaternion.
                for (var i = r.Position; i + 45 <= close; i++)
                {
                    var same = true;
                    for (var j = 0; j < 12; j++)
                        if (data[i + j] != data[positionAt + j]) { same = false; break; }
                    if (!same || data[i + 12] != 0 || data[i + 13] != 0 || data[i + 14] != 128 || data[i + 15] != 191) continue;
                    obj.ScaleX = BitConverter.ToSingle(data, i + 16);
                    obj.ScaleY = BitConverter.ToSingle(data, i + 20);
                    obj.ScaleZ = BitConverter.ToSingle(data, i + 24);
                    obj.RotationY = BitConverter.ToSingle(data, i + 33);
                    obj.RotationW = BitConverter.ToSingle(data, i + 41);
                    break;
                }
                objects.Add(obj);
                next = close + 4 + "GameObjectEnd".Length;
            }
            return objects;
        }

        private static string ReadString(BinaryCursor r)
        {
            var length = r.I32();
            if (length < 0 || length > 4096 || length > r.Remaining) throw r.Error("invalid object string length");
            return r.FixedString(length);
        }

        private static int FindMarker(byte[] data, string name, int start, int end)
        {
            var marker = Encoding.ASCII.GetBytes(name);
            for (var i = start + 4; i <= end - marker.Length; i++)
            {
                if (data[i - 4] != marker.Length || data[i - 3] != 0 || data[i - 2] != 0 || data[i - 1] != 0) continue;
                var match = true;
                for (var j = 0; j < marker.Length; j++)
                    if (data[i + j] != marker[j]) { match = false; break; }
                if (match) return i - 4;
            }
            return -1;
        }
    }
}
