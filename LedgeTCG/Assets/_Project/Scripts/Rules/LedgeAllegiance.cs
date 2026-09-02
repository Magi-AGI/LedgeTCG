namespace Magi.LedgeTCG
{
    /// Who counts as a friend, an enemy, or neither (CP023).
    ///
    /// One home for both predicates so the rules layer and the target matcher
    /// cannot drift apart on the question. They were duplicated privately in
    /// LedgeRules and LedgeFightMatcher after CP022; two copies of an
    /// allegiance rule is exactly the sort of thing that quietly diverges.
    ///
    /// Control is currently synonymous with ownership, because the model has
    /// no separate controller field while Convert is unimplemented. When
    /// social conversion lands, "controlled by" is the concept that must drive
    /// these checks rather than "owned by" — and this type is the single place
    /// that change has to happen.
    internal static class LedgeAllegiance
    {
        /// Allies share a non-neutral controller. A neutral player's cards are
        /// nobody's ally, including their own controller's.
        public static bool IsAllyOf(LedgeGameState state, LedgeCardState card, int playerIndex)
        {
            if (card.OwnerIndex != playerIndex) return false;
            return !state.Players[card.OwnerIndex].IsNeutral;
        }

        /// Enemies sit under a DIFFERENT, non-neutral controller.
        ///
        /// Deliberately not the negation of IsAllyOf: neutral cards are
        /// neither ally nor enemy, which is what lets them stay legal targets
        /// while ranking below enemies for default selection.
        public static bool IsEnemyOf(LedgeGameState state, LedgeCardState card, int playerIndex)
        {
            if (card.OwnerIndex == playerIndex) return false;
            return !state.Players[card.OwnerIndex].IsNeutral;
        }
    }
}
