using System;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeRulesWinConditionTests
    {
        /// Seed both players with their core card already placed
        /// face-up on their own zone — matching the match-setup
        /// convention that the core starts in play.
        private static LedgeGameState StateWithCoresInPlay()
        {
            var s = new LedgeGameState();
            var alice = new LedgePlayer(0, "Alice") { CoreCardId = new LedgeCardId(100) };
            var bob = new LedgePlayer(1, "Bob") { CoreCardId = new LedgeCardId(200) };
            s.AddPlayer(alice);
            s.AddPlayer(bob);
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            s.PlaceCard(new LedgeCardState(
                new LedgeCardId(100),
                ownerIndex: 0,
                LedgeOrientation.FaceUpUpright,
                new LedgePosition(0, 4),
                stackIndex: 0));
            s.PlaceCard(new LedgeCardState(
                new LedgeCardId(200),
                ownerIndex: 1,
                LedgeOrientation.FaceUpUpright,
                new LedgePosition(1, 4),
                stackIndex: 0));
            return s;
        }

        [Test]
        public void No_winner_on_fresh_state_after_pass()
        {
            var s = StateWithCoresInPlay();
            LedgeRules.Apply(s, new LedgePassAction(0));
            Assert.IsFalse(s.IsGameOver);
            Assert.IsNull(s.WinnerIndex);
        }

        [Test]
        public void Both_cores_still_registered_means_no_winner()
        {
            var s = StateWithCoresInPlay();
            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(200)));
            LedgeRules.Apply(s, new LedgePassAction(0));
            Assert.IsFalse(s.IsGameOver);
        }

        [Test]
        public void Removing_a_players_core_card_triggers_opponent_win()
        {
            var s = StateWithCoresInPlay();
            // Simulate a future destroy effect by unregistering Alice's core.
            s.RemoveCard(new LedgeCardId(100));

            // The next action runs the win check.
            LedgeRules.Apply(s, new LedgePassAction(0));

            Assert.IsTrue(s.IsGameOver);
            Assert.AreEqual(1, s.WinnerIndex);
        }

        [Test]
        public void Actions_rejected_after_winner_declared()
        {
            var s = StateWithCoresInPlay();
            s.RemoveCard(new LedgeCardId(100));
            LedgeRules.Apply(s, new LedgePassAction(0));
            Assert.IsTrue(s.IsGameOver);

            Assert.Throws<InvalidOperationException>(() =>
                LedgeRules.Apply(s, new LedgePassAction(s.ActivePlayerIndex)));
        }

        [Test]
        public void No_CoreCardId_configured_means_no_winner_ever()
        {
            // Players with no CoreCardId opt out of the rule, so the
            // engine never stamps a winner even with empty boards.
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            LedgeRules.Apply(s, new LedgePassAction(0));
            LedgeRules.Apply(s, new LedgePassAction(0));
            Assert.IsFalse(s.IsGameOver);
        }

        [Test]
        public void SetWinner_validates_range()
        {
            var s = StateWithCoresInPlay();
            Assert.Throws<ArgumentOutOfRangeException>(() => s.SetWinner(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.SetWinner(2));
        }

        [Test]
        public void Core_in_hand_keeps_player_alive()
        {
            // Alice's core lives in her hand; Bob's core on the grid. The
            // win check must see Alice as alive (core reachable) and not
            // stamp a winner just because her core never hit the grid.
            var s = new LedgeGameState();
            var alice = new LedgePlayer(0, "Alice") { CoreCardId = new LedgeCardId(100) };
            var bob = new LedgePlayer(1, "Bob") { CoreCardId = new LedgeCardId(200) };
            alice.Hand.Add(new LedgeCardId(100));
            s.AddPlayer(alice);
            s.AddPlayer(bob);
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            s.PlaceCard(new LedgeCardState(
                new LedgeCardId(200),
                ownerIndex: 1,
                LedgeOrientation.FaceUpUpright,
                new LedgePosition(1, 4),
                stackIndex: 0));

            LedgeRules.Apply(s, new LedgePassAction(0));
            Assert.IsFalse(s.IsGameOver);
        }

        [Test]
        public void Core_in_deck_keeps_player_alive()
        {
            var s = new LedgeGameState();
            var alice = new LedgePlayer(0, "Alice") { CoreCardId = new LedgeCardId(100) };
            var bob = new LedgePlayer(1, "Bob") { CoreCardId = new LedgeCardId(200) };
            alice.Deck.Add(new LedgeCardId(100));
            s.AddPlayer(alice);
            s.AddPlayer(bob);
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            s.PlaceCard(new LedgeCardState(
                new LedgeCardId(200),
                ownerIndex: 1,
                LedgeOrientation.FaceUpUpright,
                new LedgePosition(1, 4),
                stackIndex: 0));

            LedgeRules.Apply(s, new LedgePassAction(0));
            Assert.IsFalse(s.IsGameOver);
        }

        [Test]
        public void Core_in_discard_counts_as_lost()
        {
            // Simulate a destroy effect that routed Alice's core into her
            // discard pile. The win check excludes Discard, so Bob wins.
            var s = StateWithCoresInPlay();
            s.RemoveCard(new LedgeCardId(100));
            s.Players[0].Discard.Add(new LedgeCardId(100));

            LedgeRules.Apply(s, new LedgePassAction(0));

            Assert.IsTrue(s.IsGameOver);
            Assert.AreEqual(1, s.WinnerIndex);
        }
    }
}
