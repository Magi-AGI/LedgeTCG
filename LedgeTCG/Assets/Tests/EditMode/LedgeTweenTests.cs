using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeTweenTests
    {
        [Test]
        public void Normalized_null_onUpdate_throws()
        {
            Assert.Throws<ArgumentNullException>(
                () => LedgeTween.Normalized(0.1f, null).MoveNext());
        }

        [Test]
        public void Normalized_zero_duration_emits_single_final_value()
        {
            var samples = new List<float>();
            var it = LedgeTween.Normalized(0f, samples.Add);
            Assert.IsFalse(it.MoveNext(), "Expected immediate yield break at zero duration");
            Assert.AreEqual(1, samples.Count);
            Assert.AreEqual(1f, samples[0]);
        }

        [Test]
        public void Normalized_negative_duration_emits_single_final_value()
        {
            var samples = new List<float>();
            var it = LedgeTween.Normalized(-1f, samples.Add);
            Assert.IsFalse(it.MoveNext());
            Assert.AreEqual(1, samples.Count);
            Assert.AreEqual(1f, samples[0]);
        }
    }
}
