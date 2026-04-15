using System;

namespace Magi.LedgeTCG
{
    [Serializable]
    public readonly struct LedgeCardId : IEquatable<LedgeCardId>
    {
        public readonly int Value;

        public LedgeCardId(int value) { Value = value; }

        public bool Equals(LedgeCardId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is LedgeCardId other && Equals(other);
        public override int GetHashCode() => Value;
        public override string ToString() => $"Card#{Value}";

        public static bool operator ==(LedgeCardId a, LedgeCardId b) => a.Value == b.Value;
        public static bool operator !=(LedgeCardId a, LedgeCardId b) => a.Value != b.Value;
    }
}
