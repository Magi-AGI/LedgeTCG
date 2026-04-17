using System;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeRulesPlayCardTests
    {
        private static LedgeGameState TwoPlayerStateWithHands()
        {
            var s = new LedgeGameState();
            var alice = new LedgePlayer(0, "Alice");
            alice.Hand.Add(new LedgeCardId(100));
            var bob = new LedgePlayer(1, "Bob");
            bob.Hand.Add(new LedgeCardId(200));
            s.AddPlayer(alice);
            s.AddPlayer(bob);
            s.AddZone(new LedgeZone(0, ownerIndex: 0, width: 3, height: 3));
            s.AddZone(new LedgeZone(1, ownerIndex: 1, width: 3, height: 3));
            return s;
        }

        [Test]
        public void PlayCard_places_face_down_and_removes_from_hand()
        {
            var s = TwoPlayerStateWithHands();
            var action = new LedgePlayCardAction(
                playerIndex: 0,
                cardId: new LedgeCardId(100),
                targetPosition: new LedgePosition(0, 4));
            LedgeRules.Apply(s, action);

            Assert.IsTrue(s.TryGetCardState(new LedgeCardId(100), out var cardState));
            Assert.AreEqual(LedgeOrientation.FaceDownUpright, cardState.Orientation);
            Assert.AreEqual(new LedgePosition(0, 4), cardState.Position);
            Assert.IsTrue(cardState.Orientation.IsFaceDown());
            Assert.IsFalse(s.ActivePlayer.Hand.Contains(new LedgeCardId(100)));

            var space = s.GetSpaceAt(new LedgePosition(0, 4));
            Assert.IsTrue(space.IsOccupied);
            Assert.AreEqual(new LedgeCardId(100), space.Cards[0]);
        }

        [Test]
        public void PlayCard_rejected_during_EnergyPlacement()
        {
            var s = TwoPlayerStateWithHands();
            LedgeRules.Apply(s, new LedgePassAction(0));
            Assert.AreEqual(LedgeTurnStep.EnergyPlacement, s.TurnStep);

            Assert.Throws<InvalidOperationException>(() =>
                LedgeRules.Apply(s, new LedgePlayCardAction(
                    0, new LedgeCardId(100), new LedgePosition(0, 0))));
            Assert.IsTrue(s.ActivePlayer.Hand.Contains(new LedgeCardId(100)));
        }

        [Test]
        public void PlayCard_rejected_when_card_not_in_hand()
        {
            var s = TwoPlayerStateWithHands();
            Assert.Throws<InvalidOperationException>(() =>
                LedgeRules.Apply(s, new LedgePlayCardAction(
                    0, new LedgeCardId(999), new LedgePosition(0, 0))));
        }

        [Test]
        public void PlayCard_rejected_into_opponent_zone()
        {
            var s = TwoPlayerStateWithHands();
            Assert.Throws<InvalidOperationException>(() =>
                LedgeRules.Apply(s, new LedgePlayCardAction(
                    0, new LedgeCardId(100), new LedgePosition(1, 0))));
            Assert.IsTrue(s.ActivePlayer.Hand.Contains(new LedgeCardId(100)));
        }

        [Test]
        public void PlayCard_rejected_when_target_space_occupied()
        {
            var s = TwoPlayerStateWithHands();
            LedgeRules.Apply(s, new LedgePlayCardAction(
                0, new LedgeCardId(100), new LedgePosition(0, 0)));
            // Rotate back so Alice is active again with another card in hand.
            s.ActivePlayer.Hand.Add(new LedgeCardId(101));

            Assert.Throws<InvalidOperationException>(() =>
                LedgeRules.Apply(s, new LedgePlayCardAction(
                    0, new LedgeCardId(101), new LedgePosition(0, 0))));
        }

        [Test]
        public void PlayCard_does_not_auto_advance_step()
        {
            var s = TwoPlayerStateWithHands();
            LedgeRules.Apply(s, new LedgePlayCardAction(
                0, new LedgeCardId(100), new LedgePosition(0, 0)));
            Assert.AreEqual(LedgeTurnStep.CardPlacement, s.TurnStep);
            Assert.AreEqual(0, s.ActivePlayerIndex);
        }
    }
}
