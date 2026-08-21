using System;

namespace Magi.LedgeTCG
{
    /// Encounter scale (CP003 Lake decision #4): one energy counter is
    /// worth 10^encounterScale. Starter Deck 1 is authored at Scale 3
    /// (K-range), so a counter there carries 1000 and a printed 1K
    /// threshold falls to a single counter.
    ///
    /// Deliberately narrow. This is the bounded stub for the scale model
    /// the Implementation Plan defers: it converts counter COUNTS into
    /// printed-value MAGNITUDES at comparison time and does nothing
    /// else. Fractional runtime magnitudes, K/M/B parsing (that lives in
    /// WikiCardHtmlBaker) and global encounter progression are all still
    /// open — see the durable-model question in the CP003 checkpoint.
    public static class LedgeEncounterScale
    {
        /// Largest scale expressible as a long: 10^18 fits, 10^19 does not
        /// (long.MaxValue is ~9.22e18).
        public const int MaxScale = 18;

        /// Value of a single energy counter at the given encounter scale.
        public static long CounterValue(int encounterScale)
        {
            if (encounterScale < 0)
                throw new ArgumentOutOfRangeException(
                    nameof(encounterScale), encounterScale, "Encounter scale cannot be negative");
            if (encounterScale > MaxScale)
                throw new ArgumentOutOfRangeException(
                    nameof(encounterScale), encounterScale,
                    $"Encounter scale above {MaxScale} overflows long");

            long value = 1;
            for (int i = 0; i < encounterScale; i++) value *= 10;
            return value;
        }

        /// Printed-value magnitude carried by counterCount counters at the
        /// given scale. Saturates at long.MaxValue rather than throwing:
        /// an absurd counter pile should read as "definitely over any
        /// threshold", not crash a match mid-resolution.
        public static long Magnitude(int counterCount, int encounterScale)
        {
            if (counterCount < 0)
                throw new ArgumentOutOfRangeException(
                    nameof(counterCount), counterCount, "Counter count cannot be negative");
            if (counterCount == 0) return 0;

            long counterValue = CounterValue(encounterScale);
            if (counterValue > long.MaxValue / counterCount) return long.MaxValue;
            return counterValue * counterCount;
        }
    }
}
