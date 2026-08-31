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

        // ---- Down ladder and its vocabulary (CP003 Lake decision #2) ----
        //
        //   face-up upright     = standing up
        //   face-up sideways    = kneeling / step-down (90 degrees)
        //   face-up upside-down = confused
        //   face-down           = unconscious / sleeping
        //
        // Down is a ONE-WAY ladder that bottoms out at unconscious, which
        // is what makes it usable as a cost. It is not RotateClockwise:
        // that cycles all four rotations forever and never flips.
        //
        // Down is also NOT "Out". Out is a separate action that moves a
        // card backward on the 2D plane toward the back lines. Down only
        // ever touches orientation.

        public static bool IsStandingUp(this LedgeOrientation o) =>
            o == LedgeOrientation.FaceUpUpright;

        /// Either 90-degree face-up state. Lake's vocabulary treats
        /// "sideways" as a single rung, so both turn directions qualify.
        public static bool IsKneeling(this LedgeOrientation o) =>
            o == LedgeOrientation.FaceUpSideRight || o == LedgeOrientation.FaceUpSideLeft;

        public static bool IsConfused(this LedgeOrientation o) =>
            o == LedgeOrientation.FaceUpUpsideDown;

        public static bool IsUnconscious(this LedgeOrientation o) => o.IsFaceDown();

        /// False once the card is unconscious — the bottom of the ladder.
        public static bool CanDown(this LedgeOrientation o) => o.IsFaceUp();

        /// Steps one rung down the ladder. Throws when already
        /// unconscious; callers paying Down as a cost should gate on
        /// CanDown first so the rejection surfaces as an illegal action
        /// rather than a silent no-op.
        public static LedgeOrientation Down(this LedgeOrientation o)
        {
            switch (o)
            {
                case LedgeOrientation.FaceUpUpright:
                    return LedgeOrientation.FaceUpSideRight;
                // Both sideways states are one rung above confused.
                case LedgeOrientation.FaceUpSideRight:
                case LedgeOrientation.FaceUpSideLeft:
                    return LedgeOrientation.FaceUpUpsideDown;
                case LedgeOrientation.FaceUpUpsideDown:
                    return LedgeOrientation.FaceDownUpright;
                default:
                    throw new System.InvalidOperationException(
                        $"{o} is already unconscious and cannot be Downed further");
            }
        }

        /// True while there is a rung above this one. False at standing (the
        /// top) and false for every face-down state — see Up.
        public static bool CanUp(this LedgeOrientation o) =>
            o.IsFaceUp() && o != LedgeOrientation.FaceUpUpright;

        /// Steps one rung UP the ladder, the inverse of Down. Free movement
        /// during Execution spends this to undo a Down paid for Fight
        /// (CP007), which is what stops repeated attacks from ratcheting a
        /// card toward confused.
        ///
        /// Up deliberately stops at the face-up/face-down boundary: turning
        /// a card face-up is Reveal, a Mental MAJOR state change, and CP003
        /// decision #1 reserves majors for declared intent. A free move must
        /// not perform one. Waking an unconscious card therefore needs a
        /// Reveal action that does not exist yet.
        ///
        /// Both sideways states are one rung, so Up from confused returns
        /// the canonical kneel (FaceUpSideRight) — mirrored kneeling
        /// normalises rather than round-tripping exactly.
        public static LedgeOrientation Up(this LedgeOrientation o)
        {
            switch (o)
            {
                case LedgeOrientation.FaceUpSideRight:
                case LedgeOrientation.FaceUpSideLeft:
                    return LedgeOrientation.FaceUpUpright;
                case LedgeOrientation.FaceUpUpsideDown:
                    return LedgeOrientation.FaceUpSideRight;
                case LedgeOrientation.FaceUpUpright:
                    throw new System.InvalidOperationException(
                        $"{o} is already standing and cannot be Upped further");
                default:
                    throw new System.InvalidOperationException(
                        $"{o} is unconscious; waking it is a Reveal, not a free move");
            }
        }
    }
}
