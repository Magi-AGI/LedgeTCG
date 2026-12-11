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

        /// v10 (CP025): 0 when the attacker is predicted to SURVIVE this
        /// Fight, 1 when it is predicted to be destroyed. The THIRD sort key —
        /// Lake: "color outranks survival". A preference cue only: it never
        /// removes a candidate, so a fight you would lose stays legal.
        public readonly int SurvivalRank;

        /// v10: the predicted exchange (LedgeFightResolution.Preview — the
        /// same computation ApplyFight executes). Null only for a candidate
        /// built by hand without one.
        public readonly LedgeFightOutcome Outcome;

        public LedgeFightCandidate(
            LedgePosition position, LedgeCardId bestOccupant, int allegianceTier, int colorRank)
            : this(position, bestOccupant, allegianceTier, colorRank, 0, null)
        {
        }

        public LedgeFightCandidate(
            LedgePosition position, LedgeCardId bestOccupant, int allegianceTier, int colorRank,
            int survivalRank, LedgeFightOutcome outcome)
        {
            Position = position;
            BestOccupant = bestOccupant;
            AllegianceTier = allegianceTier;
            ColorRank = colorRank;
            SurvivalRank = survivalRank;
            Outcome = outcome;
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
    ///   RANGE comes from LedgeFightReach, the one home of the reach rule
    ///   (v10, CP025): the touching hexes within a zone, plus — across the
    ///   seam — every space whose row cost (1 + attacker depth + target depth,
    ///   depths counted from each side's RELATIVE front) is within the
    ///   attacker's range. Columns never matter. Reach is NOT board adjacency
    ///   (LedgeGameState.NeighborsOf keeps its same-column seam facing) and
    ///   NOT movement (LedgeMovement), so it fakes no adjacency and moves
    ///   nothing.
    ///
    ///   SURVIVAL (v10) is the third ranking key, after allegiance and
    ///   colour: a target the attacker is predicted to survive is suggested
    ///   before one it is not. The prediction is LedgeFightResolution.Preview
    ///   — the exchange ApplyFight executes — so the cue cannot drift from
    ///   the result. Like colour, it ranks and never filters.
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

        // v10 (CP025): predicted survival is the THIRD key — after allegiance
        // and colour (Lake: "color outranks survival"). Suggests, never
        // filters.
        private const int SurvivalYes = 0;
        private const int SurvivalNo  = 1;

        /// Every in-range space this attacker could legally Fight, ordered
        /// best-first. Empty when nothing is reachable — that is an ordinary
        /// outcome, not an error.
        ///
        /// Eligibility, for an unconfused attacker:
        ///   - the space is in reach (LedgeFightReach) and occupied;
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

            // Reach order is the tie-break, so preserve it. It is a fixed
            // board order (touching hexes, then the other boards front row
            // first, column by column) and carries no preference of its own —
            // see IsTie. v10: reach is the attacker's own RANGE counted in
            // formation rows from both relative fronts (LedgeFightReach).
            foreach (var pos in LedgeFightReach.ReachOf(state, attacker.Position, attacker.Range))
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

                // v10: the predicted exchange with the card this Fight would
                // hit — the very computation ApplyFight executes.
                var outcome = LedgeFightResolution.Preview(state, attackerId, bestOccupant);
                int survival = outcome.AttackerSurvives ? SurvivalYes : SurvivalNo;

                candidates.Add(new LedgeFightCandidate(pos, bestOccupant, tier, bestRank, survival, outcome));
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
        /// simply fails the reach test and reports OutOfRange rather than
        /// throwing, because that check short-circuits before the target space
        /// is ever looked up. LedgeFightReach.ExplainGap says WHICH part of
        /// the reach policy an OutOfRange target misses.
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
            if (!LedgeFightReach.IsInReach(state, attacker.Position, target, attacker.Range))
                return LedgeFightRejection.OutOfRange;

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

        /// Plain words for a candidate's ColorRank (v8), kept beside the rank
        /// constants it describes so a UI cannot re-derive the ordering.
        /// DIAGNOSTIC ONLY, like TryExplainRejection: colour ranks legal
        /// candidates for the default suggestion and never gates legality.
        ///
        /// v9: names the colour MATCH, not a place in the target list. v8 said
        /// "ranked 2nd", which reads as "this target came second" when two
        /// targets are in fact tied — exactly the misreport Lake's CP024
        /// brief rules out. Where a target sits among the others is
        /// PreferencePlaceOf's job.
        public static string DescribeColorRank(int colorRank)
        {
            switch (colorRank)
            {
                case RankOpposite: return "opposite colours, the strongest colour match";
                case RankAdjacent: return "neighbouring colours, the 2nd-strongest colour match";
                case RankUnknown: return "unrelated or unknown colours, the 3rd-strongest colour match";
                case RankSame: return "the same colours, the weakest colour match";
                default: return "an unranked colour pairing";
            }
        }

        /// True when two candidates are indistinguishable by EVERY preference
        /// the matcher has: same allegiance tier, same colour rank and (v10)
        /// the same predicted survival.
        ///
        /// Their relative order is then only the deterministic board-order
        /// tie-break (reach order), which is not a judgement about which is
        /// the better target. A UI must present such candidates as tied rather
        /// than as first and second — and the default suggestion among them
        /// as "first in board order", never as "better".
        public static bool IsTie(LedgeFightCandidate a, LedgeFightCandidate b) =>
            a.AllegianceTier == b.AllegianceTier && a.ColorRank == b.ColorRank
            && a.SurvivalRank == b.SurvivalRank;

        /// The 1-based preference PLACE of candidates[index] in a list
        /// returned by GetCandidates, with tied candidates sharing a place
        /// (1, 1, 2 — dense), plus how many candidates share it (1 = no tie).
        ///
        /// Reads the matcher's own ordering keys rather than letting a UI
        /// re-derive them, so "tied" and "preferred" have one definition.
        public static int PreferencePlaceOf(
            IReadOnlyList<LedgeFightCandidate> candidates, int index, out int sharedBy)
        {
            if (candidates == null) throw new ArgumentNullException(nameof(candidates));
            if (index < 0 || index >= candidates.Count)
                throw new ArgumentOutOfRangeException(nameof(index));

            int place = 1;
            for (int i = 1; i <= index; i++)
                if (!IsTie(candidates[i - 1], candidates[i])) place++;

            sharedBy = 0;
            for (int i = 0; i < candidates.Count; i++)
                if (IsTie(candidates[i], candidates[index])) sharedBy++;
            return place;
        }

        /// Insertion sort by allegiance tier first, then colour rank, then
        /// (v10) predicted survival, preserving insertion (reach) order within
        /// an equal pair.
        ///
        /// List.Sort is introsort and NOT stable, which would let equal-ranked
        /// candidates reorder unpredictably and break the reach-order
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
            if (a.ColorRank != b.ColorRank)
                return a.ColorRank > b.ColorRank;
            return a.SurvivalRank > b.SurvivalRank;
        }

        /// Plain words for a candidate's predicted outcome (v10), from the
        /// attacker's side: the preference cue the board and tooltips show.
        public static string DescribeOutcome(LedgeFightOutcome o)
        {
            if (o == null) return "outcome unknown";
            if (o.AttackerDestroyedBeforeStriking) return "you'd be destroyed before you strike";
            if (o.AttackerDestroyed && o.DefenderDestroyed) return "both destroyed";
            if (o.AttackerDestroyed) return "you'd be destroyed";
            if (o.DefenderDestroyed) return "you survive, it's destroyed";
            return "both survive";
        }

        // Allegiance predicates now live in LedgeAllegiance (CP023), shared
        // with LedgeRules so the two cannot drift.
    }
}
