using System;

namespace Magi.LedgeTCG
{
    [Serializable]
    public sealed class LedgeZone
    {
        public int Index { get; }
        public int OwnerIndex { get; }
        public LedgeHexGrid Grid { get; }

        public LedgeZone(int index, int ownerIndex, int width, int height)
        {
            if (index < 0) throw new ArgumentOutOfRangeException(nameof(index));
            if (ownerIndex < 0) throw new ArgumentOutOfRangeException(nameof(ownerIndex));
            Index = index;
            OwnerIndex = ownerIndex;
            Grid = new LedgeHexGrid(width, height);
        }
    }
}
