using System;
using System.Collections.Generic;
using Magi.LedgeBoardGame.Models;

namespace Magi.LedgeTCG
{
    /// One in-range Fight target the attacker could pick, with the colour
    /// rank that ordered it. Exposed so a later override/UI layer can show
    /// the alternatives and why the default won, rather than only being told
    /// the answer (CP016 decision #4: the player may override among
    /// otherwise-legal candidates).
    public readonly struct LedgeFightCandidate
    {
        /// The space being targeted. Fight targets a space, not a card,
        /// because destruction resolves against everything stacked there.
        public readonly LedgePosition Position;

        /// The best-ranked occupant, i.e. the one that earned this space its
        /// rank. Useful for display; the Fight itself still hits the space.
        public readonly LedgeCardId BestOccupant;

        /// Allegiance preference, and the PRIMARY sort key: 0 for a space
        /// holding an enemy, 1 for a purely neutral space. Lower is preferred.
        /// Always 0 for a confused attacker, which has no allegiance
        /// preference at all.
        public readonly int AllegianceTier;

        /// Lower is preferred. See LedgeFightMatcher.RankOf. Secondary to
        /// AllegianceTier.
        public readonly int ColorRank;

        public LedgeFightCandidate(
            LedgePosition position, LedgeCardId bestOccupant, int allegianceTier, int colorRank)
        {
            Position = position;
            BestOccupant = bestOccupant;
            AllegianceTier = allegianceTier;
            ColorRank = colorRank;
        }
    }

    /// Why a space is not a legal Fight target (CP023).
    ///
    /// Stable codes rather than free-form strings, and DIAGNOSTIC ONLY: these
    /// explain why a target is absent from GetCandidates, they never decide
    /// legality. Membership remains the sole authority, so this cannot become
    /// a second implementation that drifts from the first.
    public enum LedgeFightRejection
    {
        /// The target is a legal candidate — no rejection.
        None = 0,
        OutOfRange,
        EmptySpace,
        AlliedSpace,
        OwnSpace
    }

    /// Range-gated target selection for Fight (CP022, wired in CP023).
    ///
    /// Pure query logic: it answers "what can this card reach, and what would
    /// it hit by default?" and mutates nothing.
    ///
    /// Since CP023 this is also EXECUTION-AUTHORITATIVE: LedgeRules.ApplyFight
    /// accepts an explicit target only if GetCandidates lists it, so range,
    /// the ally rule, confusion and neutral eligibility have one definition
    /// rather than two that can drift. ApplyFight keeps its own non-target
    /// preconditions (Execution step, attacker exists, ownership, Down cost);
    /// membership decides TARGET legality only.
    ///
    /// Two accepted design points shape it:
    ///
    ///   RANGE is one step, taken from LedgeGameState.NeighborsOf (CP021).
    ///   The matcher never scans zones; it walks adjacency, so cross-zone
    ///   front-row geometry lives in exactly one place.
    ///
    ///   COLOUR is a RANKING, not a filter (CP016 decision #1). Dark prefers
    ///   Opposite but will still attack Same if that is all that is in range.
    ///   This is load-bearing: under a hard filter a Rha+Dau mirror could
    ///   never attack at all, since every enemy would be Same.
    public static class LedgeFightMatcher
    {
        // Colour preference for a Dark action, best first. Unknown outranks
        // Same-only deliberately: an unidentified card is a better guess than
        // one known to share your nature.
        private const int RankOpposite = 0;
        private const int RankAdjacent = 1;
        private const int RankUnknown  = 2;
        private const int RankSame     = 3;

        // Allegiance preference outranks colour entirely (CP016 decision #6:
        // actions declare an allegiance preference, defaulting to enemy). So
        // the worst-coloured enemy is still preferred over the best-coloured
        // neutral; colour only orders candidates within a tier.
        private const int TierEnemy   = 0;
        private const int TierNeutral = 1;

        /// Every in-range space this attacker could legally Fight, ordered
        /// best-first. Empty when nothing is reachable — that is an ordinary
        /// outcome, not an error.
        ///
        /// Eligibility, for an unconfused attacker:
        ///   - the space is adjacent (range 1) and occupied;
        ///   - it holds no ally. A space with ANY non-neutral ally is off
        ///     limits even if an enemy shares it, mirroring CP004: Fight
        ///     destruction hits the whole space, so a mixed stack would be
        ///     friendly fire.
        ///
        /// Confusion (CP016 decision #5) removes the allegiance test and
        /// nothing else — range and colour ranking still apply, so a confused
        /// card is precisely as discriminating about distance and colour as
        /// before, and blind only to whose side you are on.
        ///
        /// Neutral-controlled cards are neither ally nor enemy, so they stay
        /// eligible for everyone — but they sit in a LOWER preference tier
        /// than enemies (CP016 decision #6: actions declare an allegiance
        /// preference, defaulting to enemy). Allegiance is the coarser sort
        /// key, so even the worst-coloured enemy is preferred over the
        /// best-coloured neutral, and colour only orders within a tier.
        ///
        /// A confused attacker is the exception: it has no allegiance
        /// preference at all, so every eligible space shares one tier and
        /// colour alone decides. Keeping the tier under confusion would leave
        /// a confused card perfectly able to tell friend from foe, which is
        /// the opposite of what confusion means.
        public static IReadOnlyList<LedgeFightCandidate> GetCandidates(
            LedgeGameState state, LedgeCardId attackerId)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (!state.TryGetCardState(attackerId, out var attacker))
                throw new InvalidOperationException(
                    $"Attacker {attackerId} is not on the grid");

            bool confused = attacker.Orientation.IsConfused();
            state.TryGetCardColors(attackerId, out var attackerColors);

            var candidates = new List<LedgeFightCandidate>();

            // Adjacency order is the tie-break, so preserve it.
            foreach (var pos in state.NeighborsOf(attacker.Position))
            {
                var space = state.GetSpaceAt(pos);
                if (!space.IsOccupied) continue;

                bool blockedByAlly = false;
                bool holdsEnemy = false;
                int bestRank = int.MaxValue;
                LedgeCardId bestOccupant = default;

                for (int i = 0; i < space.Cards.Count; i++)
                {
                    if (!state.TryGetCardState(space.Cards[i], out var occupant)) continue;
                    if (occupant.Id == attackerId) continue;

                    if (!confused && LedgeAllegiance.IsAllyOf(state, occupant, attacker.OwnerIndex))
                    {
                        blockedByAlly = true;
                        break;
                    }

                    if (LedgeAllegiance.IsEnemyOf(state, occupant, attacker.OwnerIndex)) holdsEnemy = true;

                    state.TryGetCardColors(occupant.Id, out var occupantColors);
                    int rank = RankOf(attackerColors, occupantColors);
                    if (rank < bestRank)
                    {
                        bestRank = rank;
                        bestOccupant = occupant.Id;
                    }
                }

                if (blockedByAlly) continue;
                if (bestRank == int.MaxValue) continue;

                // A confused attacker has no allegiance preference at all, so
                // everything shares one tier and colour alone decides.
                // Otherwise a space counts as an enemy target if hitting it
                // would hit an enemy — a shared enemy/neutral space included.
                int tier = confused || holdsEnemy ? TierEnemy : TierNeutral;

                candidates.Add(new LedgeFightCandidate(pos, bestOccupant, tier, bestRank));
            }

            StableSortByRank(candidates);
            return candidates;
        }

        /// The target this attacker would pick with no player input. False
        /// when nothing is in range — an ordinary "no target", not an error,
        /// and nothing is mutated either way.
        public static bool TryFindDefaultTarget(
            LedgeGameState state, LedgeCardId attackerId, out LedgePosition target)
        {
            var candidates = GetCandidates(state, attackerId);
            if (candidates.Count == 0)
            {
                target = default;
                return false;
            }
            target = candidates[0].Position;
            return true;
        }

        /// True when `target` is NOT a legal Fight target, with a reason code
        /// suitable for an error message (CP023).
        ///
        /// Diagnostic only. Legality is decided by GetCandidates membership
        /// and nothing else; this function's job is purely to explain an
        /// absence after the fact, so the two can never disagree about what is
        /// legal — only about how to describe why something is not.
        ///
        /// Position validity is NOT this function's job. A structurally
        /// invalid target — unknown zone, or a space id outside the grid —
        /// simply fails the adjacency test and reports OutOfRange rather than
        /// throwing, because that check short-circuits before the target space
        /// is ever looked up.
        ///
        /// That is safe for ApplyFight, which calls GetSpaceAt on the target
        /// first and so throws on an invalid position before reaching here.
        /// A direct caller wanting the throw should validate the same way.
        public static bool TryExplainRejection(
            LedgeGameState state, LedgeCardId attackerId, LedgePosition target,
            out LedgeFightRejection reason)
        {
            var candidates = GetCandidates(state, attackerId);
            for (int i = 0; i < candidates.Count; i++)
                if (candidates[i].Position == target)
                {
                    reason = LedgeFightRejection.None;
                    return false;
                }

            reason = DescribeAbsence(state, attackerId, target);
            return true;
        }

        /// Works out which rule kept a space out of the candidate set. Order
        /// matters only for message quality: the most specific and most
        /// actionable explanation wins.
        private static LedgeFightRejection DescribeAbsence(
            LedgeGameState state, LedgeCardId attackerId, LedgePosition target)
        {
            var attacker = state.GetCardState(attackerId);

            if (attacker.Position == target) return LedgeFightRejection.OwnSpace;
            if (!state.AreAdjacent(attacker.Position, target)) return LedgeFightRejection.OutOfRange;

            var space = state.GetSpaceAt(target);
            if (!space.IsOccupied) return LedgeFightRejection.EmptySpace;

            if (!attacker.Orientation.IsConfused())
                for (int i = 0; i < space.Cards.Count; i++)
                    if (state.TryGetCardState(space.Cards[i], out var occupant)
                        && LedgeAllegiance.IsAllyOf(state, occupant, attacker.OwnerIndex))
                        return LedgeFightRejection.AlliedSpace;

            // Every known exclusion is covered above, so reaching here would
            // mean GetCandidates grew a rule this explanation has not learned
            // about. Report the honest fallback rather than guessing.
            return LedgeFightRejection.OutOfRange;
        }

        /// Colour preference for a Dark action.
        ///
        /// Asks HasRelationship per relationship rather than using
        /// LedgeColorWheel.Strongest. Strongest ranks Same above Opposite as a
        /// display convention, so a card that is BOTH — say {Rha, Ela} against
        /// a Rha+Dau attacker — would report Same and hide exactly the
        /// relationship a Dark action is hunting for. That card must rank as
        /// Opposite-capable.
        ///
        /// A card with no registered colours ranks Unknown, which sits above
        /// Same-only rather than below everything.
        private static int RankOf(
            IReadOnlyList<LedgeColor> attackerColors, IReadOnlyList<LedgeColor> targetColors)
        {
            if (attackerColors == null || targetColors == null) return RankUnknown;
            if (attackerColors.Count == 0 || targetColors.Count == 0) return RankUnknown;

            if (LedgeColorWheel.HasRelationship(
                    attackerColors, targetColors, LedgeColorRelationship.Opposite))
                return RankOpposite;

            if (LedgeColorWheel.HasRelationship(
                    attackerColors, targetColors, LedgeColorRelationship.Adjacent))
                return RankAdjacent;

            if (LedgeColorWheel.HasRelationship(
                    attackerColors, targetColors, LedgeColorRelationship.Unrelated))
                return RankUnknown;

            return RankSame;
        }

        /// Insertion sort by allegiance tier first, then colour rank,
        /// preserving insertion (adjacency) order within an equal pair.
        ///
        /// List.Sort is introsort and NOT stable, which would let equal-ranked
        /// candidates reorder unpredictably and break the adjacency-order
        /// tie-break.
        private static void StableSortByRank(List<LedgeFightCandidate> items)
        {
            for (int i = 1; i < items.Count; i++)
            {
                var current = items[i];
                int j = i - 1;
                while (j >= 0 && IsWorse(items[j], current))
                {
                    items[j + 1] = items[j];
                    j--;
                }
                items[j + 1] = current;
            }
        }

        /// Strictly-worse comparison. Allegiance is the coarser key, so a
        /// neutral never overtakes an enemy on colour alone.
        private static bool IsWorse(LedgeFightCandidate a, LedgeFightCandidate b)
        {
            if (a.AllegianceTier != b.AllegianceTier)
                return a.AllegianceTier > b.AllegianceTier;
            return a.ColorRank > b.ColorRank;
        }

        // Allegiance predicates now live in LedgeAllegiance (CP023), shared
        // with LedgeRules so the two cannot drift.
    }
}
