using System.Collections.Generic;

namespace Magi.LedgeTCG
{
    /// Why a space is outside Fight reach. DIAGNOSTIC ONLY, like
    /// LedgeFightRejection: it explains an absence after the fact and never
    /// decides one. LedgeFightReach.IsInReach is the only authority.
    public enum LedgeReachGap
    {
        /// The space is in reach — no gap.
        None = 0,
        /// Same zone, but the space is not one of the attacker's touching
        /// hexes. (Also reported for a structurally invalid target.)
        NotTouching,
        /// v10: another zone, and the attacker's OWN depth behind its side's
        /// relative front already uses up its range — out of reach whatever
        /// the other side does (Lake: "its range of 1 would not be sufficient
        /// to reach the enemy's front, no matter their configuration").
        AttackerBehindFront,
        /// v10: another zone, and the target stands too far behind ITS side's
        /// relative front for the range that is left.
        TargetBehindFront,
    }

    /// The row arithmetic of one cross-zone reach question (v10).
    public readonly struct LedgeReachCost
    {
        /// Rows the attacker stands behind its own side's relative front.
        public readonly int AttackerDepth;
        /// Rows the target stands behind its side's relative front.
        public readonly int TargetDepth;
        /// The attacker's range.
        public readonly int Range;

        public LedgeReachCost(int attackerDepth, int targetDepth, int range)
        {
            AttackerDepth = attackerDepth;
            TargetDepth = targetDepth;
            Range = range;
        }

        /// 1 for the step between the two fronts, plus both depths.
        public int Cost => 1 + AttackerDepth + TargetDepth;
        public bool InReach => Cost <= Range;
    }

    /// WHERE A FIGHT CAN REACH (v10, CP025 — Lake's ruling, replacing the
    /// v9 provisional "front row reaches the whole opposing front row").
    ///
    /// RANGE IS COUNTED IN FORMATION ROWS FROM EACH SIDE'S RELATIVE FRONT,
    /// never in hexes and never from a fixed row:
    ///
    ///   RELATIVE FRONT — the most advanced row on a board that holds any
    ///   card, derived from the live board on every query (so it moves when a
    ///   card moves, is placed or is destroyed — "recomputed after every
    ///   action"). A board with no cards at all has no formation; its front
    ///   then defaults to its physical front row so reach stays defined.
    ///
    ///   DEPTH — how many PHYSICAL rows a space lies behind its board's
    ///   relative front. Empty rows inside a formation count. A space AHEAD
    ///   of the front counts as depth 0: a card arriving there would itself
    ///   be the new front.
    ///
    ///   COST of a Fight across the seam = 1 (the step between the two
    ///   fronts) + the attacker's depth + the target's depth. It reaches when
    ///   cost <= the attacker's range. ADDITIVE, as Lake confirmed: a range-1
    ///   card one row behind its own front reaches nothing across the seam,
    ///   whatever the enemy's shape; a symmetric retreat by both sides changes
    ///   nothing, because both fronts move with their cards.
    ///
    ///   Columns never matter (Lake, CP024) and no hex is ever counted.
    ///
    ///   WITHIN A ZONE — unchanged: the six touching hexes (CP021). That only
    ///   matters for a Confused attacker (its own adjacent cards) or a
    ///   neutral card standing on your board.
    ///
    /// DELIBERATELY SEPARATE FROM MOVEMENT AND FROM BOARD ADJACENCY: this is
    /// a TARGETING question. LedgeMovement answers the physical-step question
    /// with real hex geometry inside one zone, and LedgeGameState.NeighborsOf
    /// keeps the board's own one-step adjacency. None of the three borrows
    /// another, so reach can never teleport a card or fake an adjacency.
    public static class LedgeFightReach
    {
        /// The relative front row of board `zoneId`: the most advanced
        /// (highest-index — the seam side) row holding any card. Falls back to
        /// the physical front row (Height - 1) for a board with no cards.
        public static int FrontRowOf(LedgeGameState state, int zoneId)
        {
            if (state == null) throw new System.ArgumentNullException(nameof(state));
            var zone = ZoneOf(state, zoneId);
            int front = -1;
            var spaces = zone.Grid.Spaces;
            for (int i = 0; i < spaces.Count; i++)
                if (spaces[i].IsOccupied && spaces[i].Row > front) front = spaces[i].Row;
            return front >= 0 ? front : zone.Grid.Height - 1;
        }

        /// Physical rows `position` lies behind its board's relative front
        /// (0 on the front, and for any space ahead of it). Throws for an
        /// invalid position, like LedgeGameState.GetSpaceAt.
        public static int DepthOf(LedgeGameState state, LedgePosition position)
        {
            if (state == null) throw new System.ArgumentNullException(nameof(state));
            var space = state.GetSpaceAt(position);
            int depth = FrontRowOf(state, position.ZoneId) - space.Row;
            return depth > 0 ? depth : 0;
        }

        /// The range of the card standing on top of `from`, or the default
        /// range for an empty space.
        public static int RangeAt(LedgeGameState state, LedgePosition from)
        {
            if (state == null) throw new System.ArgumentNullException(nameof(state));
            return state.TryGetTopCard(from, out var card) ? card.Range : LedgeCardState.DefaultRange;
        }

        /// The row arithmetic for a Fight from `from` into ANOTHER zone's
        /// `to`, with the attacker's `range`.
        public static LedgeReachCost CostOf(
            LedgeGameState state, LedgePosition from, LedgePosition to, int range)
        {
            return new LedgeReachCost(DepthOf(state, from), DepthOf(state, to), range);
        }

        /// Every space a card at `from` can reach with a Fight, using the
        /// range of the card standing there.
        public static IReadOnlyList<LedgePosition> ReachOf(LedgeGameState state, LedgePosition from) =>
            ReachOf(state, from, RangeAt(state, from));

        /// Every space reachable from `from` with `range`, in a fixed order
        /// that is also the matcher's tie-break order: the touching hexes in
        /// grid order, then every other zone's reachable spaces, zone by
        /// zone, front row first, column 0 upward.
        ///
        /// Occupancy and allegiance are NOT considered here; that is the
        /// matcher's job. Empty spaces are listed too (they are what the
        /// threat band shows). Throws for an invalid `from`.
        public static IReadOnlyList<LedgePosition> ReachOf(
            LedgeGameState state, LedgePosition from, int range)
        {
            if (state == null) throw new System.ArgumentNullException(nameof(state));
            state.GetSpaceAt(from);
            var zone = ZoneOf(state, from.ZoneId);

            var result = new List<LedgePosition>();
            foreach (var localId in zone.Grid.Neighbors(from.SpaceId))
                result.Add(new LedgePosition(from.ZoneId, localId));
            AppendCrossZone(state, from, range, result);
            return result;
        }

        /// The THREAT BAND: every space on the OTHER boards a card at `from`
        /// with `range` reaches, empty or not, front row first. This is the
        /// row-based range itself — what the faint highlight draws.
        public static IReadOnlyList<LedgePosition> BandOf(
            LedgeGameState state, LedgePosition from, int range)
        {
            if (state == null) throw new System.ArgumentNullException(nameof(state));
            state.GetSpaceAt(from);
            var result = new List<LedgePosition>();
            AppendCrossZone(state, from, range, result);
            return result;
        }

        private static void AppendCrossZone(
            LedgeGameState state, LedgePosition from, int range, List<LedgePosition> into)
        {
            int budget = range - 1 - DepthOf(state, from);
            if (budget < 0) return;

            foreach (var other in state.Zones)
            {
                if (other.Index == from.ZoneId) continue;
                int front = FrontRowOf(state, other.Index);
                for (int row = other.Grid.Height - 1; row >= 0; row--)
                {
                    int depth = front - row;
                    if (depth > budget) break;
                    for (int column = 0; column < other.Grid.Width; column++)
                        into.Add(new LedgePosition(other.Index, other.Grid.SpaceId(column, row)));
                }
            }
        }

        /// True when a Fight from `from` (with the range of the card there)
        /// can reach `to`. Never throws for a structurally invalid `to` —
        /// such a target is simply not in reach — but does throw for an
        /// invalid `from`.
        public static bool IsInReach(LedgeGameState state, LedgePosition from, LedgePosition to) =>
            ExplainGap(state, from, to) == LedgeReachGap.None;

        public static bool IsInReach(
            LedgeGameState state, LedgePosition from, LedgePosition to, int range) =>
            ExplainGap(state, from, to, range) == LedgeReachGap.None;

        /// Which part of the policy keeps `to` out of reach, or None.
        public static LedgeReachGap ExplainGap(LedgeGameState state, LedgePosition from, LedgePosition to) =>
            ExplainGap(state, from, to, RangeAt(state, from));

        public static LedgeReachGap ExplainGap(
            LedgeGameState state, LedgePosition from, LedgePosition to, int range)
        {
            if (state == null) throw new System.ArgumentNullException(nameof(state));
            state.GetSpaceAt(from);
            var fromZone = ZoneOf(state, from.ZoneId);

            if (!TryGetValidSpace(state, to, out _, out _)) return LedgeReachGap.NotTouching;
            if (to == from) return LedgeReachGap.NotTouching;

            if (to.ZoneId == from.ZoneId)
            {
                foreach (var localId in fromZone.Grid.Neighbors(from.SpaceId))
                    if (localId == to.SpaceId) return LedgeReachGap.None;
                return LedgeReachGap.NotTouching;
            }

            var cost = CostOf(state, from, to, range);
            if (1 + cost.AttackerDepth > range) return LedgeReachGap.AttackerBehindFront;
            if (!cost.InReach) return LedgeReachGap.TargetBehindFront;
            return LedgeReachGap.None;
        }

        /// True when `position` holds a card on its board's relative front.
        /// False for an invalid or empty position.
        public static bool IsOnRelativeFront(LedgeGameState state, LedgePosition position)
        {
            if (state == null) throw new System.ArgumentNullException(nameof(state));
            return TryGetValidSpace(state, position, out _, out var space)
                   && space.IsOccupied
                   && DepthOf(state, position) == 0;
        }

        private static bool TryGetValidSpace(
            LedgeGameState state, LedgePosition position, out LedgeZone zone, out LedgeHexSpace space)
        {
            zone = null;
            space = null;
            foreach (var z in state.Zones)
            {
                if (z.Index != position.ZoneId) continue;
                if (position.SpaceId < 0 || position.SpaceId >= z.Grid.SpaceCount) return false;
                zone = z;
                space = z.Grid.GetSpace(position.SpaceId);
                return true;
            }
            return false;
        }

        private static LedgeZone ZoneOf(LedgeGameState state, int zoneId)
        {
            foreach (var z in state.Zones)
                if (z.Index == zoneId) return z;
            throw new System.InvalidOperationException($"No zone with id {zoneId}");
        }
    }
}
