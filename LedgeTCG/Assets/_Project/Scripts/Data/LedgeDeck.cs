using System.Collections.Generic;
using UnityEngine;

namespace Magi.LedgeTCG
{
    /// An ordered list of LedgeCard assets that make up a starting
    /// deck. M3 uses 1-card decks; later milestones relax that.
    [CreateAssetMenu(fileName = "Deck", menuName = "LedgeTCG/Deck")]
    public sealed class LedgeDeck : ScriptableObject
    {
        public string displayName;
        public List<LedgeCard> cards = new();
    }
}
