using System;
using Magi.LedgeBoardGame.Models;

namespace Magi.LedgeTCG
{
    /// Played by the active player during the EnergyPlacement step.
    /// Adds one energy token of Tone onto the TokenStack at
    /// TargetPosition. Target must be a hex containing at least one
    /// card. Resolution (stack / clear / lock) is delegated to
    /// TokenStack.ResolveEntry so the tone invariants stay centralized
    /// in the shared board-game primitives.
    [Serializable]
    public sealed class LedgeMoveEnergyAction : LedgeAction
    {
        public Tone Tone { get; }
        public LedgePosition TargetPosition { get; }

        public LedgeMoveEnergyAction(int playerIndex, Tone tone, LedgePosition targetPosition)
            : base(playerIndex)
        {
            Tone = tone;
            TargetPosition = targetPosition;
        }
    }
}
