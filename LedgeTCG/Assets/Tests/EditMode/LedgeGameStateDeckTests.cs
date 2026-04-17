using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// Coverage for M4.1 deck/hand/discard primitives on LedgeGameState:
    /// seeded shuffle determinism, Draw/TryDraw semantics, discard flow,
    /// and the "card exists in exactly one place" invariant.
    public class LedgeGameStateDeckTests
    {
        private static LedgeGameState BuildStateWithDeck(IEnumerable<int> deckValues)
        {
            var s = new LedgeGameState();
            var alice = new LedgePlayer(0, "Alice");
            foreach (var v in deckValues) alice.Deck.Add(new LedgeCardId(v));
            s.AddPlayer(alice);
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            return s;
        }

        private static int[] DeckValues(LedgeGameState s, int playerIndex) =>
            s.Players[playerIndex].Deck.Select(id => id.Value).ToArray();

        [Test]
        public void ShuffleDeck_preserves_card_set_and_count()
        {
            var s = BuildStateWithDeck(Enumerable.Range(1, 20));
            s.SetRngSeed(42);
            var before = DeckValues(s, 0).OrderBy(v => v).ToArray();

            s.ShuffleDeck(0);

            var after = DeckValues(s, 0).OrderBy(v => v).ToArray();
            CollectionAssert.AreEqual(before, after);
            Assert.AreEqual(20, s.Players[0].Deck.Count);
        }

        [Test]
        public void ShuffleDeck_with_same_seed_produces_same_order()
        {
            var a = BuildStateWithDeck(Enumerable.Range(1, 20));
            var b = BuildStateWithDeck(Enumerable.Range(1, 20));
            a.SetRngSeed(123);
            b.SetRngSeed(123);

            a.ShuffleDeck(0);
            b.ShuffleDeck(0);

            CollectionAssert.AreEqual(DeckValues(a, 0), DeckValues(b, 0));
        }

        [Test]
        public void ShuffleDeck_with_different_seeds_produces_different_order()
        {
            var a = BuildStateWithDeck(Enumerable.Range(1, 20));
            var b = BuildStateWithDeck(Enumerable.Range(1, 20));
            a.SetRngSeed(1);
            b.SetRngSeed(2);

            a.ShuffleDeck(0);
            b.ShuffleDeck(0);

            CollectionAssert.AreNotEqual(DeckValues(a, 0), DeckValues(b, 0));
        }

        [Test]
        public void DrawCard_moves_top_of_deck_to_end_of_hand()
        {
            var s = BuildStateWithDeck(new[] { 10, 20, 30 });
            s.Players[0].Hand.Add(new LedgeCardId(99));

            var drawn = s.DrawCard(0);

            Assert.AreEqual(new LedgeCardId(10), drawn);
            CollectionAssert.AreEqual(new[] { 20, 30 }, DeckValues(s, 0));
            CollectionAssert.AreEqual(
                new[] { 99, 10 },
                s.Players[0].Hand.Select(id => id.Value).ToArray());
        }

        [Test]
        public void DrawCard_from_empty_deck_throws()
        {
            var s = BuildStateWithDeck(Array.Empty<int>());
            Assert.Throws<InvalidOperationException>(() => s.DrawCard(0));
        }

        [Test]
        public void TryDrawCard_from_empty_deck_returns_false_and_leaves_hand_untouched()
        {
            var s = BuildStateWithDeck(Array.Empty<int>());
            s.Players[0].Hand.Add(new LedgeCardId(99));

            var ok = s.TryDrawCard(0, out var id);

            Assert.IsFalse(ok);
            Assert.AreEqual(default(LedgeCardId), id);
            Assert.AreEqual(1, s.Players[0].Hand.Count);
        }

        [Test]
        public void TryDrawCard_succeeds_when_deck_has_cards()
        {
            var s = BuildStateWithDeck(new[] { 7 });
            Assert.IsTrue(s.TryDrawCard(0, out var id));
            Assert.AreEqual(new LedgeCardId(7), id);
        }

        [Test]
        public void DrawCard_rejects_out_of_range_player()
        {
            var s = BuildStateWithDeck(new[] { 1 });
            Assert.Throws<ArgumentOutOfRangeException>(() => s.DrawCard(5));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.DrawCard(-1));
        }

        [Test]
        public void DiscardFromHand_moves_card_to_discard()
        {
            var s = BuildStateWithDeck(Array.Empty<int>());
            s.Players[0].Hand.Add(new LedgeCardId(5));
            s.Players[0].Hand.Add(new LedgeCardId(6));

            s.DiscardFromHand(0, new LedgeCardId(5));

            CollectionAssert.AreEqual(
                new[] { 6 }, s.Players[0].Hand.Select(i => i.Value).ToArray());
            CollectionAssert.AreEqual(
                new[] { 5 }, s.Players[0].Discard.Select(i => i.Value).ToArray());
        }

        [Test]
        public void DiscardFromHand_with_unknown_card_throws()
        {
            var s = BuildStateWithDeck(Array.Empty<int>());
            s.Players[0].Hand.Add(new LedgeCardId(1));
            Assert.Throws<InvalidOperationException>(
                () => s.DiscardFromHand(0, new LedgeCardId(999)));
        }

        [Test]
        public void Shuffle_then_draw_all_preserves_one_place_invariant()
        {
            var s = BuildStateWithDeck(Enumerable.Range(1, 10));
            s.SetRngSeed(7);
            s.ShuffleDeck(0);

            while (s.TryDrawCard(0, out _)) { }

            Assert.AreEqual(0, s.Players[0].Deck.Count);
            Assert.AreEqual(10, s.Players[0].Hand.Count);

            // No duplicates; every original id appears exactly once in the hand.
            var handSet = s.Players[0].Hand.Select(id => id.Value).ToHashSet();
            Assert.AreEqual(10, handSet.Count);
            for (int v = 1; v <= 10; v++) Assert.IsTrue(handSet.Contains(v));
        }

        [Test]
        public void Opening_draw_of_N_cards_empties_deck_top_N_into_hand()
        {
            var s = BuildStateWithDeck(new[] { 1, 2, 3, 4, 5 });
            for (int i = 0; i < 3; i++) s.DrawCard(0);

            CollectionAssert.AreEqual(new[] { 1, 2, 3 },
                s.Players[0].Hand.Select(id => id.Value).ToArray());
            CollectionAssert.AreEqual(new[] { 4, 5 }, DeckValues(s, 0));
        }

        [Test]
        public void SetRngSeed_replays_shuffle_after_reseeding()
        {
            var s = BuildStateWithDeck(Enumerable.Range(1, 10));
            s.SetRngSeed(99);
            s.ShuffleDeck(0);
            var firstOrder = DeckValues(s, 0);

            // Reset the deck and reseed — we should get the same order back.
            s.Players[0].Deck.Clear();
            for (int i = 1; i <= 10; i++) s.Players[0].Deck.Add(new LedgeCardId(i));
            s.SetRngSeed(99);
            s.ShuffleDeck(0);

            CollectionAssert.AreEqual(firstOrder, DeckValues(s, 0));
        }
    }
}
