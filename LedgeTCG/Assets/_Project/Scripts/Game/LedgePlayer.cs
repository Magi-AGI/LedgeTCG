using System;
using System.Collections.Generic;

namespace Magi.LedgeTCG
{
    [Serializable]
    public sealed class LedgePlayer
    {
        public int Index { get; }
        public string DisplayName { get; set; }
        public List<LedgeCardId> Deck { get; } = new();
        public List<LedgeCardId> Hand { get; } = new();
        public List<LedgeCardId> Discard { get; } = new();
        public LedgeCardId? CoreCardId { get; set; }

        /// Marks this player as a Neutral controller (CP004 decision #1).
        /// Cards controlled by a neutral player are neither allies nor
        /// enemies of anyone: they can always be fought, and they do not
        /// count as allies even of each other. Defaults to false so every
        /// existing caller keeps the ordinary two-player semantics.
        public bool IsNeutral { get; set; }

        public LedgePlayer(int index, string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                throw new ArgumentException("displayName required", nameof(displayName));
            Index = index;
            DisplayName = displayName;
        }
    }
}
