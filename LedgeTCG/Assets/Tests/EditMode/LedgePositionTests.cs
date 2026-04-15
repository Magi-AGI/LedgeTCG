using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgePositionTests
    {
        [Test]
        public void Equality_matches_zone_and_space()
        {
            var a = new LedgePosition(0, 5);
            var b = new LedgePosition(0, 5);
            var c = new LedgePosition(1, 5);
            var d = new LedgePosition(0, 6);

            Assert.IsTrue(a == b);
            Assert.AreEqual(a, b);
            Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
            Assert.IsFalse(a == c);
            Assert.IsFalse(a == d);
            Assert.IsTrue(a != c);
        }

        [Test]
        public void Fields_are_preserved()
        {
            var p = new LedgePosition(2, 17);
            Assert.AreEqual(2, p.ZoneId);
            Assert.AreEqual(17, p.SpaceId);
        }
    }
}
