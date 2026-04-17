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

        private static LedgeCardState Card(int id, int zoneId, int spaceId) =>
            new LedgeCardState(
                new LedgeCardId(id),
                ownerIndex: 0,
                LedgeOrientation.FaceUpUpright,
                new LedgePosition(zoneId, spaceId),
                stackIndex: 0);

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
        public void AddZone_rejects_duplicate_owner_index()
        {
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddZone(new LedgeZone(0, ownerIndex: 0, width: 3, height: 3));
            Assert.Throws<InvalidOperationException>(
                () => s.AddZone(new LedgeZone(1, ownerIndex: 0, width: 3, height: 3)));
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
        public void SetActivePlayer_validates_range()
        {
            var s = TwoPlayerState();
            Assert.Throws<ArgumentOutOfRangeException>(() => s.SetActivePlayer(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.SetActivePlayer(2));
        }

        [Test]
        public void GetSpaceAt_resolves_zone_and_space()
        {
            var s = TwoPlayerState();
            var space = s.GetSpaceAt(new LedgePosition(1, 4));
            Assert.AreEqual(4, space.Id);
        }

        [Test]
        public void GetSpaceAt_throws_on_unknown_zone()
        {
            var s = TwoPlayerState();
            Assert.Throws<InvalidOperationException>(
                () => s.GetSpaceAt(new LedgePosition(99, 0)));
        }

        [Test]
        public void GetSpaceAt_throws_on_out_of_range_space()
        {
            var s = TwoPlayerState();
            Assert.Throws<ArgumentOutOfRangeException>(
                () => s.GetSpaceAt(new LedgePosition(0, 100)));
        }

        [Test]
        public void PlaceCard_registers_and_pushes_onto_space_stack()
        {
            var s = TwoPlayerState();
            var card = Card(id: 5, zoneId: 0, spaceId: 4);
            s.PlaceCard(card);

            Assert.IsTrue(s.TryGetCardState(new LedgeCardId(5), out var got));
            Assert.AreSame(card, got);
            var space = s.GetSpaceAt(new LedgePosition(0, 4));
            Assert.AreEqual(1, space.Cards.Count);
            Assert.AreEqual(new LedgeCardId(5), space.Cards[0]);
            Assert.AreEqual(0, card.StackIndex);
        }

        [Test]
        public void PlaceCard_default_top_stacks_onto_existing()
        {
            var s = TwoPlayerState();
            var bottom = Card(id: 1, zoneId: 0, spaceId: 4);
            var top = Card(id: 2, zoneId: 0, spaceId: 4);
            s.PlaceCard(bottom);
            s.PlaceCard(top);

            var space = s.GetSpaceAt(new LedgePosition(0, 4));
            Assert.AreEqual(2, space.Cards.Count);
            Assert.AreEqual(new LedgeCardId(1), space.Cards[0]);
            Assert.AreEqual(new LedgeCardId(2), space.Cards[1]);
            Assert.AreEqual(0, bottom.StackIndex);
            Assert.AreEqual(1, top.StackIndex);
        }

        [Test]
        public void PlaceCard_on_bottom_inserts_beneath_existing()
        {
            var s = TwoPlayerState();
            var above = Card(id: 1, zoneId: 0, spaceId: 4);
            var below = Card(id: 2, zoneId: 0, spaceId: 4);
            s.PlaceCard(above);
            s.PlaceCard(below, placeOnTop: false);

            var space = s.GetSpaceAt(new LedgePosition(0, 4));
            Assert.AreEqual(new LedgeCardId(2), space.Cards[0]);
            Assert.AreEqual(new LedgeCardId(1), space.Cards[1]);
            Assert.AreEqual(0, below.StackIndex);
            Assert.AreEqual(1, above.StackIndex);
        }

        [Test]
        public void PlaceCard_rejects_duplicate_id()
        {
            var s = TwoPlayerState();
            s.PlaceCard(Card(5, 0, 4));
            Assert.Throws<InvalidOperationException>(
                () => s.PlaceCard(Card(5, 0, 5)));
        }

        [Test]
        public void PlaceCard_rejects_unknown_position()
        {
            var s = TwoPlayerState();
            Assert.Throws<InvalidOperationException>(
                () => s.PlaceCard(Card(5, zoneId: 99, spaceId: 0)));
        }

        [Test]
        public void MoveCard_transfers_between_spaces_and_reindexes()
        {
            var s = TwoPlayerState();
            var lower = Card(id: 1, zoneId: 0, spaceId: 4);
            var upper = Card(id: 2, zoneId: 0, spaceId: 4);
            s.PlaceCard(lower);
            s.PlaceCard(upper);
            s.MoveCard(new LedgeCardId(1), new LedgePosition(1, 0));

            var oldSpace = s.GetSpaceAt(new LedgePosition(0, 4));
            var newSpace = s.GetSpaceAt(new LedgePosition(1, 0));
            Assert.AreEqual(1, oldSpace.Cards.Count);
            Assert.AreEqual(new LedgeCardId(2), oldSpace.Cards[0]);
            Assert.AreEqual(0, upper.StackIndex);
            Assert.AreEqual(1, newSpace.Cards.Count);
            Assert.AreEqual(new LedgeCardId(1), newSpace.Cards[0]);
            Assert.AreEqual(new LedgePosition(1, 0), lower.Position);
            Assert.AreEqual(0, lower.StackIndex);
        }

        [Test]
        public void MoveCard_onto_occupied_space_respects_placeOnTop_flag()
        {
            var s = TwoPlayerState();
            var resident = Card(id: 1, zoneId: 1, spaceId: 0);
            var mover = Card(id: 2, zoneId: 0, spaceId: 4);
            s.PlaceCard(resident);
            s.PlaceCard(mover);
            s.MoveCard(new LedgeCardId(2), new LedgePosition(1, 0), placeOnTop: false);

            var newSpace = s.GetSpaceAt(new LedgePosition(1, 0));
            Assert.AreEqual(new LedgeCardId(2), newSpace.Cards[0]);
            Assert.AreEqual(new LedgeCardId(1), newSpace.Cards[1]);
            Assert.AreEqual(0, mover.StackIndex);
            Assert.AreEqual(1, resident.StackIndex);
        }

        [Test]
        public void MoveCard_throws_when_id_not_registered()
        {
            var s = TwoPlayerState();
            Assert.Throws<InvalidOperationException>(
                () => s.MoveCard(new LedgeCardId(42), new LedgePosition(0, 0)));
        }

        [Test]
        public void RemoveCard_removes_from_dict_and_stack()
        {
            var s = TwoPlayerState();
            var id = new LedgeCardId(9);
            s.PlaceCard(Card(9, 0, 0));
            Assert.IsTrue(s.RemoveCard(id));

            Assert.IsFalse(s.TryGetCardState(id, out _));
            var space = s.GetSpaceAt(new LedgePosition(0, 0));
            Assert.AreEqual(0, space.Cards.Count);
            Assert.IsFalse(s.RemoveCard(id));
        }

        [Test]
        public void RemoveCard_reindexes_remaining_cards()
        {
            var s = TwoPlayerState();
            var bottom = Card(id: 1, zoneId: 0, spaceId: 4);
            var middle = Card(id: 2, zoneId: 0, spaceId: 4);
            var top = Card(id: 3, zoneId: 0, spaceId: 4);
            s.PlaceCard(bottom);
            s.PlaceCard(middle);
            s.PlaceCard(top);
            s.RemoveCard(new LedgeCardId(2));

            var space = s.GetSpaceAt(new LedgePosition(0, 4));
            Assert.AreEqual(2, space.Cards.Count);
            Assert.AreEqual(new LedgeCardId(1), space.Cards[0]);
            Assert.AreEqual(new LedgeCardId(3), space.Cards[1]);
            Assert.AreEqual(0, bottom.StackIndex);
            Assert.AreEqual(1, top.StackIndex);
        }
    }
}
