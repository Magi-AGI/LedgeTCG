using UnityEngine;

namespace Magi.LedgeTCG
{
    /// Pure layout math for LedgeHexGrid's pointy-top odd-r offset (brick layout).
    /// Returns 2D plane coordinates; callers choose how to map (XZ tabletop,
    /// XY upright panel, etc.) and apply any world transform.
    public static class LedgeHexLayout
    {
        private static readonly float Sqrt3 = Mathf.Sqrt(3f);

        /// Plane-space center of the hex at (column, row) with the given
        /// circumradius hexSize. x runs along columns, y along rows.
        public static Vector2 GetHexCenter(int column, int row, float hexSize)
        {
            float rowOffset = (row & 1) == 1 ? 0.5f * Sqrt3 * hexSize : 0f;
            float x = column * Sqrt3 * hexSize + rowOffset;
            float y = row * 1.5f * hexSize;
            return new Vector2(x, y);
        }

        /// Z-ladder offset for a card at stackIndex (0 = bottom). Energy
        /// tokens land above the full stack — use GetStackHeight for that.
        public static float GetStackOffset(int stackIndex, float cardThickness) =>
            stackIndex * cardThickness;

        /// Total vertical reach of a card stack. Use this to place energy
        /// tokens (or any other over-stack glyph) above the topmost card.
        public static float GetStackHeight(int cardCount, float cardThickness) =>
            cardCount * cardThickness;
    }
}
