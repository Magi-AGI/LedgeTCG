using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeCardStateTests
    {
        private static LedgeCardState MakeState() =>
            new LedgeCardState(
                id: new LedgeCardId(7),
                ownerIndex: 0,
                orientation: LedgeOrientation.FaceUpUpright,
                position: new LedgePosition(0, 4),
                stackIndex: 0);

        [Test]
        public void Constructor_preserves_all_axes()
        {
            var s = MakeState();
            Assert.AreEqual(new LedgeCardId(7), s.Id);
            Assert.AreEqual(LedgeOrientation.FaceUpUpright, s.Orientation);
            Assert.AreEqual(new LedgePosition(0, 4), s.Position);
            Assert.AreEqual(0, s.StackIndex);
        }

        [Test]
        public void Flip_toggles_face_without_touching_position_or_stack()
        {
            var s = MakeState();
            s.Flip();
            Assert.AreEqual(LedgeOrientation.FaceDownUpright, s.Orientation);
            Assert.AreEqual(new LedgePosition(0, 4), s.Position);
            Assert.AreEqual(0, s.StackIndex);
        }

        [Test]
        public void RotateClockwise_cycles_rotation_only()
        {
            var s = MakeState();
            s.RotateClockwise();
            Assert.AreEqual(LedgeOrientation.FaceUpSideRight, s.Orientation);
            Assert.AreEqual(new LedgePosition(0, 4), s.Position);
        }

        [Test]
        public void RotateCounterClockwise_is_inverse_of_clockwise()
        {
            var s = MakeState();
            s.RotateClockwise();
            s.RotateCounterClockwise();
            Assert.AreEqual(LedgeOrientation.FaceUpUpright, s.Orientation);
        }

        [Test]
        public void SetOrientation_overrides_orientation_directly()
        {
            var s = MakeState();
            s.SetOrientation(LedgeOrientation.FaceDownSideLeft);
            Assert.AreEqual(LedgeOrientation.FaceDownSideLeft, s.Orientation);
        }

        [Test]
        public void MoveTo_updates_position_and_stack_together()
        {
            var s = MakeState();
            var newPos = new LedgePosition(1, 11);
            s.MoveTo(newPos, stackIndex: 2);
            Assert.AreEqual(newPos, s.Position);
            Assert.AreEqual(2, s.StackIndex);
            Assert.AreEqual(LedgeOrientation.FaceUpUpright, s.Orientation);
        }

        [Test]
        public void SetStackIndex_updates_axis_three_only()
        {
            var s = MakeState();
            s.SetStackIndex(3);
            Assert.AreEqual(3, s.StackIndex);
            Assert.AreEqual(new LedgePosition(0, 4), s.Position);
            Assert.AreEqual(LedgeOrientation.FaceUpUpright, s.Orientation);
        }

        [Test]
        public void Axes_are_independent_across_arbitrary_mutation_sequence()
        {
            var s = MakeState();
            s.Flip();
            s.MoveTo(new LedgePosition(1, 9), 1);
            s.RotateClockwise();
            s.RotateClockwise();
            s.SetStackIndex(4);

            // Orientation after Flip + 2× RotateCW from FaceUpUpright:
            // FaceUpUpright → FaceDownUpright → FaceDownSideRight → FaceDownUpsideDown
            Assert.AreEqual(LedgeOrientation.FaceDownUpsideDown, s.Orientation);
            Assert.AreEqual(new LedgePosition(1, 9), s.Position);
            Assert.AreEqual(4, s.StackIndex);
        }
    }
}
