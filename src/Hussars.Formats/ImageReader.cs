using System;
using System.IO;

namespace Hussars.Formats
{
    /// <summary>A decoded 8-bit RGBA image; row 0 is the top row of the picture.</summary>
    public sealed class RgbaImage
    {
        public RgbaImage(int width, int height, byte[] pixels, bool hasAlpha)
        {
            Width = width; Height = height; Pixels = pixels; HasAlpha = hasAlpha;
        }

        public int Width { get; }
        public int Height { get; }
        /// <summary>RGBA, 4 bytes per pixel, rows top to bottom.</summary>
        public byte[] Pixels { get; }
        /// <summary>False for 24-bit files; their alpha bytes are 0, as the game's GetBitmapPixel reports them.</summary>
        public bool HasAlpha { get; }

        public byte R(int x, int y) => Pixels[(y * Width + x) * 4];
        public byte G(int x, int y) => Pixels[(y * Width + x) * 4 + 1];
        public byte B(int x, int y) => Pixels[(y * Width + x) * 4 + 2];
        public byte A(int x, int y) => Pixels[(y * Width + x) * 4 + 3];
    }

    /// <summary>The image formats the map generator reads: truecolour TGA (raw or RLE) and uncompressed BMP.</summary>
    public static class ImageReader
    {
        public static RgbaImage Read(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var name = Path.GetFileName(path);
            return path.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase) ? ReadBmp(bytes, name) : ReadTga(bytes, name);
        }

        public static RgbaImage ReadTga(byte[] data, string name = ".tga")
        {
            var r = new BinaryCursor(data, name);
            if (data.Length < 18) throw r.Error("truncated TGA header");
            int idLength = data[0], colorMapType = data[1], type = data[2];
            int width = data[12] | data[13] << 8, height = data[14] | data[15] << 8, bpp = data[16], desc = data[17];
            if (colorMapType != 0 || (type != 2 && type != 10) || (bpp != 24 && bpp != 32))
                throw r.Error($"unsupported TGA (type {type}, colour map {colorMapType}, {bpp} bpp)");
            if (width == 0 || height == 0 || width > 8192 || height > 8192) throw r.Error($"implausible TGA size {width}x{height}");
            if ((desc & 0x10) != 0) throw r.Error("right-to-left TGA");
            var bytesPer = bpp / 8;
            var raw = new byte[width * height * bytesPer];
            var p = 18 + idLength;
            if (type == 2)
            {
                if (p + raw.Length > data.Length) throw r.Error("truncated TGA pixels");
                Buffer.BlockCopy(data, p, raw, 0, raw.Length);
            }
            else
                for (var o = 0; o < raw.Length;)
                {
                    if (p >= data.Length) throw r.Error("truncated TGA RLE data");
                    var head = data[p++];
                    var count = (head & 0x7f) + 1;
                    var run = (head & 0x80) != 0;
                    var need = run ? bytesPer : count * bytesPer;
                    if (p + need > data.Length || o + count * bytesPer > raw.Length) throw r.Error("bad TGA RLE packet");
                    for (var i = 0; i < count; i++, o += bytesPer)
                        Buffer.BlockCopy(data, run ? p : p + i * bytesPer, raw, o, bytesPer);
                    p += need;
                }
            var topDown = (desc & 0x20) != 0;
            return ToRgba(raw, width, height, bytesPer, width * bytesPer, topDown);
        }

        public static RgbaImage ReadBmp(byte[] data, string name = ".bmp")
        {
            var r = new BinaryCursor(data, name);
            if (data.Length < 54 || data[0] != 'B' || data[1] != 'M') throw r.Error("not a BMP");
            var offset = BitConverter.ToInt32(data, 10);
            var width = BitConverter.ToInt32(data, 18);
            var rawHeight = BitConverter.ToInt32(data, 22);
            int bpp = BitConverter.ToUInt16(data, 28), compression = BitConverter.ToInt32(data, 30);
            var height = Math.Abs(rawHeight);
            if ((bpp != 24 && bpp != 32) || compression != 0) throw r.Error($"unsupported BMP ({bpp} bpp, compression {compression})");
            if (width <= 0 || height == 0 || width > 8192 || height > 8192) throw r.Error($"implausible BMP size {width}x{height}");
            var bytesPer = bpp / 8;
            var stride = (width * bytesPer + 3) & ~3;
            if (offset < 0 || (long)offset + (long)stride * height > data.Length) throw r.Error("truncated BMP pixels");
            var raw = new byte[stride * height];
            Buffer.BlockCopy(data, offset, raw, 0, raw.Length);
            return ToRgba(raw, width, height, bytesPer, stride, rawHeight < 0);
        }

        private static RgbaImage ToRgba(byte[] raw, int width, int height, int bytesPer, int stride, bool topDown)
        {
            var pixels = new byte[width * height * 4];
            for (var y = 0; y < height; y++)
            {
                var src = (topDown ? y : height - 1 - y) * stride;
                for (var x = 0; x < width; x++, src += bytesPer)
                {
                    var o = (y * width + x) * 4;
                    pixels[o] = raw[src + 2];
                    pixels[o + 1] = raw[src + 1];
                    pixels[o + 2] = raw[src];
                    pixels[o + 3] = bytesPer == 4 ? raw[src + 3] : (byte)0;
                }
            }
            return new RgbaImage(width, height, pixels, bytesPer == 4);
        }
    }
}
