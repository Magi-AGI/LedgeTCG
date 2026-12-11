using System;
using Magi.LedgeBoardGame.Models;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// CP023 — ApplyFight wired to matcher candidate legality.
    ///
    /// Before this slice Fight could reach any occupied space in any zone, and
    /// refused allied spaces unconditionally. Both are now decided by
    /// LedgeFightMatcher.GetCandidates, so range, allegiance and confusion
    /// have exactly one definition rather than two that can drift.
    ///
    /// The non-target preconditions (Execution step, attacker exists, acting
    /// player owns the attacker, Down cost payable) deliberately stay in
    /// ApplyFight — membership is the authority for TARGET legality only.
    ///
    /// Every rejection here also asserts non-mutation. That matters more than
    /// usual for Fight: a rejection that happened after attacker.Down() would
    /// silently burn the attacker's orientation for nothing.
    public class LedgeRulesFightRangeTests
    {
        /// Attacker sits on zone 0's front-row centre (space 7), so its reach
        /// is local 8/6/4/3 plus zone 1's whole front row (v9, CP024).
        private static readonly LedgePosition AttackerPos = new LedgePosition(0, 7);
        private static readonly LedgePosition AcrossPos = new LedgePosition(1, 7);
        private static readonly LedgePosition LocalAdjacentPos = new LedgePosition(0, 4);
        private static readonly LedgePosition FarPos = new LedgePosition(1, 0);

        private static LedgeGameState Setup()
        {
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            s.SetTurnStep(LedgeTurnStep.Execution);
            return s;
        }

        /// v10: cards hit for their printed Dark; Dark 1 is one counter at
        /// Scale 0 — the single-counter Fight these tests were written around.
        private static LedgeCardId Place(
            LedgeGameState s, int cardId, int ownerIndex, LedgePosition pos,
            long light = 0, LedgeOrientation o = LedgeOrientation.FaceUpUpright, long dark = 1)
        {
            var id = new LedgeCardId(cardId);
            s.PlaceCard(new LedgeCardState(id, ownerIndex, o, pos, stackIndex: 0, light, dark));
            return id;
        }

        /// v10: a Bob card on Bob's front row (col 0), so FarPos (row 0) is
        /// two rows behind Bob's RELATIVE front. Without it FarPos would BE
        /// Bob's front line and in reach.
        private static readonly LedgePosition BobScreenPos = new LedgePosition(1, 6);

        private static LedgeCardId PlaceAttacker(
            LedgeGameState s, LedgeOrientation o = LedgeOrientation.FaceUpUpright)
        {
            return Place(s, 100, 0, AttackerPos, light: 0, o: o);
        }

        /// Snapshots everything a Fight would mutate, so a rejected Fight can
        /// be proven inert rather than merely observed to throw.
        private static void AssertNoMutation(
            LedgeGameState s, LedgeCardId attackerId, LedgePosition target,
            LedgeOrientation expectedOrientation, int expectedCardCount)
        {
            var space = s.GetSpaceAt(target);
            Assert.AreEqual(expectedOrientation, s.GetCardState(attackerId).Orientation,
                "a rejected Fight must not pay the Down cost");
            foreach (var cs in s.CardStates.Values)
                Assert.IsTrue(cs.Energy.IsEmpty, "a rejected Fight must not add energy to any card");
            Assert.AreEqual(expectedCardCount, space.Cards.Count,
                "a rejected Fight must not destroy anything");
            Assert.IsFalse(s.IsGameOver, "a rejected Fight must not end the game");
        }

        // ---- 1. range is now enforced ----

        [Test]
        public void An_out_of_range_occupied_enemy_is_rejected_without_mutation()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);
            Place(s, 201, 1, BobScreenPos, light: 5);
            Place(s, 200, 1, FarPos, light: 5);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, FarPos)));

            AssertNoMutation(s, attacker, FarPos, LedgeOrientation.FaceUpUpright, 1);
        }

        [Test]
        public void An_adjacent_cross_zone_front_row_enemy_still_succeeds()
        {
            // Regression anchor: the primary attack path must survive the new
            // restriction.
            var s = Setup();
            var attacker = PlaceAttacker(s);
            Place(s, 200, 1, AcrossPos, light: 5);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, AcrossPos));

            Assert.AreEqual(LedgeOrientation.FaceUpSideRight, s.GetCardState(attacker).Orientation);
            Assert.AreEqual(1, s.DarkCountAt(AcrossPos));
        }

        [Test]
        public void An_off_column_front_row_enemy_is_in_reach_and_succeeds()
        {
            // v9 (CP024, Lake): the column does not limit targeting. Before
            // this, (1,8) was OutOfRange from (0,7) because the seam join is
            // same-column; now the front row reaches the whole front row.
            var s = Setup();
            var attacker = PlaceAttacker(s);
            var offColumn = new LedgePosition(1, 8);
            Place(s, 200, 1, offColumn, light: 5);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, offColumn));

            Assert.AreEqual(LedgeOrientation.FaceUpSideRight, s.GetCardState(attacker).Orientation);
            Assert.AreEqual(1, s.DarkCountAt(offColumn));
        }

        [Test]
        public void An_attacker_behind_its_own_front_line_cannot_reach_across()
        {
            // v10 (CP025): range counts rows from each side's RELATIVE front.
            // Alice's front line is row 2 (card 102); the attacker stands two
            // rows behind it, so range 1 is used up before it crosses — even
            // though Bob's lone card is itself Bob's front line.
            var s = Setup();
            Place(s, 102, 0, new LedgePosition(0, 7), light: 5);
            var backRow = Place(s, 100, 0, new LedgePosition(0, 1));
            Place(s, 200, 1, new LedgePosition(1, 1), light: 5);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(
                    s, new LedgeFightAction(0, backRow, new LedgePosition(1, 1))));

            AssertNoMutation(
                s, backRow, new LedgePosition(1, 1), LedgeOrientation.FaceUpUpright, 1);
        }

        // ---- 2. allegiance under the new authority ----

        [Test]
        public void An_unconfused_attacker_still_cannot_fight_an_adjacent_ally()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);
            Place(s, 101, 0, LocalAdjacentPos, light: 5);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, LocalAdjacentPos)));

            AssertNoMutation(s, attacker, LocalAdjacentPos, LedgeOrientation.FaceUpUpright, 1);
        }

        [Test]
        public void An_adjacent_neutral_target_remains_executable()
        {
            var s = Setup();
            s.AddPlayer(new LedgePlayer(2, "Neutral") { IsNeutral = true });
            var attacker = PlaceAttacker(s);
            Place(s, 300, 2, LocalAdjacentPos, light: 5);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, LocalAdjacentPos));

            Assert.AreEqual(LedgeOrientation.FaceUpSideRight, s.GetCardState(attacker).Orientation);
            Assert.AreEqual(1, s.DarkCountAt(LocalAdjacentPos));
        }

        // ---- 3. confusion becomes executable, but range survives it ----

        [Test]
        public void A_confused_attacker_can_fight_an_adjacent_ally()
        {
            // The CP022 mismatch closes here: the matcher could already name
            // this target, but ApplyFight refused it.
            var s = Setup();
            var attacker = PlaceAttacker(s, LedgeOrientation.FaceUpUpsideDown);
            Place(s, 101, 0, LocalAdjacentPos, light: 5);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, LocalAdjacentPos));

            Assert.AreEqual(1, s.DarkCountAt(LocalAdjacentPos),
                "dark energy lands normally");
            Assert.AreEqual(LedgeOrientation.FaceDownUpright, s.GetCardState(attacker).Orientation,
                "confused pays Down like any other attacker");
        }

        [Test]
        public void A_confused_attacker_still_cannot_reach_an_out_of_range_ally()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s, LedgeOrientation.FaceUpUpsideDown);
            Place(s, 101, 0, new LedgePosition(0, 0), light: 5);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(
                    s, new LedgeFightAction(0, attacker, new LedgePosition(0, 0))));

            AssertNoMutation(
                s, attacker, new LedgePosition(0, 0),
                LedgeOrientation.FaceUpUpsideDown, 1);
        }

        // ---- 4. mixed stacks ----

        [Test]
        public void An_unconfused_attacker_is_refused_a_mixed_ally_enemy_stack()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);
            Place(s, 200, 1, AcrossPos, light: 5);
            Place(s, 101, 0, AcrossPos, light: 5);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, AcrossPos)));

            AssertNoMutation(s, attacker, AcrossPos, LedgeOrientation.FaceUpUpright, 2);
        }

        [Test]
        public void A_confused_attacker_may_fight_a_mixed_ally_enemy_stack()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s, LedgeOrientation.FaceUpUpsideDown);
            Place(s, 200, 1, AcrossPos, light: 5);
            Place(s, 101, 0, AcrossPos, light: 5);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, AcrossPos));

            // v10: the counter lands on the struck card — the matcher's ranked
            // occupant, here Bob's card at the bottom of the stack.
            Assert.AreEqual(1, s.GetCardState(new LedgeCardId(200)).Energy.DarkCount);
            Assert.AreEqual(0, s.GetCardState(new LedgeCardId(101)).Energy.DarkCount);
        }

        // ---- 5. invalid and empty targets ----

        [Test]
        public void An_off_board_target_is_rejected_before_mutation()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);

            Assert.Throws<ArgumentOutOfRangeException>(
                () => LedgeRules.Apply(
                    s, new LedgeFightAction(0, attacker, new LedgePosition(0, 99))));

            Assert.AreEqual(LedgeOrientation.FaceUpUpright, s.GetCardState(attacker).Orientation);
            Assert.IsFalse(s.IsGameOver);
        }

        [Test]
        public void An_unknown_zone_target_is_rejected_before_mutation()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(
                    s, new LedgeFightAction(0, attacker, new LedgePosition(99, 0))));

            Assert.AreEqual(LedgeOrientation.FaceUpUpright, s.GetCardState(attacker).Orientation);
        }

        [Test]
        public void An_empty_adjacent_space_is_still_rejected()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, AcrossPos)));

            Assert.AreEqual(LedgeOrientation.FaceUpUpright, s.GetCardState(attacker).Orientation);
        }

        // ---- 6. diagnostic rejection reasons ----

        [Test]
        public void Rejection_reasons_distinguish_out_of_range_allied_and_empty()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);
            Place(s, 201, 1, BobScreenPos, light: 5);      // Bob's front line
            Place(s, 200, 1, FarPos, light: 5);            // two rows behind it: out of range
            Place(s, 101, 0, LocalAdjacentPos, light: 5);  // adjacent ally
            // AcrossPos left empty

            Assert.IsTrue(LedgeFightMatcher.TryExplainRejection(
                s, attacker, FarPos, out var farReason));
            Assert.AreEqual(LedgeFightRejection.OutOfRange, farReason);

            Assert.IsTrue(LedgeFightMatcher.TryExplainRejection(
                s, attacker, LocalAdjacentPos, out var allyReason));
            Assert.AreEqual(LedgeFightRejection.AlliedSpace, allyReason);

            Assert.IsTrue(LedgeFightMatcher.TryExplainRejection(
                s, attacker, AcrossPos, out var emptyReason));
            Assert.AreEqual(LedgeFightRejection.EmptySpace, emptyReason);
        }

        [Test]
        public void A_legal_target_reports_no_rejection_reason()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);
            Place(s, 200, 1, AcrossPos, light: 5);

            Assert.IsFalse(LedgeFightMatcher.TryExplainRejection(
                s, attacker, AcrossPos, out var reason));
            Assert.AreEqual(LedgeFightRejection.None, reason);
        }
    }
}
