using System;
using System.IO;
using System.Text;

namespace Hussars.Formats
{
    /// <summary>Bounds-checked little-endian reader; every failure is an <see cref="InvalidDataException"/> naming the file.</summary>
    internal sealed class BinaryCursor
    {
        private readonly byte[] _b;
        private readonly string _name;

        public BinaryCursor(byte[] b, string name) { _b = b; _name = name; }

        public int Position { get; set; }
        public int Length => _b.Length;
        public int Remaining => _b.Length - Position;

        public InvalidDataException Error(string message) => new InvalidDataException($"{_name}: {message}");

        private void Need(long bytes)
        {
            if (bytes > Remaining) throw Error($"truncated at offset {Position} (need {bytes} bytes)");
        }

        public uint U32()
        {
            Need(4);
            var v = BitConverter.ToUInt32(_b, Position);
            Position += 4;
            return v;
        }

        public int I32() => unchecked((int)U32());

        public float F32()
        {
            Need(4);
            var v = BitConverter.ToSingle(_b, Position);
            Position += 4;
            return v;
        }

        /// <summary>Fixed-size, NUL-padded Latin-1 string.</summary>
        public string FixedString(int size)
        {
            Need(size);
            var n = Array.IndexOf(_b, (byte)0, Position, size);
            var s = Encoding.ASCII.GetString(_b, Position, (n < 0 ? Position + size : n) - Position);
            Position += size;
            return s;
        }

        /// <summary>A count that must fit in the rest of the file (guards against huge allocations on bad input).</summary>
        public int Count()
        {
            var v = U32();
            if (v > Remaining) throw Error($"count {v} at offset {Position - 4} exceeds the file");
            return (int)v;
        }

        public int[] Indices(int count, int limit)
        {
            Need(count * 4L);
            var a = new int[count];
            for (var i = 0; i < count; i++)
            {
                var v = U32();
                if (v >= limit) throw Error($"index {v} out of range (limit {limit})");
                a[i] = (int)v;
            }
            return a;
        }
    }
}
