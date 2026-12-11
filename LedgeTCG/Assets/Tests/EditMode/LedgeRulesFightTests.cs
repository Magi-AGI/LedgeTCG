using System;
using Magi.LedgeBoardGame.Models;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// CP003 Lake decision #1 + #3: Fight is the first declared-intent
    /// action. Passive energy accumulates and never majors; Fight
    /// carries explicit physical/destroy intent and therefore may
    /// resolve Destroy. Fight and Attack are synonymous for now —
    /// LedgeFightAction is the single canonical class.
    ///
    /// Fight also crosses zones, which passive MoveEnergy cannot. That
    /// is deliberate: it is the only path by which a player can reach an
    /// opponent's card at all.
    ///
    /// Cost is one Down on the acting card (CP003 decision #2 ladder).
    /// Magnitude is scale-aware (decision #4): the dark counter applied
    /// is worth 10^encounterScale against the target's printed Light.
    public class LedgeRulesFightTests
    {
        private static LedgeGameState Setup(out LedgePosition alicePos, out LedgePosition bobPos)
        {
            // CP023: attacker sits on zone 0 front-row centre so it is
            // cross-zone adjacent to bobPos. Fight is now range-gated.
            alicePos = new LedgePosition(0, 7);
            bobPos = new LedgePosition(1, 7);
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            // CP004 decision #3: Fight lives in the Execution phase,
            // after energy placement — not in EnergyPlacement.
            s.SetTurnStep(LedgeTurnStep.Execution);
            s.GrantEnergyBudget(99, 99);
            return s;
        }

        /// v10: a Fight hits for the card's printed Dark, so cards default to
        /// Dark 1 — exactly one counter at Scale 0, the single-counter Fight
        /// these tests were written around. Scale-3 tests pass Dark 1000.
        private static LedgeCardId Place(
            LedgeGameState s, int cardId, int ownerIndex, LedgePosition pos,
            long light = 0, LedgeOrientation o = LedgeOrientation.FaceUpUpright, long dark = 1)
        {
            var id = new LedgeCardId(cardId);
            s.PlaceCard(new LedgeCardState(id, ownerIndex, o, pos, stackIndex: 0, light, dark));
            return id;
        }

        [Test]
        public void Fight_destroys_a_target_whose_Light_is_met()
        {
            var s = Setup(out var alicePos, out var bobPos);
            var attacker = Place(s, 100, 0, alicePos);
            Place(s, 200, 1, bobPos, light: 1);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos));

            Assert.IsFalse(s.CardStates.ContainsKey(new LedgeCardId(200)));
            Assert.Contains(new LedgeCardId(200), s.Players[1].Discard);
        }

        [Test]
        public void Fight_reaches_across_zones_from_the_front_row_where_passive_energy_cannot()
        {
            // The CP001 blocker: without this there is no legal way to
            // affect an opponent's card, so a mirror match is unwinnable.
            //
            // CP023 narrowed the claim rather than removing it. Fight still
            // has reach passive energy lacks, but only along the front-row
            // join — so this test now asserts BOTH halves: the front row
            // reaches across, and the back row does not. Keeping only the
            // first half would let an unlimited-range regression pass.
            var s = Setup(out var alicePos, out var bobPos);
            var attacker = Place(s, 100, 0, alicePos);
            Place(s, 200, 1, bobPos, light: 3);

            Assert.DoesNotThrow(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos)),
                "front row to facing front row is the cross-zone path");

            var backRow = Place(s, 101, 0, new LedgePosition(0, 1));
            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, backRow, bobPos)),
                "v10: a card two rows behind its own relative front has no cross-zone reach at range 1");
        }

        [Test]
        public void Fight_below_the_threshold_accumulates_dark_and_spares_the_target()
        {
            var s = Setup(out var alicePos, out var bobPos);
            var attacker = Place(s, 100, 0, alicePos);
            Place(s, 200, 1, bobPos, light: 3);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos));

            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(200)));
            Assert.AreEqual(1, s.DarkCountAt(bobPos));
        }

        [Test]
        public void Fight_costs_one_Down_on_the_acting_card()
        {
            var s = Setup(out var alicePos, out var bobPos);
            var attacker = Place(s, 100, 0, alicePos);
            Place(s, 200, 1, bobPos, light: 5);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos));

            Assert.AreEqual(
                LedgeOrientation.FaceUpSideRight,
                s.GetCardState(attacker).Orientation,
                "Standing attacker must be kneeling after one Fight");
        }

        [Test]
        public void Fight_does_not_move_the_acting_card()
        {
            // Down is not Out — the attacker's position is untouched.
            var s = Setup(out var alicePos, out var bobPos);
            var attacker = Place(s, 100, 0, alicePos);
            Place(s, 200, 1, bobPos, light: 5);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos));

            Assert.AreEqual(alicePos, s.GetCardState(attacker).Position);
        }

        [Test]
        public void An_unconscious_card_cannot_Fight()
        {
            var s = Setup(out var alicePos, out var bobPos);
            var attacker = Place(s, 100, 0, alicePos, o: LedgeOrientation.FaceDownUpright);
            Place(s, 200, 1, bobPos, light: 1);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos)));
            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(200)),
                "A rejected Fight must leave the target untouched");
        }

        [Test]
        public void A_player_cannot_Fight_with_a_card_they_do_not_own()
        {
            var s = Setup(out var alicePos, out var bobPos);
            Place(s, 100, 0, alicePos);
            var bobsCard = Place(s, 200, 1, bobPos, light: 5);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, bobsCard, alicePos)));
        }

        [Test]
        public void Fight_requires_an_attacker_that_is_on_the_grid()
        {
            var s = Setup(out _, out var bobPos);
            Place(s, 200, 1, bobPos, light: 1);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, new LedgeCardId(999), bobPos)));
        }

        [Test]
        public void Fight_requires_an_occupied_target_space()
        {
            var s = Setup(out var alicePos, out _);
            var attacker = Place(s, 100, 0, alicePos);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, new LedgePosition(1, 0))));
        }

        [Test]
        public void Fight_is_illegal_during_CardPlacement()
        {
            var s = Setup(out var alicePos, out var bobPos);
            var attacker = Place(s, 100, 0, alicePos);
            Place(s, 200, 1, bobPos, light: 1);
            s.SetTurnStep(LedgeTurnStep.CardPlacement);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos)));
        }

        [Test]
        public void Fight_is_illegal_during_EnergyPlacement()
        {
            // CP003 allowed this; CP004 decision #3 moved Fight to its own
            // phase after energy placement.
            var s = Setup(out var alicePos, out var bobPos);
            var attacker = Place(s, 100, 0, alicePos);
            Place(s, 200, 1, bobPos, light: 1);
            s.SetTurnStep(LedgeTurnStep.EnergyPlacement);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos)));
        }

        // ---- price (CP004 decision #2: Down is the only cost) ----

        [Test]
        public void Fight_consumes_no_Light_or_Dark_energy_budget()
        {
            var s = Setup(out var alicePos, out var bobPos);
            s.GrantEnergyBudget(2, 2);
            var attacker = Place(s, 100, 0, alicePos);
            Place(s, 200, 1, bobPos, light: 5);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos));

            Assert.AreEqual(2, s.LightEnergyRemaining, "Down is the only price to Fight");
            Assert.AreEqual(2, s.DarkEnergyRemaining, "Down is the only price to Fight");
        }

        [Test]
        public void Fight_is_legal_with_a_fully_exhausted_energy_budget()
        {
            // Follows from Down-only pricing: an empty budget must not
            // block a Fight, or the cost would be energy in disguise.
            var s = Setup(out var alicePos, out var bobPos);
            s.GrantEnergyBudget(0, 0);
            var attacker = Place(s, 100, 0, alicePos);
            Place(s, 200, 1, bobPos, light: 1);

            Assert.DoesNotThrow(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos)));
            Assert.IsFalse(s.CardStates.ContainsKey(new LedgeCardId(200)));
        }

        [Test]
        public void Fight_rejects_an_action_from_the_inactive_player()
        {
            var s = Setup(out var alicePos, out var bobPos);
            Place(s, 100, 0, alicePos);
            var bobsCard = Place(s, 200, 1, bobPos);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(1, bobsCard, alicePos)));
        }

        [Test]
        public void Fight_destroying_a_core_wins_the_game()
        {
            var s = Setup(out var alicePos, out var bobPos);
            s.Players[0].CoreCardId = new LedgeCardId(100);
            s.Players[1].CoreCardId = new LedgeCardId(200);
            var attacker = Place(s, 100, 0, alicePos);
            Place(s, 200, 1, bobPos, light: 1);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos));

            Assert.IsTrue(s.IsGameOver);
            Assert.AreEqual(0, s.WinnerIndex);
        }

        // ---- scale-aware magnitude (CP003 decision #4) ----

        [Test]
        public void At_scale_three_one_counter_satisfies_a_1K_threshold()
        {
            // Starter Deck 1 is authored at Scale 3 (K-range): Embersprite
            // prints 1K Light. One dark counter is worth 1000 there, so a
            // single Fight kills it.
            var s = Setup(out var alicePos, out var bobPos);
            s.SetEncounterScale(3);
            var attacker = Place(s, 100, 0, alicePos, dark: 1000);   // one counter at Scale 3
            Place(s, 200, 1, bobPos, light: 1000);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos));

            Assert.IsFalse(s.CardStates.ContainsKey(new LedgeCardId(200)),
                "1 counter x 10^3 = 1000 must meet a 1000 Light threshold");
        }

        [Test]
        public void At_scale_three_a_2K_threshold_survives_one_counter()
        {
            // Wild Grove / Ashfang Brute print 2K Light.
            var s = Setup(out var alicePos, out var bobPos);
            s.SetEncounterScale(3);
            var attacker = Place(s, 100, 0, alicePos, dark: 1000);   // one counter at Scale 3
            Place(s, 200, 1, bobPos, light: 2000);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos));

            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(200)));
            Assert.AreEqual(1, s.DarkCountAt(bobPos));
        }

        [Test]
        public void At_scale_zero_a_1K_threshold_is_untouched_by_one_counter()
        {
            // Regression guard: the scale multiplier must not leak into
            // scale-0 games, where 1 counter is worth 1.
            var s = Setup(out var alicePos, out var bobPos);
            var attacker = Place(s, 100, 0, alicePos);
            Place(s, 200, 1, bobPos, light: 1000);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos));

            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(200)));
        }
    }
}
