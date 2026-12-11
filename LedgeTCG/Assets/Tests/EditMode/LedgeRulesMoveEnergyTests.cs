using System;
using Magi.LedgeBoardGame.Models;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeRulesMoveEnergyTests
    {
        private static LedgeGameState StateWithAliceCardOnBoard()
        {
            var s = new LedgeGameState();
            var alice = new LedgePlayer(0, "Alice");
            alice.Hand.Add(new LedgeCardId(100));
            var bob = new LedgePlayer(1, "Bob");
            s.AddPlayer(alice);
            s.AddPlayer(bob);
            s.AddZone(new LedgeZone(0, ownerIndex: 0, width: 3, height: 3));
            s.AddZone(new LedgeZone(1, ownerIndex: 1, width: 3, height: 3));
            LedgeRules.Apply(s, new LedgePlayCardAction(
                0, new LedgeCardId(100), new LedgePosition(0, 4)));
            LedgeRules.Apply(s, new LedgePassAction(0));
            return s;
        }

        [Test]
        public void MoveEnergy_places_light_token_on_occupied_space()
        {
            var s = StateWithAliceCardOnBoard();
            LedgeRules.Apply(s, new LedgeMoveEnergyAction(
                0, Tone.Light, new LedgePosition(0, 4)));

            // v10: the token lands on the CARD standing there.
            var stack = s.TopCardEnergyAt(new LedgePosition(0, 4));
            Assert.AreEqual(1, stack.LightCount);
            Assert.AreEqual(0, stack.DarkCount);
            Assert.AreEqual(Tone.Light, stack.BottomTone);
        }

        [Test]
        public void MoveEnergy_second_dark_onto_single_light_clears_stack()
        {
            var s = StateWithAliceCardOnBoard();
            LedgeRules.Apply(s, new LedgeMoveEnergyAction(
                0, Tone.Light, new LedgePosition(0, 4)));
            LedgeRules.Apply(s, new LedgeMoveEnergyAction(
                0, Tone.Dark, new LedgePosition(0, 4)));

            var stack = s.TopCardEnergyAt(new LedgePosition(0, 4));
            Assert.IsTrue(stack.IsEmpty);
            Assert.IsNull(stack.BottomTone);
        }

        [Test]
        public void MoveEnergy_rejected_during_CardPlacement()
        {
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));

            Assert.Throws<InvalidOperationException>(() =>
                LedgeRules.Apply(s, new LedgeMoveEnergyAction(
                    0, Tone.Light, new LedgePosition(0, 0))));
        }

        [Test]
        public void MoveEnergy_rejected_on_empty_space()
        {
            var s = StateWithAliceCardOnBoard();
            // Space (0, 0) has no card; (0, 4) does.
            Assert.Throws<InvalidOperationException>(() =>
                LedgeRules.Apply(s, new LedgeMoveEnergyAction(
                    0, Tone.Light, new LedgePosition(0, 0))));
        }

        [Test]
        public void MoveEnergy_rejected_from_wrong_player()
        {
            var s = StateWithAliceCardOnBoard();
            Assert.Throws<InvalidOperationException>(() =>
                LedgeRules.Apply(s, new LedgeMoveEnergyAction(
                    1, Tone.Light, new LedgePosition(0, 4))));
        }

        [Test]
        public void MoveEnergy_rejected_when_targeting_opponents_zone()
        {
            // Alice (active) tries to place energy in Bob's zone 1.
            // Put a card on Bob's zone first so "empty-space" cannot be
            // the rejection reason — zone-ownership must fire first.
            var s = StateWithAliceCardOnBoard();
            s.PlaceCard(new LedgeCardState(
                new LedgeCardId(200),
                ownerIndex: 1,
                LedgeOrientation.FaceUpUpright,
                new LedgePosition(1, 4),
                stackIndex: 0));

            Assert.Throws<InvalidOperationException>(() =>
                LedgeRules.Apply(s, new LedgeMoveEnergyAction(
                    0, Tone.Light, new LedgePosition(1, 4))));
        }

        [Test]
        public void MoveEnergy_rejected_when_light_budget_exhausted()
        {
            var s = StateWithAliceCardOnBoard();
            LedgeRules.Apply(s, new LedgeMoveEnergyAction(
                0, Tone.Light, new LedgePosition(0, 4)));

            Assert.AreEqual(0, s.LightEnergyRemaining);
            Assert.Throws<InvalidOperationException>(() =>
                LedgeRules.Apply(s, new LedgeMoveEnergyAction(
                    0, Tone.Light, new LedgePosition(0, 4))));
        }

        [Test]
        public void MoveEnergy_rejected_when_dark_budget_exhausted()
        {
            var s = StateWithAliceCardOnBoard();
            LedgeRules.Apply(s, new LedgeMoveEnergyAction(
                0, Tone.Dark, new LedgePosition(0, 4)));

            Assert.AreEqual(0, s.DarkEnergyRemaining);
            Assert.Throws<InvalidOperationException>(() =>
                LedgeRules.Apply(s, new LedgeMoveEnergyAction(
                    0, Tone.Dark, new LedgePosition(0, 4))));
        }

        [Test]
        public void Energy_budget_is_zero_during_CardPlacement()
        {
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));

            Assert.AreEqual(LedgeTurnStep.CardPlacement, s.TurnStep);
            Assert.AreEqual(0, s.LightEnergyRemaining);
            Assert.AreEqual(0, s.DarkEnergyRemaining);
        }

        [Test]
        public void Energy_budget_is_granted_on_transition_to_EnergyPlacement()
        {
            var s = StateWithAliceCardOnBoard(); // already passed into EP
            Assert.AreEqual(LedgeTurnStep.EnergyPlacement, s.TurnStep);
            Assert.AreEqual(1, s.LightEnergyRemaining);
            Assert.AreEqual(1, s.DarkEnergyRemaining);
        }

        [Test]
        public void Energy_budget_is_cleared_on_transition_back_to_CardPlacement()
        {
            var s = StateWithAliceCardOnBoard();
            // Pass out of EP → Execution, then out of Execution → the next
            // player's CardPlacement. Budget is zero from Execution onward.
            LedgeRules.Apply(s, new LedgePassAction(0));
            Assert.AreEqual(LedgeTurnStep.Execution, s.TurnStep);
            Assert.AreEqual(0, s.LightEnergyRemaining);
            Assert.AreEqual(0, s.DarkEnergyRemaining);

            LedgeRules.Apply(s, new LedgePassAction(0));
            Assert.AreEqual(LedgeTurnStep.CardPlacement, s.TurnStep);
            Assert.AreEqual(0, s.LightEnergyRemaining);
            Assert.AreEqual(0, s.DarkEnergyRemaining);
        }

        [Test]
        public void Energy_budget_resets_on_each_EnergyPlacement_step()
        {
            // Full turn for Alice, then full turn for Bob — Bob's EP step
            // must receive a fresh (1,1) budget regardless of Alice's spend.
            var s = StateWithAliceCardOnBoard();
            LedgeRules.Apply(s, new LedgeMoveEnergyAction(
                0, Tone.Light, new LedgePosition(0, 4)));
            LedgeRules.Apply(s, new LedgeMoveEnergyAction(
                0, Tone.Dark, new LedgePosition(0, 4)));
            LedgeRules.Apply(s, new LedgePassAction(0)); // EP → Execution
            LedgeRules.Apply(s, new LedgePassAction(0)); // Execution → Bob's CP

            // Bob plays a card into his zone, passes to EP.
            s.ActivePlayer.Hand.Add(new LedgeCardId(201));
            LedgeRules.Apply(s, new LedgePlayCardAction(
                1, new LedgeCardId(201), new LedgePosition(1, 4)));
            LedgeRules.Apply(s, new LedgePassAction(1));

            Assert.AreEqual(1, s.LightEnergyRemaining);
            Assert.AreEqual(1, s.DarkEnergyRemaining);
        }
    }
}
