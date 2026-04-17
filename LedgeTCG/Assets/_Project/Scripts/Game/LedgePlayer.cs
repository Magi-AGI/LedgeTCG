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

        public LedgePlayer(int index, string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                throw new ArgumentException("displayName required", nameof(displayName));
            Index = index;
            DisplayName = displayName;
        }
    }
}
