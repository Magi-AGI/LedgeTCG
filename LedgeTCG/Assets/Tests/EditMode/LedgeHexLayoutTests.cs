using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeHexLayoutTests
    {
        private const float Eps = 1e-5f;

        [Test]
        public void Origin_is_zero_for_any_hex_size()
        {
            var center = LedgeHexLayout.GetHexCenter(0, 0, 1.23f);
            Assert.AreEqual(0f, center.x, Eps);
            Assert.AreEqual(0f, center.y, Eps);
        }

        [Test]
        public void Even_row_columns_are_sqrt3_apart()
        {
            var a = LedgeHexLayout.GetHexCenter(0, 0, 1f);
            var b = LedgeHexLayout.GetHexCenter(1, 0, 1f);
            Assert.AreEqual(Mathf.Sqrt(3f), b.x - a.x, Eps);
            Assert.AreEqual(0f, b.y - a.y, Eps);
        }

        [Test]
        public void Odd_rows_shift_right_by_half_hex_width()
        {
            var even = LedgeHexLayout.GetHexCenter(0, 0, 1f);
            var odd = LedgeHexLayout.GetHexCenter(0, 1, 1f);
            Assert.AreEqual(0.5f * Mathf.Sqrt(3f), odd.x - even.x, Eps);
            Assert.AreEqual(1.5f, odd.y - even.y, Eps);
        }

        [Test]
        public void Row_2_has_no_odd_row_offset()
        {
            var row0 = LedgeHexLayout.GetHexCenter(3, 0, 1f);
            var row2 = LedgeHexLayout.GetHexCenter(3, 2, 1f);
            Assert.AreEqual(row0.x, row2.x, Eps);
            Assert.AreEqual(3f, row2.y - row0.y, Eps);
        }

        [Test]
        public void Stack_offset_is_linear_in_index()
        {
            Assert.AreEqual(0f, LedgeHexLayout.GetStackOffset(0, 0.02f), Eps);
            Assert.AreEqual(0.02f, LedgeHexLayout.GetStackOffset(1, 0.02f), Eps);
            Assert.AreEqual(0.06f, LedgeHexLayout.GetStackOffset(3, 0.02f), Eps);
        }

        [Test]
        public void Stack_height_accumulates_all_cards()
        {
            Assert.AreEqual(0f, LedgeHexLayout.GetStackHeight(0, 0.02f), Eps);
            Assert.AreEqual(0.08f, LedgeHexLayout.GetStackHeight(4, 0.02f), Eps);
        }
    }
}
