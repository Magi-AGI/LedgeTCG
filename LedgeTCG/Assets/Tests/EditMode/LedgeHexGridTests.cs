using System;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeHexGridTests
    {
        [Test]
        public void Dimensions_negative_or_zero_throw()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new LedgeHexGrid(0, 3));
            Assert.Throws<ArgumentOutOfRangeException>(() => new LedgeHexGrid(3, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new LedgeHexGrid(-1, 3));
        }

        [Test]
        public void SpaceCount_equals_width_times_height()
        {
            var grid = new LedgeHexGrid(4, 3);
            Assert.AreEqual(12, grid.SpaceCount);
        }

        [Test]
        public void SpaceAt_returns_space_with_matching_coordinates()
        {
            var grid = new LedgeHexGrid(4, 3);
            var s = grid.GetSpace(2, 1);
            Assert.AreEqual(2, s.Column);
            Assert.AreEqual(1, s.Row);
            Assert.AreEqual(grid.SpaceId(2, 1), s.Id);
        }

        [Test]
        public void Spaces_are_all_unique_and_empty()
        {
            var grid = new LedgeHexGrid(3, 3);
            var ids = new System.Collections.Generic.HashSet<int>();
            foreach (var s in grid.Spaces)
            {
                Assert.IsTrue(ids.Add(s.Id), $"duplicate id {s.Id}");
                Assert.IsTrue(s.Cards.IsEmpty);
                Assert.IsTrue(s.Energy.IsEmpty);
            }
            Assert.AreEqual(9, ids.Count);
        }

        [Test]
        public void Adjacency_is_symmetric()
        {
            var grid = new LedgeHexGrid(5, 5);
            for (int id = 0; id < grid.SpaceCount; id++)
            {
                foreach (var n in grid.Neighbors(id))
                    CollectionAssert.Contains(grid.Neighbors(n), id,
                        $"adjacency {id}->{n} not reciprocated");
            }
        }

        [Test]
        public void Interior_cell_has_six_neighbors()
        {
            var grid = new LedgeHexGrid(5, 5);
            // (2,2) is surrounded on all sides
            Assert.AreEqual(6, grid.Neighbors(grid.SpaceId(2, 2)).Count);
        }

        [Test]
        public void Corner_cells_have_fewer_neighbors_than_interior()
        {
            var grid = new LedgeHexGrid(5, 5);
            int topLeft = grid.SpaceId(0, 0);
            int bottomRight = grid.SpaceId(4, 4);
            Assert.Less(grid.Neighbors(topLeft).Count, 6);
            Assert.Less(grid.Neighbors(bottomRight).Count, 6);
        }

        [Test]
        public void Neighbors_never_reference_out_of_bounds_ids()
        {
            var grid = new LedgeHexGrid(4, 4);
            for (int id = 0; id < grid.SpaceCount; id++)
                foreach (var n in grid.Neighbors(id))
                    Assert.That(n, Is.InRange(0, grid.SpaceCount - 1));
        }

        [Test]
        public void Adjacency_never_includes_self()
        {
            var grid = new LedgeHexGrid(4, 4);
            for (int id = 0; id < grid.SpaceCount; id++)
                CollectionAssert.DoesNotContain(grid.Neighbors(id), id);
        }

        [Test]
        public void East_and_west_neighbors_exist_on_interior_row()
        {
            var grid = new LedgeHexGrid(5, 5);
            var neighbors = grid.Neighbors(grid.SpaceId(2, 2));
            CollectionAssert.Contains(neighbors, grid.SpaceId(3, 2));
            CollectionAssert.Contains(neighbors, grid.SpaceId(1, 2));
        }
    }
}
