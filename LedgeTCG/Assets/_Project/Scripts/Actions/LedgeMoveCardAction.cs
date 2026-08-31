using System;

namespace Magi.LedgeTCG
{
    /// The eight basic movement directions (CP007 Lake decision). Movement
    /// is the most basic Execution action and is free — the analogue of
    /// MTG's untap step, or of a unit moving and then attacking.
    ///
    /// Three axes are represented, matching the wheel's positional grammar:
    ///   In / Out       — social, planar depth toward or away from the back lines
    ///   Left / Right   — planar breadth across the grid
    ///   Up / Down      — the orientation ladder
    ///   Over / Under   — physical, stack position within a space
    ///
    /// Only Up and Down are implemented in this slice. The rest are named so
    /// the vocabulary is complete and callers can be written against it, but
    /// LedgeRules throws NotSupportedException rather than silently doing
    /// nothing — an unimplemented move must not look like a legal one.
    public enum LedgeMoveDirection
    {
        In = 0,
        Out = 1,
        Left = 2,
        Right = 3,
        Up = 4,
        Down = 5,
        Over = 6,
        Under = 7,
    }

    /// A free movement action taken during Execution. Costs no energy budget
    /// and no Down, but each card gets exactly ONE free movement per turn
    /// (CP007r).
    ///
    /// That bound is what makes Fight's Down price renewable without making
    /// it unlimited: a card that knelt to Fight can spend its movement to
    /// stand back up and Fight again, but cannot stand up a second time in
    /// the same turn — so Fight → Up → Fight → Up terminates rather than
    /// looping. The allowance refreshes when turns advance, giving the
    /// standing/kneeling oscillation across turns that was the intent.
    ///
    /// Fight does NOT consume the allowance; its Down is a Fight cost. A
    /// voluntary Down here DOES consume it, so choosing to kneel forfeits
    /// the recovery for that turn.
    ///
    /// Card-based like Fight: the acting player names one of their own cards
    /// on the grid and a direction.
    ///
    /// V1 scope: any card on the grid may move, subject to that one-per-turn
    /// allowance. The behaviour-tree traversal order that will eventually
    /// govern Execution is still deferred — as is the fact that moving a card
    /// re-parents that traversal, which is part of why the allowance matters.
    [Serializable]
    public sealed class LedgeMoveCardAction : LedgeAction
    {
        public LedgeCardId CardId { get; }
        public LedgeMoveDirection Direction { get; }

        public LedgeMoveCardAction(
            int playerIndex, LedgeCardId cardId, LedgeMoveDirection direction)
            : base(playerIndex)
        {
            CardId = cardId;
            Direction = direction;
        }
    }
}
