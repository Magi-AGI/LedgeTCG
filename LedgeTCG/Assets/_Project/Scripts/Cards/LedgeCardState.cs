namespace Magi.LedgeTCG
{
    /// Composite per-card runtime state for cards on the grid.
    /// Axis 1: orientation (face × rotation).
    /// Axis 2: position (zone + hex space).
    /// Axis 3: stack index within the containing space's LedgeCardStack.
    ///
    /// Axes 2 and 3 are coupled to the board topology: mutation must go
    /// through LedgeGameState (PlaceCard/MoveCard/RemoveCard) to keep the
    /// per-space LedgeCardStack, the dictionary registry, and StackIndex
    /// coherent. Axis 1 is pure per-card and may be mutated directly.
    ///
    /// OwnerIndex identifies the player who owns this card — destruction
    /// routes to that player's Discard regardless of whose zone the card
    /// is standing on. Light/Dark carry the card's threshold stats (see
    /// wiki damage model): Light is the destruction threshold breached by
    /// space.DarkCount; Dark is the create/restore threshold (V1 unused).
    public sealed class LedgeCardState
    {
        public LedgeCardId Id { get; }
        public int OwnerIndex { get; }
        public LedgeOrientation Orientation { get; private set; }
        public LedgePosition Position { get; private set; }
        public int StackIndex { get; private set; }
        public long Light { get; }
        public long Dark { get; }

        /// True once this card has spent its single free movement for the
        /// current turn (CP007r). Reset for every card by
        /// LedgeGameState.AdvanceTurn.
        ///
        /// Only voluntary MoveCard actions set this. Fight pays its own Down
        /// as a COST and deliberately leaves the allowance alone — otherwise
        /// a card could never recover after attacking.
        public bool HasUsedFreeMove { get; private set; }

        public LedgeCardState(
            LedgeCardId id,
            int ownerIndex,
            LedgeOrientation orientation,
            LedgePosition position,
            int stackIndex,
            long light = 0,
            long dark = 0)
        {
            if (ownerIndex < 0)
                throw new System.ArgumentOutOfRangeException(nameof(ownerIndex));
            if (light < 0)
                throw new System.ArgumentOutOfRangeException(nameof(light));
            if (dark < 0)
                throw new System.ArgumentOutOfRangeException(nameof(dark));
            Id = id;
            OwnerIndex = ownerIndex;
            Orientation = orientation;
            Position = position;
            StackIndex = stackIndex;
            Light = light;
            Dark = dark;
        }

        public void SetOrientation(LedgeOrientation orientation) => Orientation = orientation;
        public void Flip() => Orientation = Orientation.Flip();

        /// Steps this card one rung down the Down ladder (standing →
        /// kneeling → confused → unconscious). Orientation-only: never
        /// touches Position or StackIndex, because Down is not Out.
        /// Throws when the card is already unconscious.
        public void Down() => Orientation = Orientation.Down();

        /// Steps this card one rung up the ladder (confused → kneeling →
        /// standing). Orientation-only, like Down. Throws at standing, and
        /// throws for face-down cards because waking them is a Reveal.
        public void Up() => Orientation = Orientation.Up();

        public void RotateClockwise() => Orientation = Orientation.RotateClockwise();
        public void RotateCounterClockwise() => Orientation = Orientation.RotateCounterClockwise();

        /// Marks the single free movement as spent for this turn. Called by
        /// the rules engine only after a movement has actually been applied,
        /// so a rejected move never costs the allowance.
        internal void SpendFreeMove() => HasUsedFreeMove = true;

        /// Refreshes the allowance. Driven by LedgeGameState.AdvanceTurn
        /// rather than a player-visible step — there is no Ready step.
        internal void ResetFreeMove() => HasUsedFreeMove = false;

        internal void MoveTo(LedgePosition position, int stackIndex)
        {
            Position = position;
            StackIndex = stackIndex;
        }

        internal void SetStackIndex(int stackIndex) => StackIndex = stackIndex;
    }
}
