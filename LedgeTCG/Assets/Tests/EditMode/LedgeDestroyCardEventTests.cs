using Magi.LedgeBoardGame.Models;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// Unit coverage for the queued LedgeDestroyCardEvent. The rules
    /// engine enqueues one per breached card during threshold resolution
    /// and drains at end of Apply; this file exercises the event's
    /// Execute semantics directly so re-validation behavior is pinned
    /// independently of the breach-flow tests in LedgeRulesDestructionTests.
    public class LedgeDestroyCardEventTests
    {
        private static LedgeGameState TwoPlayerState()
        {
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            return s;
        }

        [Test]
        public void Execute_removes_card_from_grid_and_adds_to_owner_discard()
        {
            var s = TwoPlayerState();
            var id = new LedgeCardId(100);
            s.PlaceCard(new LedgeCardState(
                id, ownerIndex: 0, LedgeOrientation.FaceUpUpright,
                new LedgePosition(0, 4), stackIndex: 0, light: 1));

            new LedgeDestroyCardEvent(id).Execute(s);

            Assert.IsFalse(s.CardStates.ContainsKey(id));
            Assert.Contains(id, s.Players[0].Discard);
            Assert.IsEmpty(s.Players[1].Discard);
        }

        [Test]
        public void Execute_routes_to_card_owner_not_zone_owner()
        {
            // Alice's card sitting on Bob's zone. Destroy routes to
            // Alice's discard — ownership, not zone, drives routing.
            var s = TwoPlayerState();
            var id = new LedgeCardId(100);
            s.PlaceCard(new LedgeCardState(
                id, ownerIndex: 0, LedgeOrientation.FaceUpUpright,
                new LedgePosition(1, 4), stackIndex: 0, light: 1));

            new LedgeDestroyCardEvent(id).Execute(s);

            Assert.Contains(id, s.Players[0].Discard);
            Assert.IsEmpty(s.Players[1].Discard);
        }

        [Test]
        public void Execute_on_already_removed_card_is_silent_noop()
        {
            // Two destroy events enqueued for the same id; the first one
            // removes the card, the second sees a stale target and must
            // not throw or add a duplicate to discard.
            var s = TwoPlayerState();
            var id = new LedgeCardId(100);
            s.PlaceCard(new LedgeCardState(
                id, ownerIndex: 0, LedgeOrientation.FaceUpUpright,
                new LedgePosition(0, 4), stackIndex: 0, light: 1));

            new LedgeDestroyCardEvent(id).Execute(s);
            Assert.DoesNotThrow(() => new LedgeDestroyCardEvent(id).Execute(s));

            Assert.AreEqual(1, s.Players[0].Discard.Count);
        }

        [Test]
        public void Execute_on_unknown_card_is_silent_noop()
        {
            var s = TwoPlayerState();
            Assert.DoesNotThrow(() =>
                new LedgeDestroyCardEvent(new LedgeCardId(999)).Execute(s));
            Assert.IsEmpty(s.Players[0].Discard);
            Assert.IsEmpty(s.Players[1].Discard);
        }
    }
}
