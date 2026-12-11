using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// v10 (CP025) — Fight reach counted in FORMATION ROWS from each side's
    /// RELATIVE front (LedgeFightReach), replacing the v9 fixed physical
    /// front row. Lake's rulings:
    ///   * relative front = the most advanced occupied row on each side,
    ///     recomputed from the live board;
    ///   * depth = physical rows behind that front (empty rows count);
    ///   * cost = 1 + attacker depth + target depth, within the attacker's
    ///     range (additive: own depth spends range too);
    ///   * "if my creature card was in the 2nd row from my relative front,
    ///     then its range of 1 would not be sufficient to reach the enemy's
    ///     front, no matter their configuration".
    /// Columns never matter. Movement and board adjacency are untouched.
    public class LedgeFightReachTests
    {
        // 7x7 boards like the demo: rows 0..6, row 6 = physical front row.
        private const int W = 7, H = 7;
        private static int Id(int col, int row) => row * W + col;
        private static LedgePosition A(int col, int row) => new(0, Id(col, row));
        private static LedgePosition B(int col, int row) => new(1, Id(col, row));

        private static LedgeGameState Board()
        {
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, W, H));
            s.AddZone(new LedgeZone(1, 1, W, H));
            s.SetTurnStep(LedgeTurnStep.Execution);
            return s;
        }

        private static int next = 1;

        private static LedgeCardId Put(LedgeGameState s, int owner, LedgePosition pos, int range = 1)
        {
            var id = new LedgeCardId(next++);
            s.PlaceCard(new LedgeCardState(id, owner, LedgeOrientation.FaceUpUpright, pos, 0,
                light: 5, dark: 1, energyCost: null, range: range));
            return id;
        }

        private static HashSet<LedgePosition> Targets(LedgeGameState s, LedgeCardId attacker) =>
            new(LedgeFightMatcher.GetCandidates(s, attacker).Select(c => c.Position));

        // ---------------- relative front and depth ----------------

        [Test]
        public void Relative_front_is_the_most_advanced_occupied_row_and_moves_with_the_cards()
        {
            var s = Board();
            Put(s, 1, B(2, 3));
            Put(s, 1, B(4, 5));
            Assert.AreEqual(5, LedgeFightReach.FrontRowOf(s, 1));
            Assert.AreEqual(0, LedgeFightReach.DepthOf(s, B(4, 5)));
            Assert.AreEqual(2, LedgeFightReach.DepthOf(s, B(2, 3)), "physical rows behind the front, empty row 4 counted");
            Assert.AreEqual(0, LedgeFightReach.DepthOf(s, B(0, 6)), "a space ahead of the front counts as depth 0");
            Assert.AreEqual(H - 1, LedgeFightReach.FrontRowOf(s, 0), "an empty board falls back to its physical front row");
        }

        // ---------------- Lake's headline regression ----------------

        private static readonly (string name, LedgePosition[] bob)[] EnemyShapes =
        {
            ("one card on the physical front row", new[] { B(3, 6) }),
            ("two cards side by side on the front row", new[] { B(3, 6), B(4, 6) }),
            ("everyone one row back", new[] { B(3, 5), B(4, 5) }),
            ("lone card deep in the back row", new[] { B(0, 0) }),
            ("staggered: Brute ahead, Cinderlink behind", new[] { B(4, 6), B(3, 5) }),
            ("wide line on row 3 with a gap behind", new[] { B(0, 3), B(6, 3), B(3, 1) }),
        };

        [Test]
        public void A_depth_1_range_1_attacker_reaches_no_enemy_front_whatever_the_enemy_shape()
        {
            foreach (var (name, bob) in EnemyShapes)
            {
                var s = Board();
                Put(s, 0, A(3, 6));                      // Alice's front line
                var second = Put(s, 0, A(4, 5));         // 2nd row from Alice's relative front
                foreach (var p in bob) Put(s, 1, p);

                Assert.AreEqual(1, LedgeFightReach.DepthOf(s, A(4, 5)), name);
                Assert.IsEmpty(Targets(s, second), $"{name}: range 1 at depth 1 must reach nothing across");
                foreach (var p in bob)
                    Assert.AreEqual(LedgeReachGap.AttackerBehindFront,
                        LedgeFightReach.ExplainGap(s, A(4, 5), p, 1), $"{name}: blame the attacker's own depth");
                Assert.IsEmpty(LedgeFightReach.BandOf(s, A(4, 5), 1), $"{name}: no threat band at all");
            }
        }

        [Test]
        public void The_same_depth_1_attacker_with_range_2_reaches_the_enemy_front_line_only()
        {
            var s = Board();
            Put(s, 0, A(3, 6));
            var second = Put(s, 0, A(4, 5), range: 2);
            var bruteFront = Put(s, 1, B(4, 6));
            Put(s, 1, B(3, 5));                          // one row behind Bob's front

            var targets = Targets(s, second);
            CollectionAssert.AreEquivalent(new[] { B(4, 6) }, targets.ToArray());
            Assert.AreEqual(LedgeReachGap.TargetBehindFront, LedgeFightReach.ExplainGap(s, A(4, 5), B(3, 5), 2));
        }

        // ---------------- retreat and screening ----------------

        [Test]
        public void Equal_retreat_both_sides_one_row_back_still_fight_each_other()
        {
            var s = Board();
            var ember = Put(s, 0, A(3, 5));
            var sentinel = Put(s, 0, A(4, 5));
            Put(s, 1, B(3, 5));
            Put(s, 1, B(4, 5));

            foreach (var attacker in new[] { ember, sentinel })
                CollectionAssert.AreEquivalent(new[] { B(3, 5), B(4, 5) }, Targets(s, attacker).ToArray(),
                    "both relative fronts moved back with their cards, so the distance is unchanged");
        }

        [Test]
        public void One_side_retreating_alone_is_still_a_front_line_too()
        {
            var s = Board();
            var sentinel = Put(s, 0, A(4, 6));
            Put(s, 1, B(3, 4));
            Put(s, 1, B(4, 4));
            CollectionAssert.AreEquivalent(new[] { B(3, 4), B(4, 4) }, Targets(s, sentinel).ToArray(),
                "Bob's relative front is row 4 — columns and physical distance never count");
        }

        [Test]
        public void Ashfang_Brute_one_row_ahead_screens_Cinderlink_from_range_1()
        {
            var s = Board();
            var sentinel = Put(s, 0, A(4, 6));
            Put(s, 1, B(4, 6));      // Brute, Bob's front line
            Put(s, 1, B(3, 5));      // Cinderlink, one row behind it

            CollectionAssert.AreEquivalent(new[] { B(4, 6) }, Targets(s, sentinel).ToArray());
            Assert.AreEqual(LedgeReachGap.TargetBehindFront, LedgeFightReach.ExplainGap(s, A(4, 6), B(3, 5), 1));

            s.SetCardRange(sentinel, 2);
            CollectionAssert.AreEquivalent(new[] { B(4, 6), B(3, 5) }, Targets(s, sentinel).ToArray(),
                "range 2 reaches exactly one row deeper");
        }

        [Test]
        public void Columns_never_matter()
        {
            var s = Board();
            var attacker = Put(s, 0, A(0, 6));
            Put(s, 1, B(6, 6));
            CollectionAssert.AreEquivalent(new[] { B(6, 6) }, Targets(s, attacker).ToArray());
        }

        [Test]
        public void Empty_rows_inside_a_formation_count_as_distance()
        {
            var s = Board();
            var attacker = Put(s, 0, A(3, 6), range: 2);
            Put(s, 1, B(3, 6));
            Put(s, 1, B(2, 4));      // two rows behind Bob's front, row 5 empty

            Assert.AreEqual(2, LedgeFightReach.DepthOf(s, B(2, 4)));
            CollectionAssert.AreEquivalent(new[] { B(3, 6) }, Targets(s, attacker).ToArray(),
                "cost 1 + 0 + 2 = 3 > range 2");
        }

        // ---------------- the band ----------------

        [Test]
        public void Band_is_whole_rows_from_the_enemy_front_line_including_empty_spaces()
        {
            var s = Board();
            Put(s, 0, A(3, 5));
            Put(s, 0, A(4, 5));
            Put(s, 1, B(3, 5));
            Put(s, 1, B(4, 5));

            var band = LedgeFightReach.BandOf(s, A(3, 5), 1);
            // Bob's front is row 5: row 5 plus the empty row 6 ahead of it.
            Assert.AreEqual(2 * W, band.Count);
            Assert.IsTrue(band.All(p => p.ZoneId == 1));
            Assert.IsTrue(band.Contains(B(0, 6)) && band.Contains(B(6, 5)));
            Assert.IsFalse(band.Contains(B(3, 4)));

            var band2 = LedgeFightReach.BandOf(s, A(3, 5), 2);
            Assert.AreEqual(3 * W, band2.Count, "range 2 adds exactly one more row");
        }

        // ---------------- recomputed after every action ----------------

        [Test]
        public void Reach_is_recomputed_when_a_front_card_moves_away()
        {
            var s = Board();
            var front = Put(s, 0, A(3, 6));
            var second = Put(s, 0, A(4, 5));
            Put(s, 1, B(4, 6));
            Assert.IsEmpty(Targets(s, second));

            s.MoveCard(front, A(3, 4));      // the front card steps back behind it
            CollectionAssert.AreEquivalent(new[] { B(4, 6) }, Targets(s, second).ToArray(),
                "with the old front gone, the second-row card IS the front line");
        }

        [Test]
        public void Reach_is_recomputed_when_a_screening_card_is_destroyed()
        {
            var s = Board();
            var attacker = Put(s, 0, A(4, 6));
            var brute = Put(s, 1, B(4, 6));
            Put(s, 1, B(3, 5));
            Assert.IsFalse(Targets(s, attacker).Contains(B(3, 5)));

            s.RemoveCard(brute);
            Assert.IsTrue(Targets(s, attacker).Contains(B(3, 5)), "Cinderlink is now Bob's front line");
        }

        // ---------------- unchanged pieces ----------------

        [Test]
        public void Within_a_zone_reach_is_still_the_touching_hexes_only()
        {
            var s = Board();
            var from = A(3, 3);
            var reach = LedgeFightReach.ReachOf(s, from, 1);
            var local = reach.Where(p => p.ZoneId == 0).ToList();
            CollectionAssert.AreEquivalent(s.Zones[0].Grid.Neighbors(from.SpaceId).Select(i => new LedgePosition(0, i)).ToArray(),
                local.ToArray());
        }

        [Test]
        public void Reach_does_not_change_board_adjacency_or_movement()
        {
            var s = Board();
            Put(s, 0, A(3, 6));
            Put(s, 1, B(6, 6));
            Assert.IsFalse(s.AreAdjacent(A(3, 6), B(6, 6)), "NeighborsOf keeps its same-column seam link only");
            Assert.IsTrue(s.AreAdjacent(A(3, 6), B(3, 6)));
        }

        [Test]
        public void Invalid_positions_behave_as_before()
        {
            var s = Board();
            Assert.AreEqual(LedgeReachGap.NotTouching, LedgeFightReach.ExplainGap(s, A(3, 6), new LedgePosition(1, 999), 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => LedgeFightReach.ReachOf(s, new LedgePosition(0, 999), 1));
            Assert.Throws<InvalidOperationException>(() => LedgeFightReach.ReachOf(s, new LedgePosition(9, 0), 1));
        }
    }
}
