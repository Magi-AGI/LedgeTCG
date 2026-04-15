using System;

namespace Magi.LedgeTCG
{
    [Serializable]
    public readonly struct LedgePosition : IEquatable<LedgePosition>
    {
        public readonly int ZoneId;
        public readonly int SpaceId;

        public LedgePosition(int zoneId, int spaceId)
        {
            ZoneId = zoneId;
            SpaceId = spaceId;
        }

        public bool Equals(LedgePosition other) => ZoneId == other.ZoneId && SpaceId == other.SpaceId;
        public override bool Equals(object obj) => obj is LedgePosition other && Equals(other);
        public override int GetHashCode() => unchecked((ZoneId * 397) ^ SpaceId);
        public override string ToString() => $"Zone{ZoneId}.Space{SpaceId}";

        public static bool operator ==(LedgePosition a, LedgePosition b) => a.Equals(b);
        public static bool operator !=(LedgePosition a, LedgePosition b) => !a.Equals(b);
    }
}
