namespace Hussars.Sim
{
    /// <summary>Deterministic random numbers in [0,1). The game's own generator (RandomExt) is engine code, so we use SplitMix64.</summary>
    public sealed class SimRandom
    {
        private readonly ulong _key;
        private ulong _state;

        public SimRandom(int key)
        {
            // hash the key: with plain key * gamma, seed s+1 would play the same numbers as seed s, one draw later
            var z = (ulong)(uint)key * 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            _key = z ^ (z >> 31);
            Reset();
        }

        /// <summary>Back to the first number of this key (the map generator's SetRandomKey(randkey1)).</summary>
        public void Reset() => _state = _key;

        public double Next()
        {
            var z = _state += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return ((z ^ (z >> 31)) >> 11) * (1.0 / (1UL << 53));
        }
    }
}
