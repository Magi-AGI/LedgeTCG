using Magi.LedgeBoardGame.Models;

namespace Magi.LedgeTCG
{
    public sealed class LedgeHexSpace
    {
        public int Id { get; }
        public int Column { get; }
        public int Row { get; }
        public TokenStack Energy { get; }
        public LedgeCardStack Cards { get; }

        public LedgeHexSpace(int id, int column, int row)
        {
            Id = id;
            Column = column;
            Row = row;
            Energy = new TokenStack();
            Cards = new LedgeCardStack();
        }

        public bool IsOccupied => !Cards.IsEmpty;
    }
}
