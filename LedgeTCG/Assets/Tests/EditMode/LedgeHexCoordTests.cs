using System;
using Magi.LedgeTCG.Board;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeHexCoordTests
    {
        [Test]
        public void Invalid_Has_IsValid_False_And_IsOnBoard_False()
        {
            var coord = LedgeHexCoord.Invalid;
            Assert.IsFalse(coord.IsValid);
            Assert.IsFalse(coord.IsOnBoard);
            Assert.IsFalse(coord.IsOffBoard);
        }

        [Test]
        public void OffBoard_Is_Valid_But_Not_OnBoard()
        {
            var coord = LedgeHexCoord.OffBoard;
            Assert.IsTrue(coord.IsValid);
            Assert.IsFalse(coord.IsOnBoard);
            Assert.IsTrue(coord.IsOffBoard);
        }

        [Test]
        public void Invalid_And_OffBoard_Are_Distinct()
        {
            Assert.AreNotEqual(LedgeHexCoord.Invalid, LedgeHexCoord.OffBoard);
            Assert.IsTrue(LedgeHexCoord.Invalid != LedgeHexCoord.OffBoard);
        }

        [Test]
        public void At_ZeroZero_Is_OnBoard()
        {
            var coord = LedgeHexCoord.At(0, 0);
            Assert.IsTrue(coord.IsOnBoard);
            Assert.AreEqual(0, coord.BoardId);
            Assert.AreEqual(0, coord.SpaceId);
        }

        [Test]
        public void At_LastSpace_Is_OnBoard()
        {
            var coord = LedgeHexCoord.At(3, LedgeHexCoord.SpacesPerBoard - 1);
            Assert.IsTrue(coord.IsOnBoard);
            Assert.AreEqual(3, coord.BoardId);
            Assert.AreEqual(LedgeHexCoord.SpacesPerBoard - 1, coord.SpaceId);
        }

        [Test]
        public void At_Rejects_Negative_SpaceId()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => LedgeHexCoord.At(0, -1));
        }

        [Test]
        public void At_Rejects_SpaceId_At_Board_Size()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => LedgeHexCoord.At(0, LedgeHexCoord.SpacesPerBoard));
        }

        [Test]
        public void At_Rejects_Negative_BoardId()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => LedgeHexCoord.At(-1, 0));
        }

        [Test]
        public void At_Rejects_BoardId_Above_Byte_Max()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => LedgeHexCoord.At(256, 0));
        }

        [Test]
        public void Same_Coords_Are_Equal()
        {
            var a = LedgeHexCoord.At(2, 17);
            var b = LedgeHexCoord.At(2, 17);
            Assert.AreEqual(a, b);
            Assert.IsTrue(a == b);
            Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
        }

        [Test]
        public void Different_BoardId_Breaks_Equality()
        {
            var a = LedgeHexCoord.At(0, 5);
            var b = LedgeHexCoord.At(1, 5);
            Assert.AreNotEqual(a, b);
            Assert.IsTrue(a != b);
        }

        [Test]
        public void Different_SpaceId_Breaks_Equality()
        {
            var a = LedgeHexCoord.At(0, 5);
            var b = LedgeHexCoord.At(0, 6);
            Assert.AreNotEqual(a, b);
        }

        [Test]
        public void ToString_Distinguishes_Sentinels_From_OnBoard()
        {
            Assert.AreEqual("LedgeHexCoord.Invalid", LedgeHexCoord.Invalid.ToString());
            Assert.AreEqual("LedgeHexCoord.OffBoard", LedgeHexCoord.OffBoard.ToString());
            Assert.AreEqual("LedgeHexCoord(B2:S7)", LedgeHexCoord.At(2, 7).ToString());
        }
    }
}
