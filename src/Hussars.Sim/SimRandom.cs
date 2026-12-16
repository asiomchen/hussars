namespace Hussars.Sim
{
    /// <summary>
    /// Engine <c>RandomExt</c> (gameplay and map generation): a signed 64-bit state, <c>state = state * 64525 + 1013904223</c> mod 2^64,
    /// reduced by signed 64-bit remainder mod 2^32 and returned as float32 in [0,1] (or (-1,0] for a negative signed state).
    /// </summary>
    public sealed class SimRandom
    {
        private const int GameInitialState = 0xab2a51;
        private long _initialState;
        private long _state;

        /// <summary>The engine's default game RNG state (0xab2a51, high dword 0).</summary>
        public SimRandom()
        {
            SetRandomKey(GameInitialState);
        }

        /// <summary>Equivalent to <see cref="SetRandomKey"/>: the engine sign-extends the 32-bit key to 64 bits.</summary>
        public SimRandom(int key)
        {
            SetRandomKey(key);
        }

        /// <summary>A generator for our lobby resolutions (random nation, random terrain) keyed by the game seed. The seed is mixed first: the LCG's
        /// first draws for nearby keys differ by only 64525/2^32, so seeds 1, 2 and 3 would all pick the same nation. (The original resolves
        /// these from fresh random keys, not from the map seed.)</summary>
        public static SimRandom ForChoices(int seed, int salt = 0)
        {
            var h = unchecked((uint)seed * 0x9E3779B1u + (uint)salt);   // murmur3 fmix32
            h ^= h >> 16; h = unchecked(h * 0x85EBCA6Bu); h ^= h >> 13; h = unchecked(h * 0xC2B2AE35u); h ^= h >> 16;
            return new SimRandom((int)(h & 0x7FFFFFFFu));   // non-negative: a sign-extended key makes the LCG return negative draws
        }

        /// <summary>Engine <c>SetRandomKey(int)</c>: sign-extends the key and makes it the reset state.</summary>
        public void SetRandomKey(int key)
        {
            _initialState = key;
            _state = _initialState;
        }

        /// <summary>Engine <c>SetRandomExtKey64(key0, key1)</c>: key0 is the high dword, key1 the low dword.</summary>
        public void SetRandomExtKey64(int key0, int key1)
        {
            _initialState = unchecked((long)(((ulong)(uint)key0 << 32) | (uint)key1));
            _state = _initialState;
        }

        /// <summary>Engine <c>GetRandomExtKey64</c>: returns (high dword, low dword) of the current state.</summary>
        public (int Key0, int Key1) GetRandomExtKey64() =>
            (unchecked((int)(_state >> 32)), unchecked((int)_state));

        /// <summary>Engine <c>GetRandomKey</c>: the low 32 bits of the current state.</summary>
        public int GetRandomKey() => unchecked((int)_state);

        /// <summary>Back to the initial seed (the map generator's <c>SetRandomKey(randkey1)</c> / <c>SetRandomExtKey64</c> reset).</summary>
        public void Reset() => _state = _initialState;

        /// <summary>One <c>RandomExt</c> draw: the exact float32 result promoted to double.</summary>
        public double Next()
        {
            var p = unchecked((ulong)_state * 64525UL + 1013904223UL);
            _state = unchecked((long)p) % 4294967296L;
            return (float)((double)_state / 4294967296.0);
        }
    }
}
