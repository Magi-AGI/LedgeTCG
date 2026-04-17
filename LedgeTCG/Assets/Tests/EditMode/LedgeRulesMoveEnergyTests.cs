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

            var stack = s.GetSpaceAt(new LedgePosition(0, 4)).Energy;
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

            var stack = s.GetSpaceAt(new LedgePosition(0, 4)).Energy;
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
    }
}
