namespace Magi.LedgeTCG
{
    public enum LedgeOrientation : byte
    {
        FaceUpUpright      = 0,
        FaceUpSideRight    = 1,
        FaceUpUpsideDown   = 2,
        FaceUpSideLeft     = 3,
        FaceDownUpright    = 4,
        FaceDownSideRight  = 5,
        FaceDownUpsideDown = 6,
        FaceDownSideLeft   = 7,
    }

    public static class LedgeOrientationExtensions
    {
        private const byte FaceBit = 0b100;
        private const byte RotationMask = 0b011;

        public static bool IsFaceUp(this LedgeOrientation o) => ((byte)o & FaceBit) == 0;
        public static bool IsFaceDown(this LedgeOrientation o) => ((byte)o & FaceBit) != 0;

        public static LedgeOrientation Flip(this LedgeOrientation o) =>
            (LedgeOrientation)((byte)o ^ FaceBit);

        public static LedgeOrientation RotateClockwise(this LedgeOrientation o) =>
            (LedgeOrientation)(((byte)o & FaceBit) | ((((byte)o & RotationMask) + 1) & RotationMask));

        public static LedgeOrientation RotateCounterClockwise(this LedgeOrientation o) =>
            (LedgeOrientation)(((byte)o & FaceBit) | ((((byte)o & RotationMask) + 3) & RotationMask));
    }
}
