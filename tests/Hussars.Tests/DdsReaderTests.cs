using System;
using System.IO;
using System.Text;
using Hussars.Formats;
using Xunit;

namespace Hussars.Tests
{
    public sealed class DdsReaderTests
    {
        private static byte[] Build(string fourCc, int w, int h, int mips, int dataBytes)
        {
            var b = new byte[128 + dataBytes];
            Encoding.ASCII.GetBytes("DDS ").CopyTo(b, 0);
            BitConverter.GetBytes(124).CopyTo(b, 4);
            BitConverter.GetBytes(h).CopyTo(b, 12);
            BitConverter.GetBytes(w).CopyTo(b, 16);
            BitConverter.GetBytes(mips).CopyTo(b, 28);
            BitConverter.GetBytes(4u).CopyTo(b, 80);
            Encoding.ASCII.GetBytes(fourCc).CopyTo(b, 84);
            return b;
        }

        [Fact]
        public void ReadsHeaderAndMipChain()
        {
            // 8x8 DXT5, mips 8, 4, 2, 1: 4 + 1 + 1 + 1 blocks of 16 bytes
            var t = DdsReader.Read(Build("DXT5", 8, 8, 4, 112));
            Assert.Equal((8, 8, 4, DdsFormat.Dxt5, 128, 112), (t.Width, t.Height, t.MipCount, t.Format, t.DataOffset, t.DataLength));
            Assert.Equal(2, DdsReader.Read(Build("DXT1", 8, 8, 4, 40)).MipCount); // only 2 mips present
        }

        [Fact]
        public void RejectsUnsupported()
        {
            Assert.Throws<InvalidDataException>(() => DdsReader.Read(Build("DX10", 8, 8, 1, 64)));
            Assert.Throws<InvalidDataException>(() => DdsReader.Read(Build("DXT5", 8, 8, 1, 10)));
        }

        private static void Dxt3Block(byte[] file, int at, ushort c0, ushort c1, uint indices, byte[] alphaBytes)
        {
            alphaBytes.CopyTo(file, at);
            BitConverter.GetBytes(c0).CopyTo(file, at + 8);
            BitConverter.GetBytes(c1).CopyTo(file, at + 10);
            BitConverter.GetBytes(indices).CopyTo(file, at + 12);
        }

        [Fact]
        public void DecodesDxt3BlockToRgba()
        {
            // Pixels 0..3 pick colours 0..3 of red -> blue; the rest pick colour 0. Alpha nibbles, low first: 0 F 8 1 / A ...
            var file = Build("DXT3", 4, 4, 1, 16);
            Dxt3Block(file, 128, 0xF800, 0x001F, 0b11_10_01_00, new byte[] { 0xF0, 0x18, 0x0A, 0, 0, 0, 0, 0 });
            var rgba = DdsReader.DecodeDxt3(DdsReader.Read(file));
            Assert.Equal(64, rgba.Length);
            Assert.Equal(new byte[] { 255, 0, 0, 0 }, rgba[0..4]);      // colour 0, alpha 0
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, rgba[4..8]);    // colour 1, alpha F
            Assert.Equal(new byte[] { 170, 0, 85, 136 }, rgba[8..12]);  // 2/3 red + 1/3 blue, alpha 8
            Assert.Equal(new byte[] { 85, 0, 170, 17 }, rgba[12..16]);  // 1/3 red + 2/3 blue, alpha 1
            Assert.Equal(new byte[] { 255, 0, 0, 170 }, rgba[16..20]);  // second row starts at pixel 4
        }

        [Fact]
        public void Dxt3KeepsFileRowOrderAndCoversMips()
        {
            // Mips 4x8 (two blocks: red above blue), 2x4 (green), 1x2 (white).
            var file = Build("DXT3", 4, 8, 3, 16 * 4);
            Dxt3Block(file, 128, 0xF800, 0xF800, 0, new byte[8]);
            Dxt3Block(file, 144, 0x001F, 0x001F, 0, new byte[8]);
            Dxt3Block(file, 160, 0x07E0, 0x07E0, 0, new byte[8]);
            Dxt3Block(file, 176, 0xFFFF, 0xFFFF, 0, new byte[8]);
            var rgba = DdsReader.DecodeDxt3(DdsReader.Read(file));
            Assert.Equal(4 * (32 + 8 + 2), rgba.Length);
            Assert.Equal(new byte[] { 255, 0, 0 }, rgba[0..3]);                 // file row 0 comes first
            Assert.Equal(new byte[] { 0, 0, 255 }, rgba[64..67]);               // row 4 = second block row
            Assert.Equal(new byte[] { 0, 255, 0 }, rgba[128..131]);             // mip 1
            Assert.Equal(new byte[] { 255, 255, 255 }, rgba[160..163]);         // mip 2
        }
    }
}
