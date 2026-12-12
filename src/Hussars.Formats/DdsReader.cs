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
    }
}
