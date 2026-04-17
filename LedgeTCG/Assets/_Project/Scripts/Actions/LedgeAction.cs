using System;

namespace Magi.LedgeTCG
{
    /// Player-initiated action submitted to LedgeRules.Apply. Each
    /// subclass represents a distinct kind of input (Pass, PlayCard,
    /// MoveEnergy, …). PlayerIndex identifies which player is acting;
    /// rules reject actions whose PlayerIndex does not match
    /// LedgeGameState.ActivePlayerIndex.
    [Serializable]
    public abstract class LedgeAction
    {
        public int PlayerIndex { get; }

        protected LedgeAction(int playerIndex)
        {
            if (playerIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(playerIndex));
            PlayerIndex = playerIndex;
        }
    }

    /// Ends the current turn step without doing anything else. In M3.1
    /// Pass is the only action: a Pass from CardPlacement moves to
    /// EnergyPlacement; a Pass from EnergyPlacement hands the turn to
    /// the next player and resets the step.
    [Serializable]
    public sealed class LedgePassAction : LedgeAction
    {
        public LedgePassAction(int playerIndex) : base(playerIndex) { }
    }
}
