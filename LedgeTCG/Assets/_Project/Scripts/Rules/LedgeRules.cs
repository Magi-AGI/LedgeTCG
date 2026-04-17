using System;

namespace Magi.LedgeTCG
{
    /// Pure-logic rules engine. All state transitions flow through
    /// Apply(state, action); the engine holds no state of its own,
    /// uses no RNG, and performs no IO, so given identical inputs it
    /// always produces identical outputs. Apply mutates the passed
    /// state in place (matching existing LedgeGameState style) rather
    /// than returning a new instance.
    public static class LedgeRules
    {
        /// Validates the action against the current state and applies
        /// it. Throws InvalidOperationException on a wrong-player or
        /// otherwise illegal action; throws NotSupportedException on
        /// an action kind the current milestone does not handle.
        public static void Apply(LedgeGameState state, LedgeAction action)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (action == null) throw new ArgumentNullException(nameof(action));

            if (action.PlayerIndex != state.ActivePlayerIndex)
                throw new InvalidOperationException(
                    $"Action from player {action.PlayerIndex} but active player is {state.ActivePlayerIndex}");

            switch (action)
            {
                case LedgePassAction:
                    ApplyPass(state);
                    break;
                default:
                    throw new NotSupportedException(
                        $"Action kind {action.GetType().Name} is not handled yet");
            }
        }

        private static void ApplyPass(LedgeGameState state)
        {
            if (state.TurnStep == LedgeTurnStep.CardPlacement)
            {
                state.SetTurnStep(LedgeTurnStep.EnergyPlacement);
                return;
            }
            state.SetTurnStep(LedgeTurnStep.CardPlacement);
            state.AdvanceTurn();
        }
    }
}
