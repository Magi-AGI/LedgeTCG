using System;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// CP003 Lake decision #4: counterValue = 10^encounterScale. At
    /// encounter scale 3 a single Light/Dark counter is worth 1000, so a
    /// printed 1K threshold is satisfied by one counter. This is the
    /// bounded stub for the deferred scale model — enough to make
    /// K-range starter-deck thresholds reachable, and nothing more.
    public class LedgeEncounterScaleTests
    {
        [Test]
        public void Scale_zero_gives_counter_value_one()
        {
            Assert.AreEqual(1L, LedgeEncounterScale.CounterValue(0));
        }

        [Test]
        public void Scale_three_gives_counter_value_one_thousand()
        {
            Assert.AreEqual(1000L, LedgeEncounterScale.CounterValue(3));
        }

        [Test]
        public void Counter_value_is_ten_to_the_scale()
        {
            Assert.AreEqual(10L, LedgeEncounterScale.CounterValue(1));
            Assert.AreEqual(100L, LedgeEncounterScale.CounterValue(2));
            Assert.AreEqual(1_000_000L, LedgeEncounterScale.CounterValue(6));
            Assert.AreEqual(1_000_000_000L, LedgeEncounterScale.CounterValue(9));
        }

        [Test]
        public void Negative_scale_is_rejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => LedgeEncounterScale.CounterValue(-1));
        }

        [Test]
        public void Scale_beyond_long_range_is_rejected()
        {
            // 10^19 overflows long (max ~9.22e18); 10^18 is the ceiling.
            Assert.AreEqual(1_000_000_000_000_000_000L, LedgeEncounterScale.CounterValue(18));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => LedgeEncounterScale.CounterValue(19));
        }

        [Test]
        public void Magnitude_multiplies_counter_count_by_counter_value()
        {
            Assert.AreEqual(3000L, LedgeEncounterScale.Magnitude(counterCount: 3, encounterScale: 3));
            Assert.AreEqual(0L, LedgeEncounterScale.Magnitude(0, 3));
            Assert.AreEqual(2L, LedgeEncounterScale.Magnitude(2, 0));
        }

        [Test]
        public void GameState_defaults_to_scale_zero_so_existing_behaviour_is_unchanged()
        {
            var s = new LedgeGameState();
            Assert.AreEqual(0, s.EncounterScale);
        }

        [Test]
        public void GameState_encounter_scale_is_settable_and_rejects_negatives()
        {
            var s = new LedgeGameState();
            s.SetEncounterScale(3);
            Assert.AreEqual(3, s.EncounterScale);
            Assert.Throws<ArgumentOutOfRangeException>(() => s.SetEncounterScale(-1));
        }
    }
}
