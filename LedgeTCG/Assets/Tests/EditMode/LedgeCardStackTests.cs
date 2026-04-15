using System;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeCardStackTests
    {
        private static LedgeCardId C(int v) => new LedgeCardId(v);

        [Test]
        public void New_stack_is_empty()
        {
            var s = new LedgeCardStack();
            Assert.IsTrue(s.IsEmpty);
            Assert.AreEqual(0, s.Count);
        }

        [Test]
        public void PlaceOnTop_appends_to_end()
        {
            var s = new LedgeCardStack();
            s.PlaceOnTop(C(1));
            s.PlaceOnTop(C(2));
            Assert.AreEqual(C(1), s.Bottom);
            Assert.AreEqual(C(2), s.Top);
            Assert.AreEqual(2, s.Count);
        }

        [Test]
        public void PlaceOnBottom_prepends_to_start()
        {
            var s = new LedgeCardStack();
            s.PlaceOnTop(C(1));
            s.PlaceOnBottom(C(2));
            Assert.AreEqual(C(2), s.Bottom);
            Assert.AreEqual(C(1), s.Top);
        }

        [Test]
        public void Duplicate_placement_throws()
        {
            var s = new LedgeCardStack();
            s.PlaceOnTop(C(1));
            Assert.Throws<InvalidOperationException>(() => s.PlaceOnTop(C(1)));
            Assert.Throws<InvalidOperationException>(() => s.PlaceOnBottom(C(1)));
            Assert.Throws<InvalidOperationException>(() => s.InsertAt(0, C(1)));
        }

        [Test]
        public void Remove_returns_true_when_present_false_when_absent()
        {
            var s = new LedgeCardStack();
            s.PlaceOnTop(C(1));
            Assert.IsTrue(s.Remove(C(1)));
            Assert.IsFalse(s.Remove(C(1)));
            Assert.IsTrue(s.IsEmpty);
        }

        [Test]
        public void IsOver_and_IsUnder_reflect_stack_order()
        {
            var s = new LedgeCardStack();
            s.PlaceOnTop(C(1));
            s.PlaceOnTop(C(2));
            s.PlaceOnTop(C(3));
            Assert.IsTrue(s.IsOver(C(3), C(1)));
            Assert.IsTrue(s.IsUnder(C(1), C(3)));
            Assert.IsFalse(s.IsOver(C(1), C(3)));
        }

        [Test]
        public void IsOver_throws_when_card_not_in_stack()
        {
            var s = new LedgeCardStack();
            s.PlaceOnTop(C(1));
            Assert.Throws<InvalidOperationException>(() => s.IsOver(C(1), C(99)));
        }

        [Test]
        public void InsertAt_places_at_index()
        {
            var s = new LedgeCardStack();
            s.PlaceOnTop(C(1));
            s.PlaceOnTop(C(3));
            s.InsertAt(1, C(2));
            Assert.AreEqual(C(1), s[0]);
            Assert.AreEqual(C(2), s[1]);
            Assert.AreEqual(C(3), s[2]);
        }
    }
}
