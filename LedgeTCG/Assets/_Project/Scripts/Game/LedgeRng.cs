using System;
using System.Collections.Generic;

namespace Magi.LedgeTCG
{
    /// Deterministic 64-bit Xorshift PRNG. Lives on LedgeGameState so every
    /// chance-based operation (shuffling, future random effects) reads from
    /// a single seeded stream — identical seeds yield identical game trajectories.
    /// Not thread-safe; not cryptographic.
    [Serializable]
    public sealed class LedgeRng
    {
        private ulong state;

        public LedgeRng(ulong seed) => SetSeed(seed);

        public ulong Seed { get; private set; }

        /// Resets the generator to the given seed. A zero seed is remapped to
        /// a non-zero value because Xorshift never escapes state=0.
        public void SetSeed(ulong seed)
        {
            Seed = seed;
            state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
        }

        public ulong NextUInt64()
        {
            var x = state;
            x ^= x << 13;
            x ^= x >> 7;
            x ^= x << 17;
            state = x;
            return x;
        }

        /// Uniform integer in [0, exclusiveMax). Throws if exclusiveMax <= 0.
        public int NextInt(int exclusiveMax)
        {
            if (exclusiveMax <= 0)
                throw new ArgumentOutOfRangeException(nameof(exclusiveMax), "must be > 0");
            return (int)(NextUInt64() % (ulong)exclusiveMax);
        }

        /// In-place Fisher-Yates shuffle. Deterministic given the RNG's state.
        public void Shuffle<T>(IList<T> list)
        {
            if (list == null) throw new ArgumentNullException(nameof(list));
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = NextInt(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }
}
