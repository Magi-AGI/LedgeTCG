using System;

namespace Magi.LedgeTCG
{
    /// The first declared-intent action (CP003 Lake decision #1). Passive
    /// energy accumulates and never causes a major state change; Fight
    /// carries explicit physical/destroy intent, so it is allowed to
    /// resolve Destroy on the target's space.
    ///
    /// Fight and Attack are synonymous for now (CP003 decision #3);
    /// LedgeFightAction is the single canonical type. If the two ever
    /// diverge — e.g. Attack becoming the dark-encounter destructive
    /// variant per the Extended Role Cycle's encounter gating — that is
    /// the point to split them.
    ///
    /// Card-based, not player-wide: an acting card on the grid spends one
    /// Down (see LedgeOrientationExtensions.Down) to apply one dark
    /// counter to TargetPosition. Unlike LedgeMoveEnergyAction, the
    /// target may be in any zone — this is the only path by which a
    /// player can reach an opponent's card.
    ///
    /// V1 scope: every card on the grid may Fight. Keyword/role gating
    /// (the Fighter role's always-on access, encounter-tone permission)
    /// is deferred until keyword data is wired.
    [Serializable]
    public sealed class LedgeFightAction : LedgeAction
    {
        /// The card declaring the intent. Must be on the grid, owned by
        /// PlayerIndex, and able to pay the Down cost.
        public LedgeCardId AttackerCardId { get; }

        /// Space receiving the dark counter. Must be occupied.
        public LedgePosition TargetPosition { get; }

        public LedgeFightAction(
            int playerIndex, LedgeCardId attackerCardId, LedgePosition targetPosition)
            : base(playerIndex)
        {
            AttackerCardId = attackerCardId;
            TargetPosition = targetPosition;
        }
    }
}
