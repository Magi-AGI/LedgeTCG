using System;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeGameStateTests
    {
        private static LedgeGameState TwoPlayerState()
        {
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, ownerIndex: 0, width: 3, height: 3));
            s.AddZone(new LedgeZone(1, ownerIndex: 1, width: 3, height: 3));
            return s;
        }

        [Test]
        public void New_state_is_empty_with_turn_zero()
        {
            var s = new LedgeGameState();
            Assert.IsEmpty(s.Players);
            Assert.IsEmpty(s.Zones);
            Assert.IsEmpty(s.CardStates);
            Assert.AreEqual(0, s.TurnNumber);
            Assert.AreEqual(0, s.ActivePlayerIndex);
        }

        [Test]
        public void AddPlayer_enforces_contiguous_index()
        {
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            Assert.Throws<InvalidOperationException>(
                () => s.AddPlayer(new LedgePlayer(2, "Skipped")));
        }

        [Test]
        public void AddZone_enforces_contiguous_index()
        {
            var s = new LedgeGameState();
            Assert.Throws<InvalidOperationException>(
                () => s.AddZone(new LedgeZone(1, 0, 3, 3)));
        }

        [Test]
        public void ActivePlayer_returns_player_at_active_index()
        {
            var s = TwoPlayerState();
            Assert.AreEqual("Alice", s.ActivePlayer.DisplayName);
            s.SetActivePlayer(1);
            Assert.AreEqual("Bob", s.ActivePlayer.DisplayName);
        }

        [Test]
        public void ZoneOf_returns_zone_by_owner()
        {
            var s = TwoPlayerState();
            Assert.AreEqual(0, s.ZoneOf(0).Index);
            Assert.AreEqual(1, s.ZoneOf(1).Index);
        }

        [Test]
        public void ZoneOf_throws_when_no_match()
        {
            var s = TwoPlayerState();
            Assert.Throws<InvalidOperationException>(() => s.ZoneOf(99));
        }

        [Test]
        public void AdvanceTurn_rotates_active_player_and_increments_on_wrap()
        {
            var s = TwoPlayerState();
            Assert.AreEqual(0, s.TurnNumber);
            s.AdvanceTurn();
            Assert.AreEqual(1, s.ActivePlayerIndex);
            Assert.AreEqual(0, s.TurnNumber);
            s.AdvanceTurn();
            Assert.AreEqual(0, s.ActivePlayerIndex);
            Assert.AreEqual(1, s.TurnNumber);
        }

        [Test]
        public void AdvanceTurn_without_players_throws()
        {
            var s = new LedgeGameState();
            Assert.Throws<InvalidOperationException>(() => s.AdvanceTurn());
        }

        [Test]
        public void RegisterCardOnGrid_adds_to_registry()
        {
            var s = TwoPlayerState();
            var card = new LedgeCardState(
                new LedgeCardId(5), LedgeOrientation.FaceDownUpright,
                new LedgePosition(0, 4), stackIndex: 0);
            s.RegisterCardOnGrid(card);
            Assert.IsTrue(s.TryGetCardState(new LedgeCardId(5), out var got));
            Assert.AreSame(card, got);
        }

        [Test]
        public void RegisterCardOnGrid_rejects_duplicate_id()
        {
            var s = TwoPlayerState();
            var card = new LedgeCardState(
                new LedgeCardId(5), LedgeOrientation.FaceDownUpright,
                new LedgePosition(0, 4), 0);
            s.RegisterCardOnGrid(card);
            Assert.Throws<InvalidOperationException>(() => s.RegisterCardOnGrid(card));
        }

        [Test]
        public void UnregisterCardFromGrid_removes_state()
        {
            var s = TwoPlayerState();
            var id = new LedgeCardId(9);
            s.RegisterCardOnGrid(new LedgeCardState(
                id, LedgeOrientation.FaceUpUpright, new LedgePosition(0, 0), 0));
            Assert.IsTrue(s.UnregisterCardFromGrid(id));
            Assert.IsFalse(s.TryGetCardState(id, out _));
            Assert.IsFalse(s.UnregisterCardFromGrid(id));
        }

        [Test]
        public void SetActivePlayer_validates_range()
        {
            var s = TwoPlayerState();
            Assert.Throws<ArgumentOutOfRangeException>(() => s.SetActivePlayer(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.SetActivePlayer(2));
        }
    }
}
