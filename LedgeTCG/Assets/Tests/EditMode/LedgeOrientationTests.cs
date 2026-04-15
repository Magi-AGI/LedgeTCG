using System;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeOrientationTests
    {
        [Test]
        public void Enum_has_exactly_eight_values()
        {
            Assert.AreEqual(8, Enum.GetValues(typeof(LedgeOrientation)).Length);
        }

        [Test]
        public void FaceUp_values_report_face_up()
        {
            Assert.IsTrue(LedgeOrientation.FaceUpUpright.IsFaceUp());
            Assert.IsTrue(LedgeOrientation.FaceUpSideRight.IsFaceUp());
            Assert.IsTrue(LedgeOrientation.FaceUpUpsideDown.IsFaceUp());
            Assert.IsTrue(LedgeOrientation.FaceUpSideLeft.IsFaceUp());
        }

        [Test]
        public void FaceDown_values_report_face_down()
        {
            Assert.IsTrue(LedgeOrientation.FaceDownUpright.IsFaceDown());
            Assert.IsTrue(LedgeOrientation.FaceDownSideRight.IsFaceDown());
            Assert.IsTrue(LedgeOrientation.FaceDownUpsideDown.IsFaceDown());
            Assert.IsTrue(LedgeOrientation.FaceDownSideLeft.IsFaceDown());
        }

        [Test]
        public void IsFaceUp_and_IsFaceDown_are_complementary()
        {
            foreach (LedgeOrientation o in Enum.GetValues(typeof(LedgeOrientation)))
                Assert.AreNotEqual(o.IsFaceUp(), o.IsFaceDown());
        }

        [Test]
        public void Flip_toggles_face_and_preserves_rotation()
        {
            Assert.AreEqual(LedgeOrientation.FaceDownUpright, LedgeOrientation.FaceUpUpright.Flip());
            Assert.AreEqual(LedgeOrientation.FaceDownSideRight, LedgeOrientation.FaceUpSideRight.Flip());
            Assert.AreEqual(LedgeOrientation.FaceUpUpsideDown, LedgeOrientation.FaceDownUpsideDown.Flip());
            Assert.AreEqual(LedgeOrientation.FaceUpSideLeft, LedgeOrientation.FaceDownSideLeft.Flip());
        }

        [Test]
        public void Flip_is_its_own_inverse()
        {
            foreach (LedgeOrientation o in Enum.GetValues(typeof(LedgeOrientation)))
                Assert.AreEqual(o, o.Flip().Flip());
        }

        [Test]
        public void RotateClockwise_follows_upright_sideright_upsidedown_sideleft_cycle()
        {
            Assert.AreEqual(LedgeOrientation.FaceUpSideRight, LedgeOrientation.FaceUpUpright.RotateClockwise());
            Assert.AreEqual(LedgeOrientation.FaceUpUpsideDown, LedgeOrientation.FaceUpSideRight.RotateClockwise());
            Assert.AreEqual(LedgeOrientation.FaceUpSideLeft, LedgeOrientation.FaceUpUpsideDown.RotateClockwise());
            Assert.AreEqual(LedgeOrientation.FaceUpUpright, LedgeOrientation.FaceUpSideLeft.RotateClockwise());
        }

        [Test]
        public void RotateClockwise_preserves_face_state()
        {
            Assert.AreEqual(LedgeOrientation.FaceDownSideRight, LedgeOrientation.FaceDownUpright.RotateClockwise());
            Assert.AreEqual(LedgeOrientation.FaceDownUpright, LedgeOrientation.FaceDownSideLeft.RotateClockwise());
        }

        [Test]
        public void RotateClockwise_four_times_returns_to_original()
        {
            foreach (LedgeOrientation o in Enum.GetValues(typeof(LedgeOrientation)))
                Assert.AreEqual(o, o.RotateClockwise().RotateClockwise().RotateClockwise().RotateClockwise());
        }

        [Test]
        public void RotateClockwise_and_RotateCounterClockwise_are_inverses()
        {
            foreach (LedgeOrientation o in Enum.GetValues(typeof(LedgeOrientation)))
            {
                Assert.AreEqual(o, o.RotateClockwise().RotateCounterClockwise());
                Assert.AreEqual(o, o.RotateCounterClockwise().RotateClockwise());
            }
        }

        [Test]
        public void Flip_and_Rotate_commute()
        {
            foreach (LedgeOrientation o in Enum.GetValues(typeof(LedgeOrientation)))
                Assert.AreEqual(o.Flip().RotateClockwise(), o.RotateClockwise().Flip());
        }
    }
}
