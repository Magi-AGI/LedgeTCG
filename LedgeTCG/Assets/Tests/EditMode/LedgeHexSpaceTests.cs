using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeHexSpaceTests
    {
        [Test]
        public void New_space_starts_empty()
        {
            var space = new LedgeHexSpace(id: 0, column: 0, row: 0);
            Assert.IsFalse(space.IsOccupied);
            Assert.IsTrue(space.Cards.IsEmpty);
            // v10: a hex holds no energy of its own — cards carry it.
        }

        [Test]
        public void IsOccupied_tracks_card_stack()
        {
            var space = new LedgeHexSpace(0, 0, 0);
            space.Cards.PlaceOnTop(new LedgeCardId(1));
            Assert.IsTrue(space.IsOccupied);
            space.Cards.Remove(new LedgeCardId(1));
            Assert.IsFalse(space.IsOccupied);
        }

        [Test]
        public void Coordinates_and_id_persist()
        {
            var space = new LedgeHexSpace(id: 42, column: 3, row: 5);
            Assert.AreEqual(42, space.Id);
            Assert.AreEqual(3, space.Column);
            Assert.AreEqual(5, space.Row);
        }
    }
}
