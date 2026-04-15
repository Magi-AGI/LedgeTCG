using System;

namespace Magi.LedgeTCG.Board
{
    public readonly struct LedgeHexCoord : IEquatable<LedgeHexCoord>
    {
        public const int SpacesPerBoard = 49;

        private const sbyte InvalidSpaceId = -1;
        private const sbyte OffBoardSpaceId = -2;

        public readonly byte BoardId;
        public readonly sbyte SpaceId;

        public static readonly LedgeHexCoord Invalid = new LedgeHexCoord(0, InvalidSpaceId);
        public static readonly LedgeHexCoord OffBoard = new LedgeHexCoord(0, OffBoardSpaceId);

        private LedgeHexCoord(byte boardId, sbyte spaceId)
        {
            BoardId = boardId;
            SpaceId = spaceId;
        }

        public static LedgeHexCoord At(int boardId, int spaceId)
        {
            if (boardId < 0 || boardId > byte.MaxValue)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(boardId), boardId, "BoardId must fit in a byte.");
            }
            if (spaceId < 0 || spaceId >= SpacesPerBoard)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(spaceId), spaceId,
                    $"SpaceId must be in [0, {SpacesPerBoard}).");
            }
            return new LedgeHexCoord((byte)boardId, (sbyte)spaceId);
        }

        public bool IsOnBoard => SpaceId >= 0 && SpaceId < SpacesPerBoard;
        public bool IsValid => SpaceId != InvalidSpaceId;
        public bool IsOffBoard => SpaceId == OffBoardSpaceId;

        public bool Equals(LedgeHexCoord other)
            => BoardId == other.BoardId && SpaceId == other.SpaceId;

        public override bool Equals(object obj)
            => obj is LedgeHexCoord other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(BoardId, SpaceId);

        public static bool operator ==(LedgeHexCoord a, LedgeHexCoord b) => a.Equals(b);
        public static bool operator !=(LedgeHexCoord a, LedgeHexCoord b) => !a.Equals(b);

        public override string ToString()
        {
            if (SpaceId == InvalidSpaceId) return "LedgeHexCoord.Invalid";
            if (SpaceId == OffBoardSpaceId) return "LedgeHexCoord.OffBoard";
            return $"LedgeHexCoord(B{BoardId}:S{SpaceId})";
        }
    }
}
