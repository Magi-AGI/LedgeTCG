using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeOrientationRigTests
    {
        private const float Eps = 1e-4f;

        [Test]
        public void FaceUpUpright_is_identity()
        {
            var q = LedgeOrientationRig.GetLocalRotation(LedgeOrientation.FaceUpUpright);
            Assert.That(Quaternion.Angle(q, Quaternion.identity), Is.LessThan(Eps));
        }

        [Test]
        public void Four_rotation_steps_return_to_start()
        {
            var q = LedgeOrientationRig.GetLocalRotation(LedgeOrientation.FaceUpUpright);
            for (int i = 0; i < 4; i++)
            {
                q = Quaternion.AngleAxis(90f, Vector3.up) * q;
            }
            Assert.That(Quaternion.Angle(q, Quaternion.identity), Is.LessThan(Eps));
        }

        [Test]
        public void FaceDown_inverts_face_normal()
        {
            var up = LedgeOrientationRig.GetLocalRotation(LedgeOrientation.FaceUpUpright);
            var down = LedgeOrientationRig.GetLocalRotation(LedgeOrientation.FaceDownUpright);
            var upNormal = up * Vector3.up;
            var downNormal = down * Vector3.up;
            Assert.AreEqual(1f, upNormal.y, Eps);
            Assert.AreEqual(-1f, downNormal.y, Eps);
        }

        [Test]
        public void FaceDown_preserves_top_edge_direction()
        {
            var up = LedgeOrientationRig.GetLocalRotation(LedgeOrientation.FaceUpUpright);
            var down = LedgeOrientationRig.GetLocalRotation(LedgeOrientation.FaceDownUpright);
            var upTop = up * Vector3.forward;
            var downTop = down * Vector3.forward;
            Assert.AreEqual(upTop.z, downTop.z, Eps);
        }

        [Test]
        public void IsFaceUp_matches_enum_bit()
        {
            Assert.IsTrue(LedgeOrientationRig.IsFaceUp(LedgeOrientation.FaceUpUpright));
            Assert.IsTrue(LedgeOrientationRig.IsFaceUp(LedgeOrientation.FaceUpSideLeft));
            Assert.IsFalse(LedgeOrientationRig.IsFaceUp(LedgeOrientation.FaceDownUpright));
            Assert.IsFalse(LedgeOrientationRig.IsFaceUp(LedgeOrientation.FaceDownUpsideDown));
        }

        [Test]
        public void SideRight_rotates_top_edge_90_degrees()
        {
            var q = LedgeOrientationRig.GetLocalRotation(LedgeOrientation.FaceUpSideRight);
            var top = q * Vector3.forward;
            Assert.That(top.magnitude, Is.EqualTo(1f).Within(Eps));
            Assert.That(Mathf.Abs(top.z), Is.LessThan(Eps));
            Assert.That(Mathf.Abs(top.x), Is.EqualTo(1f).Within(Eps));
        }
    }
}
