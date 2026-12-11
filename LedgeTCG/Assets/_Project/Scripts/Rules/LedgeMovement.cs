using System;
using System.Collections.Generic;

namespace Magi.LedgeTCG
{
    /// Why a hex is not a legal planar step for a card (v9). DIAGNOSTIC ONLY,
    /// like LedgeFightRejection: TryExplainStepRejection explains an absence
    /// from GetSteps and never decides legality on its own terms.
    public enum LedgeStepRejection
    {
        /// The destination is a legal step — no rejection.
        None = 0,
        /// The destination is the card's own hex.
        OwnSpace,
        /// The card is standing on a board its controller does not own, so it
        /// has no board of its own to step around on.
        NotOwnBoard,
        /// The destination is on another zone. Free movement never leaves the
        /// card's own board (no enemy-board movement, no crossing the seam).
        OtherZone,
        /// Same board, but not one of the six hexes touching the card's hex
        /// (no teleport). Also reported for a structurally invalid target.
        NotAdjacent,
        /// The destination already holds a card. Stepping onto it would stack
        /// cards, and stacking is not a free move.
        Occupied,
    }

    /// One legal planar step: the hex a card would step into and the
    /// direction name the movement vocabulary gives that step.
    public readonly struct LedgeStep
    {
        public readonly LedgePosition Destination;
        public readonly LedgeMoveDirection Direction;

        public LedgeStep(LedgePosition destination, LedgeMoveDirection direction)
        {
            Destination = destination;
            Direction = direction;
        }

        public override string ToString() => $"{Direction}->{Destination}";
    }

    /// PLANAR FREE MOVEMENT (v9, CP024): one step to a touching, empty hex on
    /// the card's own board.
    ///
    /// Lake, 2026-12-11: "This free move would allow it to move within the
    /// area of the board ... it's clear that if you were to right-click on a
    /// space, it would move to that space". The step spends the SAME single
    /// free move per card per turn as the posture ladder (CP007r) — see
    /// LedgeRules.ApplyMoveCard, which is where it is actually applied.
    ///
    /// REAL HEX GEOMETRY, AND ONLY THAT. The destinations are the card's own
    /// grid neighbours (LedgeHexGrid.Neighbors, odd-r offset), inside the
    /// card's own zone. In particular this does NOT use:
    ///   - LedgeFightReach, the targeting question (Fight reach is wider than
    ///     a step, and must never become one);
    ///   - LedgeGameState.NeighborsOf's cross-zone seam join, which would let
    ///     a card walk onto the enemy's board.
    ///
    /// This slice handles the SAFE case only: an EMPTY destination. Stacking
    /// onto an occupied hex (the Over/Under axis) stays unimplemented, as does
    /// any teleport or enemy-board movement.
    ///
    /// Direction names follow the existing vocabulary (LedgeMoveDirection):
    /// Left/Right along a row (column -1 / +1), In toward the front row
    /// (row +1; the front row is Height - 1), Out toward the back lines
    /// (row -1). A hex has six neighbours and only four planar names, so the
    /// two diagonal neighbours ahead are both In and the two behind are both
    /// Out — which is why a planar step names its destination hex explicitly.
    ///
    /// Pure queries; nothing here mutates.
    public static class LedgeMovement
    {
        /// Every hex `cardId` could step into, in grid-neighbour order.
        ///
        /// TARGET-SIDE ONLY, like LedgeFightMatcher.GetCandidates: it does not
        /// check the turn step, whose turn it is, or whether the card has
        /// already spent its free move — LedgeRules.ApplyMoveCard checks those
        /// on submission, and a UI should gate on them as presentation.
        /// Empty when the card stands on a board its controller does not own.
        /// Throws when the card is not on the grid.
        public static IReadOnlyList<LedgeStep> GetSteps(LedgeGameState state, LedgeCardId cardId)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (!state.TryGetCardState(cardId, out var card))
                throw new InvalidOperationException($"Card {cardId} is not on the grid");

            var steps = new List<LedgeStep>();
            var zone = ZoneOf(state, card.Position.ZoneId);
            if (zone.OwnerIndex != card.OwnerIndex) return steps;

            foreach (var localId in zone.Grid.Neighbors(card.Position.SpaceId))
            {
                var destination = new LedgePosition(zone.Index, localId);
                if (state.GetSpaceAt(destination).IsOccupied) continue;
                if (!TryClassify(state, card.Position, destination, out var direction)) continue;
                steps.Add(new LedgeStep(destination, direction));
            }
            return steps;
        }

        /// True when `destination` is NOT a legal step for `cardId`, with the
        /// reason. Membership in GetSteps is the authority; this only explains
        /// an absence, so the two cannot disagree about what is legal.
        /// Never throws for a structurally invalid destination (that is
        /// NotAdjacent); throws when the card is not on the grid.
        public static bool TryExplainStepRejection(
            LedgeGameState state, LedgeCardId cardId, LedgePosition destination,
            out LedgeStepRejection reason)
        {
            var steps = GetSteps(state, cardId);
            for (int i = 0; i < steps.Count; i++)
                if (steps[i].Destination == destination)
                {
                    reason = LedgeStepRejection.None;
                    return false;
                }

            reason = DescribeAbsence(state, state.GetCardState(cardId), destination);
            return true;
        }

        /// The direction name for a one-hex step from `from` to `to`, or false
        /// when `to` is not one of `from`'s touching hexes in the same zone.
        /// Pure geometry: occupancy and ownership are not considered.
        public static bool TryClassify(
            LedgeGameState state, LedgePosition from, LedgePosition to,
            out LedgeMoveDirection direction)
        {
            direction = default;
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (from.ZoneId != to.ZoneId) return false;

            LedgeZone zone = null;
            foreach (var z in state.Zones)
                if (z.Index == from.ZoneId) { zone = z; break; }
            if (zone == null) return false;
            if (from.SpaceId < 0 || from.SpaceId >= zone.Grid.SpaceCount) return false;
            if (to.SpaceId < 0 || to.SpaceId >= zone.Grid.SpaceCount) return false;

            bool touching = false;
            foreach (var localId in zone.Grid.Neighbors(from.SpaceId))
                if (localId == to.SpaceId) { touching = true; break; }
            if (!touching) return false;

            var a = zone.Grid.GetSpace(from.SpaceId);
            var b = zone.Grid.GetSpace(to.SpaceId);
            if (b.Row == a.Row) direction = b.Column > a.Column ? LedgeMoveDirection.Right : LedgeMoveDirection.Left;
            else direction = b.Row > a.Row ? LedgeMoveDirection.In : LedgeMoveDirection.Out;
            return true;
        }

        /// True for the four planar directions this class implements.
        public static bool IsPlanar(LedgeMoveDirection direction) =>
            direction == LedgeMoveDirection.In || direction == LedgeMoveDirection.Out
            || direction == LedgeMoveDirection.Left || direction == LedgeMoveDirection.Right;

        /// Most specific explanation first. Reaching the fallback would mean
        /// GetSteps grew a rule this explanation has not learned about.
        private static LedgeStepRejection DescribeAbsence(
            LedgeGameState state, LedgeCardState card, LedgePosition destination)
        {
            if (destination == card.Position) return LedgeStepRejection.OwnSpace;
            var zone = ZoneOf(state, card.Position.ZoneId);
            if (zone.OwnerIndex != card.OwnerIndex) return LedgeStepRejection.NotOwnBoard;
            if (destination.ZoneId != card.Position.ZoneId) return LedgeStepRejection.OtherZone;
            if (!TryClassify(state, card.Position, destination, out _)) return LedgeStepRejection.NotAdjacent;
            if (state.GetSpaceAt(destination).IsOccupied) return LedgeStepRejection.Occupied;
            return LedgeStepRejection.NotAdjacent;
        }

        private static LedgeZone ZoneOf(LedgeGameState state, int zoneId)
        {
            foreach (var z in state.Zones)
                if (z.Index == zoneId) return z;
            throw new InvalidOperationException($"No zone with id {zoneId}");
        }
    }
}
