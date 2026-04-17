using UnityEngine;

namespace Magi.LedgeTCG
{
    /// Maps LedgeOrientation to a local-space rotation for a tabletop card
    /// that lies face-up on the XZ plane with its face pointing +Y.
    /// Rotation steps spin around world Y (tabletop normal) in 90° increments;
    /// face-down flips 180° around world Z (card's long axis when upright),
    /// preserving the "top edge" direction across a flip.
    public static class LedgeOrientationRig
    {
        public static Quaternion GetLocalRotation(LedgeOrientation orientation)
        {
            int value = (int)orientation;
            int rot = value & 0b011;
            bool faceDown = (value & 0b100) != 0;
            var rotY = Quaternion.AngleAxis(90f * rot, Vector3.up);
            var flipZ = faceDown ? Quaternion.AngleAxis(180f, Vector3.forward) : Quaternion.identity;
            return rotY * flipZ;
        }

        public static bool IsFaceUp(LedgeOrientation orientation) =>
            ((int)orientation & 0b100) == 0;
    }
}
