namespace Hussars.Sim
{
    /// <summary>
    /// Delphi <c>System.Random</c> (the scripts' builtin <c>random</c>): uint32 LCG <c>seed = seed * 0x08088405 + 1</c>.
    /// </summary>
    public sealed class DelphiRandom
    {
        private const uint Multiplier = 0x08088405u;
        private const double Inv2Pow32 = 1.0 / 4294967296.0;

        public DelphiRandom(uint seed = 0)
        {
            RandSeed = seed;
        }

        public uint RandSeed { get; set; }

        private uint Advance() => RandSeed = unchecked(RandSeed * Multiplier + 1u);

        /// <summary>Delphi <c>Random: Float</c> before the engine's float32 truncation: new seed * 2^-32.</summary>
        public double NextDouble() => Advance() * Inv2Pow32;

        /// <summary>The engine's <c>Random: Float</c>: <c>(float)NextDouble()</c>.</summary>
        public float NextFloat() => (float)NextDouble();

        /// <summary>Delphi <c>Random(Range: Integer): Integer</c>: high 32 bits of <c>(ulong)(uint)range * newSeed</c>, 0..range-1.</summary>
        public int Next(int range)
        {
            var seed = Advance();
            return (int)(((ulong)(uint)range * seed) >> 32);
        }

        /// <summary>Engine <c>GenerateMapRandKey</c>: one <c>Random(0x7fffffff)</c> draw into key1, key0 = 0.</summary>
        public (int Key0, int Key1) GenerateMapRandKey() => (0, Next(0x7fffffff));
    }
}
