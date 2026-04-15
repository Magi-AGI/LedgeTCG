namespace Magi.LedgeTCG
{
    /// Composite per-card runtime state for cards on the grid.
    /// Axis 1: orientation (face × rotation).
    /// Axis 2: position (zone + hex space).
    /// Axis 3: stack index within the containing space's LedgeCardStack.
    ///
    /// Axes are independent — mutating one does not affect the others.
    /// StackIndex is denormalized from the space's LedgeCardStack for O(1)
    /// access; the rules engine keeps them consistent.
    public sealed class LedgeCardState
    {
        public LedgeCardId Id { get; }
        public LedgeOrientation Orientation { get; private set; }
        public LedgePosition Position { get; private set; }
        public int StackIndex { get; private set; }

        public LedgeCardState(
            LedgeCardId id,
            LedgeOrientation orientation,
            LedgePosition position,
            int stackIndex)
        {
            Id = id;
            Orientation = orientation;
            Position = position;
            StackIndex = stackIndex;
        }

        public void SetOrientation(LedgeOrientation orientation) => Orientation = orientation;
        public void Flip() => Orientation = Orientation.Flip();
        public void RotateClockwise() => Orientation = Orientation.RotateClockwise();
        public void RotateCounterClockwise() => Orientation = Orientation.RotateCounterClockwise();

        public void MoveTo(LedgePosition position, int stackIndex)
        {
            Position = position;
            StackIndex = stackIndex;
        }

        public void SetStackIndex(int stackIndex) => StackIndex = stackIndex;
    }
}
