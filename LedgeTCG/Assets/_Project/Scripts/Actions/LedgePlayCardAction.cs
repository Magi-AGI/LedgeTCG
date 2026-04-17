using System;

namespace Magi.LedgeTCG
{
    /// Played by the active player during the CardPlacement step. Moves
    /// a card from the player's hand onto TargetPosition, face-down.
    /// TargetPosition must be a hex in the active player's own zone and
    /// must currently be empty.
    [Serializable]
    public sealed class LedgePlayCardAction : LedgeAction
    {
        public LedgeCardId CardId { get; }
        public LedgePosition TargetPosition { get; }

        public LedgePlayCardAction(int playerIndex, LedgeCardId cardId, LedgePosition targetPosition)
            : base(playerIndex)
        {
            CardId = cardId;
            TargetPosition = targetPosition;
        }
    }
}
