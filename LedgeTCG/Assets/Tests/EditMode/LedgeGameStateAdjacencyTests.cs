using System;
using System.Linq;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// CP021 — cross-zone front-row adjacency.
    ///
    /// Each LedgeZone owns its own LedgeHexGrid, and LedgeHexGrid.Neighbors
    /// only ever returns spaces inside that same grid. A LedgePosition is
    /// (ZoneId, SpaceId) and nothing joined the zones, so before this slice
    /// there was NO adjacency between the two players' boards at all — the
    /// approved "default range 1" could not be expressed.
    ///
    /// This adds the join at the LedgeGameState level, which is the layer that
    /// knows about zones. LedgeHexGrid deliberately stays local-only.
    ///
    /// The rule (CP016): the two players' front rows face each other
    /// column-to-column. In a 3x3 zone the front row is row 2, i.e. spaces
    /// 6/7/8, so (zone0, 6) faces (zone1, 6) and so on. Back and middle rows
    /// gain nothing — that is what makes the front line mean something.
    public class LedgeGameStateAdjacencyTests
    {
        private static LedgeGameState TwoZoneState(int width = 3, int height = 3)
        {
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, width, height));
            s.AddZone(new LedgeZone(1, 1, width, height));
            return s;
        }

        // ---- 1. same-zone neighbours are preserved, lifted to LedgePosition ----

        [Test]
        public void Same_zone_neighbours_are_lifted_from_the_local_grid()
        {
            var s = TwoZoneState();
            // Space 4 is the 3x3 centre and has all six local neighbours.
            var centre = new LedgePosition(0, 4);
            var expected = s.Zones[0].Grid.Neighbors(4)
                .Select(id => new LedgePosition(0, id))
                .ToArray();

            var actual = s.NeighborsOf(centre);

            CollectionAssert.IsSubsetOf(expected, actual.ToArray());
            Assert.AreEqual(expected.Length, actual.Count,
                "a middle-row space gains no cross-zone neighbour");
        }

        [Test]
        public void Same_zone_neighbours_all_carry_the_source_zone_id()
        {
            var s = TwoZoneState();
            var mid = new LedgePosition(0, 4);

            foreach (var n in s.NeighborsOf(mid))
                Assert.AreEqual(0, n.ZoneId);
        }

        // ---- 2. front rows gain exactly the same-column counterpart ----

        [Test]
        public void Front_row_gains_the_same_column_cross_zone_neighbour()
        {
            var s = TwoZoneState();

            // 3x3: front row is row 2 => spaces 6, 7, 8, columns 0, 1, 2.
            foreach (var spaceId in new[] { 6, 7, 8 })
            {
                var from = new LedgePosition(0, spaceId);
                var expectedAcross = new LedgePosition(1, spaceId);

                CollectionAssert.Contains(
                    s.NeighborsOf(from).ToArray(), expectedAcross,
                    $"(0,{spaceId}) must face (1,{spaceId}) column-to-column");
            }
        }

        [Test]
        public void Front_row_gains_exactly_one_cross_zone_neighbour()
        {
            var s = TwoZoneState();
            var from = new LedgePosition(0, 7);

            var crossZone = s.NeighborsOf(from).Where(p => p.ZoneId != 0).ToArray();

            Assert.AreEqual(1, crossZone.Length, "column-to-column, not fan-out");
            Assert.AreEqual(new LedgePosition(1, 7), crossZone[0]);
        }

        [Test]
        public void Front_row_keeps_its_local_neighbours_as_well()
        {
            var s = TwoZoneState();
            var from = new LedgePosition(0, 7);
            var local = s.Zones[0].Grid.Neighbors(7).Select(id => new LedgePosition(0, id));

            CollectionAssert.IsSubsetOf(local.ToArray(), s.NeighborsOf(from).ToArray());
        }

        // ---- 3. symmetry ----

        [Test]
        public void Cross_zone_front_row_adjacency_is_symmetric()
        {
            var s = TwoZoneState();

            foreach (var spaceId in new[] { 6, 7, 8 })
            {
                var a = new LedgePosition(0, spaceId);
                var b = new LedgePosition(1, spaceId);

                CollectionAssert.Contains(s.NeighborsOf(a).ToArray(), b);
                CollectionAssert.Contains(s.NeighborsOf(b).ToArray(), a);
                Assert.IsTrue(s.AreAdjacent(a, b));
                Assert.IsTrue(s.AreAdjacent(b, a));
            }
        }

        [Test]
        public void Adjacency_is_symmetric_for_every_position_pair()
        {
            var s = TwoZoneState();

            foreach (var zone in new[] { 0, 1 })
                for (int id = 0; id < 9; id++)
                {
                    var a = new LedgePosition(zone, id);
                    foreach (var b in s.NeighborsOf(a))
                        Assert.IsTrue(s.AreAdjacent(b, a),
                            $"{b} lists {a} as a neighbour, so the reverse must hold");
                }
        }

        // ---- 4. back and middle rows gain nothing ----

        [Test]
        public void Back_and_middle_rows_gain_no_cross_zone_neighbour()
        {
            var s = TwoZoneState();

            // Rows 0 and 1 => spaces 0..5.
            for (int spaceId = 0; spaceId <= 5; spaceId++)
            {
                var from = new LedgePosition(0, spaceId);
                Assert.IsFalse(
                    s.NeighborsOf(from).Any(p => p.ZoneId != 0),
                    $"(0,{spaceId}) is not on the front line and must not reach across");
            }
        }

        [Test]
        public void Back_row_is_not_adjacent_to_the_opposing_back_row()
        {
            var s = TwoZoneState();
            Assert.IsFalse(s.AreAdjacent(new LedgePosition(0, 0), new LedgePosition(1, 0)));
        }

        // ---- 5. the local grid API is untouched ----

        [Test]
        public void LedgeHexGrid_Neighbors_remains_local_only()
        {
            var s = TwoZoneState();
            var grid = s.Zones[0].Grid;

            // Front-row space 7 locally borders 8, 6, 4, 3 — all in-grid ids,
            // with no notion of another zone. The cross-zone join lives in
            // LedgeGameState, not here.
            var local = grid.Neighbors(7);

            CollectionAssert.AreEquivalent(new[] { 8, 6, 4, 3 }, local.ToArray());
            foreach (var id in local)
                Assert.IsTrue(id >= 0 && id < grid.SpaceCount);
        }

        // ---- 6. invalid input fails consistently with GetSpaceAt ----

        [Test]
        public void Unknown_zone_throws_like_GetSpaceAt()
        {
            var s = TwoZoneState();
            var bogus = new LedgePosition(99, 0);

            Assert.Throws<InvalidOperationException>(() => s.GetSpaceAt(bogus));
            Assert.Throws<InvalidOperationException>(() => s.NeighborsOf(bogus));
        }

        [Test]
        public void Out_of_range_space_throws_like_GetSpaceAt()
        {
            var s = TwoZoneState();
            var bogus = new LedgePosition(0, 99);

            Assert.Throws<ArgumentOutOfRangeException>(() => s.GetSpaceAt(bogus));
            Assert.Throws<ArgumentOutOfRangeException>(() => s.NeighborsOf(bogus));
        }

        // ---- determinism, no duplicates, and uneven zone widths ----

        [Test]
        public void Neighbours_are_duplicate_free()
        {
            var s = TwoZoneState();

            foreach (var zone in new[] { 0, 1 })
                for (int id = 0; id < 9; id++)
                {
                    var all = s.NeighborsOf(new LedgePosition(zone, id)).ToArray();
                    CollectionAssert.AllItemsAreUnique(all);
                }
        }

        [Test]
        public void Neighbour_order_is_deterministic()
        {
            var s = TwoZoneState();
            var pos = new LedgePosition(0, 7);

            CollectionAssert.AreEqual(
                s.NeighborsOf(pos).ToArray(), s.NeighborsOf(pos).ToArray());
        }

        [Test]
        public void A_column_with_no_counterpart_across_gains_no_cross_zone_neighbour()
        {
            // Narrower opposing zone: column 2 of zone 0 has nothing to face.
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 2, 3));

            // zone 0 front row: spaces 6,7,8 => columns 0,1,2
            // zone 1 is 2 wide, front row: spaces 4,5 => columns 0,1
            var col2 = new LedgePosition(0, 8);
            Assert.IsFalse(s.NeighborsOf(col2).Any(p => p.ZoneId != 0),
                "column 2 has no counterpart in a 2-wide zone");

            var col1 = new LedgePosition(0, 7);
            CollectionAssert.Contains(
                s.NeighborsOf(col1).ToArray(), new LedgePosition(1, 5),
                "column 1 faces zone 1's front row space 5");
        }

        [Test]
        public void AreAdjacent_is_false_for_unrelated_positions()
        {
            var s = TwoZoneState();
            Assert.IsFalse(s.AreAdjacent(new LedgePosition(0, 0), new LedgePosition(0, 8)));
            Assert.IsFalse(s.AreAdjacent(new LedgePosition(0, 6), new LedgePosition(1, 8)));
        }

        [Test]
        public void AreAdjacent_is_false_for_a_position_against_itself()
        {
            var s = TwoZoneState();
            var p = new LedgePosition(0, 4);
            Assert.IsFalse(s.AreAdjacent(p, p));
        }
    }
}
