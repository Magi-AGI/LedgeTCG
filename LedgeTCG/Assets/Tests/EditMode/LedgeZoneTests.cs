using System;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeZoneTests
    {
        [Test]
        public void Constructor_builds_grid_of_requested_size()
        {
            var z = new LedgeZone(index: 0, ownerIndex: 0, width: 4, height: 3);
            Assert.AreEqual(0, z.Index);
            Assert.AreEqual(0, z.OwnerIndex);
            Assert.AreEqual(4, z.Grid.Width);
            Assert.AreEqual(3, z.Grid.Height);
            Assert.AreEqual(12, z.Grid.SpaceCount);
        }

        [Test]
        public void Negative_indices_throw()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new LedgeZone(-1, 0, 3, 3));
            Assert.Throws<ArgumentOutOfRangeException>(() => new LedgeZone(0, -1, 3, 3));
        }

        [Test]
        public void Invalid_grid_dimensions_throw()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new LedgeZone(0, 0, 0, 3));
            Assert.Throws<ArgumentOutOfRangeException>(() => new LedgeZone(0, 0, 3, 0));
        }
    }
}
