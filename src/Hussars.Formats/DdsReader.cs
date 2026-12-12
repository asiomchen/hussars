using System;
using System.IO;

namespace Hussars.Formats
{
    public enum DdsFormat { Dxt1, Dxt3, Dxt5 }

    /// <summary>A block-compressed texture: the top mip first, then each smaller mip, as GPUs upload them.</summary>
    public sealed class DdsTexture
    {
        internal DdsTexture(int width, int height, int mipCount, DdsFormat format, byte[] data, int dataOffset)
        {
            Width = width;
            Height = height;
            MipCount = mipCount;
            Format = format;
            Data = data;
            DataOffset = dataOffset;
        }

        public int Width { get; }
        public int Height { get; }
        public int MipCount { get; }
        public DdsFormat Format { get; }
        /// <summary>The whole file; pixel blocks start at <see cref="DataOffset"/> (no copy).</summary>
        public byte[] Data { get; }
        public int DataOffset { get; }
        public int DataLength => Data.Length - DataOffset;

        public static int BlockBytes(DdsFormat f) => f == DdsFormat.Dxt1 ? 8 : 16;

        /// <summary>Bytes in mips 0..count-1 (4x4 blocks, at least one block per mip).</summary>
        public static long MipChainSize(int width, int height, int count, DdsFormat f)
        {
            long total = 0;
            for (var i = 0; i < count; i++)
            {
                total += (long)Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * BlockBytes(f);
                width = Math.Max(1, width / 2);
                height = Math.Max(1, height / 2);
            }
            return total;
        }
    }

    /// <summary>
    /// DDS header reader for the formats the game ships (docs/formats/materials.md: DXT1/DXT3/DXT5 2D textures only).
    /// </summary>
    public static class DdsReader
    {
        private const int HeaderSize = 128; // "DDS " + 124-byte header
        private const uint FourCcFlag = 0x4;

        public static DdsTexture Read(string path) => Read(File.ReadAllBytes(path), Path.GetFileName(path));

        public static DdsTexture Read(byte[] data, string name = ".dds")
        {
            var r = new BinaryCursor(data, name);
            if (r.FixedString(4) != "DDS " || r.U32() != 124) throw r.Error("not a DDS file");
            r.Position = 12;
            var height = r.I32();
            var width = r.I32();
            r.Position = 28;
            var mips = Math.Max(1, r.I32());
            r.Position = 80;
            var pixelFlags = r.U32();
            var fourCc = r.FixedString(4);
            if ((pixelFlags & FourCcFlag) == 0) throw r.Error("uncompressed DDS is not supported");
            DdsFormat format;
            switch (fourCc)
            {
                case "DXT1": format = DdsFormat.Dxt1; break;
                case "DXT3": format = DdsFormat.Dxt3; break;
                case "DXT5": format = DdsFormat.Dxt5; break;
                default: throw r.Error($"unsupported DDS format '{fourCc}'"); // incl. DX10 (BC7): none shipped
            }
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384) throw r.Error($"bad size {width}x{height}");

            // Keep only the mips the file really holds (some tools write a mip count larger than the data).
            var available = data.Length - HeaderSize;
            while (mips > 1 && DdsTexture.MipChainSize(width, height, mips, format) > available) mips--;
            if (DdsTexture.MipChainSize(width, height, mips, format) > available) throw r.Error("truncated pixel data");
            return new DdsTexture(width, height, mips, format, data, HeaderSize);
        }

        /// <summary>
        /// Decodes a DXT3 texture, all mips, to RGBA32 (4 bytes per pixel, mips back to back). Rows keep the file's
        /// order (file row 0 first), exactly like the raw block data, so both upload paths land the same way in Unity.
        /// For GPUs with no DXT3 format (Unity has none).
        /// </summary>
        public static byte[] DecodeDxt3(DdsTexture t)
        {
            if (t.Format != DdsFormat.Dxt3) throw new ArgumentException("not a DXT3 texture", nameof(t));
            long total = 0;
            for (int i = 0, w = t.Width, h = t.Height; i < t.MipCount; i++, w = Math.Max(1, w / 2), h = Math.Max(1, h / 2)) total += 4L * w * h;
            var rgba = new byte[total];
            var d = t.Data;
            var src = t.DataOffset;
            var dst = 0;
            var c = new byte[16]; // the block's four colours, RGBA
            for (int mip = 0, w = t.Width, h = t.Height; mip < t.MipCount; mip++, w = Math.Max(1, w / 2), h = Math.Max(1, h / 2))
            {
                for (var by = 0; by < (h + 3) / 4; by++)
                    for (var bx = 0; bx < (w + 3) / 4; bx++, src += 16)
                    {
                        Rgb565(d[src + 8] | d[src + 9] << 8, c, 0);
                        Rgb565(d[src + 10] | d[src + 11] << 8, c, 4);
                        for (var k = 0; k < 3; k++) // DXT3 colour is always the four-colour mode, whatever c0 and c1 compare as
                        {
                            c[8 + k] = (byte)((2 * c[k] + c[4 + k]) / 3);
                            c[12 + k] = (byte)((c[k] + 2 * c[4 + k]) / 3);
                        }
                        c[11] = c[15] = 255;
                        var bits = (uint)(d[src + 12] | d[src + 13] << 8 | d[src + 14] << 16 | d[src + 15] << 24);
                        for (var py = 0; py < 4 && by * 4 + py < h; py++)
                            for (var px = 0; px < 4 && bx * 4 + px < w; px++)
                            {
                                var sel = (int)(bits >> (2 * (py * 4 + px))) & 3;
                                var o = dst + 4 * ((by * 4 + py) * w + bx * 4 + px);
                                Buffer.BlockCopy(c, sel * 4, rgba, o, 3);
                                rgba[o + 3] = (byte)((d[src + py * 2 + px / 2] >> (px % 2 * 4) & 0xF) * 17);
                            }
                    }
                dst += 4 * w * h;
            }
            return rgba;
        }

        private static void Rgb565(int v, byte[] to, int at)
        {
            int r = v >> 11 & 31, g = v >> 5 & 63, b = v & 31;
            to[at] = (byte)(r << 3 | r >> 2);
            to[at + 1] = (byte)(g << 2 | g >> 4);
            to[at + 2] = (byte)(b << 3 | b >> 2);
            to[at + 3] = 255;
        }
    }
}
