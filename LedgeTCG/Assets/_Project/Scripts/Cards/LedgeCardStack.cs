using System;
using System.Collections.Generic;

namespace Magi.LedgeTCG
{
    public sealed class LedgeCardStack
    {
        private readonly List<LedgeCardId> cards = new();

        public int Count => cards.Count;
        public bool IsEmpty => cards.Count == 0;
        public IReadOnlyList<LedgeCardId> Cards => cards;

        public LedgeCardId this[int index] => cards[index];
        public LedgeCardId Bottom => cards[0];
        public LedgeCardId Top => cards[cards.Count - 1];

        public bool Contains(LedgeCardId card) => cards.Contains(card);

        public int IndexOf(LedgeCardId card)
        {
            for (int i = 0; i < cards.Count; i++)
                if (cards[i] == card) return i;
            return -1;
        }

        public void PlaceOnTop(LedgeCardId card)
        {
            if (Contains(card))
                throw new InvalidOperationException($"{card} already in stack");
            cards.Add(card);
        }

        public void PlaceOnBottom(LedgeCardId card)
        {
            if (Contains(card))
                throw new InvalidOperationException($"{card} already in stack");
            cards.Insert(0, card);
        }

        public void InsertAt(int index, LedgeCardId card)
        {
            if (Contains(card))
                throw new InvalidOperationException($"{card} already in stack");
            cards.Insert(index, card);
        }

        public bool Remove(LedgeCardId card) => cards.Remove(card);

        public bool IsOver(LedgeCardId a, LedgeCardId b)
        {
            int ia = IndexOf(a);
            int ib = IndexOf(b);
            if (ia < 0 || ib < 0)
                throw new InvalidOperationException("Both cards must be in the stack");
            return ia > ib;
        }

        public bool IsUnder(LedgeCardId a, LedgeCardId b) => IsOver(b, a);
    }
}
