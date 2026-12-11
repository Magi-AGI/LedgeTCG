namespace Magi.LedgeTCG
{
    /// One hex of a zone: its grid coordinates and the stack of cards on it.
    ///
    /// v10 (CP025): a hex no longer holds energy. Lake: "its energy should
    /// travel with it when a card moves" — the CARD is the board-game space,
    /// so each card carries its own TokenStack (LedgeCardState.Energy) and a
    /// hex only says which cards stand on it. Removing the hex's stack, rather
    /// than leaving an unused one, makes any code that still reached for
    /// "energy on the hex" fail to compile instead of silently reading a
    /// stack nothing writes.
    public sealed class LedgeHexSpace
    {
        public int Id { get; }
        public int Column { get; }
        public int Row { get; }
        public LedgeCardStack Cards { get; }

        public LedgeHexSpace(int id, int column, int row)
        {
            Id = id;
            Column = column;
            Row = row;
            Cards = new LedgeCardStack();
        }

        public bool IsOccupied => !Cards.IsEmpty;
    }
}
