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
    }
}
