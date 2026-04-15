using System;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgePlayerTests
    {
        [Test]
        public void Constructor_preserves_index_and_name()
        {
            var p = new LedgePlayer(0, "Alice");
            Assert.AreEqual(0, p.Index);
            Assert.AreEqual("Alice", p.DisplayName);
        }

        [Test]
        public void Collections_start_empty()
        {
            var p = new LedgePlayer(1, "Bob");
            Assert.IsEmpty(p.Deck);
            Assert.IsEmpty(p.Hand);
            Assert.IsEmpty(p.Discard);
        }

        [Test]
        public void Blank_name_throws()
        {
            Assert.Throws<ArgumentException>(() => new LedgePlayer(0, ""));
            Assert.Throws<ArgumentException>(() => new LedgePlayer(0, "   "));
            Assert.Throws<ArgumentException>(() => new LedgePlayer(0, null));
        }

        [Test]
        public void Collections_are_independently_mutable()
        {
            var p = new LedgePlayer(0, "Alice");
            p.Deck.Add(new LedgeCardId(1));
            p.Hand.Add(new LedgeCardId(2));
            Assert.AreEqual(1, p.Deck.Count);
            Assert.AreEqual(1, p.Hand.Count);
            Assert.IsEmpty(p.Discard);
        }
    }
}
