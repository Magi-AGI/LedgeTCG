using System.Linq;
using Magi.LedgeBoardGame.Models;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// CP022 — range-gated Fight target candidate/default matcher.
    ///
    /// Pure selection logic: "given this attacker, what is in range and which
    /// would it hit by default?" It answers the question; it does not act.
    /// LedgeRules.ApplyFight is deliberately untouched by this slice.
    ///
    /// Two accepted design points drive the shape:
    ///   - Range comes from LedgeFightReach (v9): the touching hexes, plus —
    ///     from the front row — the whole opposing front row (Lake dropped
    ///     the same-column limit for targeting, CP024). See
    ///     LedgeFightReachTests for the policy itself.
    ///   - Colour is a RANKING, not a filter (CP016). A Dark action prefers
    ///     Opposite but will still attack a Same-coloured enemy if that is all
    ///     that is in range. This matters: under a hard filter a Rha+Dau
    ///     mirror could never attack at all.
    ///
    /// Colours come from a runtime registry seeded by fixtures, not from the
    /// imported card cache — CP019H showed that corpus is sparse, so tests
    /// that depended on it would be measuring wiki authoring rather than
    /// matcher behaviour.
    public class LedgeFightMatcherTests
    {
        // Attacker identity throughout: Rha+Dau, Deck 1's colours.
        //   opposite of Rha = Ela, opposite of Dau = Biz
        //   adjacent to Dau = Wim
        //   unrelated to both = Glei
        private static readonly LedgeColor[] AttackerColors = { LedgeColor.Rha, LedgeColor.Dau };

        private static LedgeGameState Setup()
        {
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            s.SetTurnStep(LedgeTurnStep.Execution);
            return s;
        }

        private static LedgeCardId Place(
            LedgeGameState s, int cardId, int ownerIndex, LedgePosition pos,
            LedgeColor[] colors = null,
            LedgeOrientation o = LedgeOrientation.FaceUpUpright)
        {
            var id = new LedgeCardId(cardId);
            s.PlaceCard(new LedgeCardState(id, ownerIndex, o, pos, stackIndex: 0, light: 5));
            if (colors != null) s.RegisterCardColors(id, colors);
            return id;
        }

        /// Attacker on zone 0's front-row centre (space 7). Its reach is the
        /// local 8/6/4/3 plus zone 1's whole front row (1,6)/(1,7)/(1,8).
        private static LedgeCardId PlaceAttacker(
            LedgeGameState s, LedgeOrientation o = LedgeOrientation.FaceUpUpright)
        {
            return Place(s, 100, 0, new LedgePosition(0, 7), AttackerColors, o);
        }

        /// A MONO-colour attacker, needed to test the Same-only bucket at all.
        ///
        /// Rha(6) and Dau(7) are ring-ADJACENT, so against a Rha+Dau attacker
        /// every target containing Rha is Adjacent-capable via Dau, and every
        /// target containing Dau is Adjacent-capable via Rha. A Rha+Dau card
        /// therefore can never face a Same-only target — a real property of
        /// the wheel worth knowing, and the reason these two tests need a
        /// single-colour attacker.
        private static LedgeCardId PlaceMonoRhaAttacker(LedgeGameState s)
        {
            return Place(s, 100, 0, new LedgePosition(0, 7), new[] { LedgeColor.Rha });
        }

        // ---- 1. range gating ----

        [Test]
        public void Enemy_outside_adjacency_is_not_a_candidate()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);
            // v10: Bob's front line is a card on his front row, so the zone 1
            // back row is two rows behind Bob's RELATIVE front — out of a
            // range-1 card's reach. (Alone it would be Bob's front line.)
            Place(s, 201, 1, new LedgePosition(1, 6), new[] { LedgeColor.Ela });
            Place(s, 200, 1, new LedgePosition(1, 0), new[] { LedgeColor.Ela });

            var candidates = LedgeFightMatcher.GetCandidates(s, attacker);

            CollectionAssert.DoesNotContain(candidates.Select(c => c.Position).ToArray(),
                new LedgePosition(1, 0));
        }

        [Test]
        public void Adjacent_front_row_enemy_across_the_zone_boundary_is_a_candidate()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);
            Place(s, 200, 1, new LedgePosition(1, 7), new[] { LedgeColor.Ela });

            var candidates = LedgeFightMatcher.GetCandidates(s, attacker);

            CollectionAssert.Contains(
                candidates.Select(c => c.Position).ToArray(), new LedgePosition(1, 7));
        }

        // ---- 2. allegiance, self and empty spaces ----

        [Test]
        public void Allied_spaces_are_not_candidates_for_an_unconfused_attacker()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);
            Place(s, 101, 0, new LedgePosition(0, 6), new[] { LedgeColor.Ela });

            var candidates = LedgeFightMatcher.GetCandidates(s, attacker);

            CollectionAssert.DoesNotContain(
                candidates.Select(c => c.Position).ToArray(), new LedgePosition(0, 6));
        }

        [Test]
        public void A_space_holding_any_ally_is_excluded_even_if_it_also_holds_an_enemy()
        {
            // Mirrors CP004's conservative stack rule: Fight destruction
            // resolves against the whole space, so a mixed stack would be
            // friendly fire.
            var s = Setup();
            var attacker = PlaceAttacker(s);
            Place(s, 200, 1, new LedgePosition(1, 7), new[] { LedgeColor.Ela });
            Place(s, 101, 0, new LedgePosition(1, 7), new[] { LedgeColor.Ela });

            var candidates = LedgeFightMatcher.GetCandidates(s, attacker);

            CollectionAssert.DoesNotContain(
                candidates.Select(c => c.Position).ToArray(), new LedgePosition(1, 7));
        }

        [Test]
        public void The_attackers_own_space_is_never_a_candidate()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);

            var candidates = LedgeFightMatcher.GetCandidates(s, attacker);

            CollectionAssert.DoesNotContain(
                candidates.Select(c => c.Position).ToArray(), new LedgePosition(0, 7));
        }

        [Test]
        public void Empty_adjacent_spaces_are_not_candidates()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);

            var candidates = LedgeFightMatcher.GetCandidates(s, attacker);

            CollectionAssert.IsEmpty(candidates.ToArray());
        }

        // ---- 3 & 4 & 5. colour ranking ----

        [Test]
        public void Opposite_is_preferred_over_Same()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);
            Place(s, 200, 1, new LedgePosition(1, 7), new[] { LedgeColor.Rha });  // Same
            Place(s, 201, 1, new LedgePosition(0, 6), new[] { LedgeColor.Ela });  // Opposite

            Assert.IsTrue(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var target));
            Assert.AreEqual(new LedgePosition(0, 6), target);
        }

        [Test]
        public void Ranking_is_not_a_filter_when_only_Same_is_in_range()
        {
            // The Deck 1 mirror case: everything is Same, and the attack must
            // still happen rather than being ruled out.
            var s = Setup();
            var attacker = PlaceAttacker(s);
            Place(s, 200, 1, new LedgePosition(1, 7), new[] { LedgeColor.Rha });

            Assert.IsTrue(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var target));
            Assert.AreEqual(new LedgePosition(1, 7), target);
        }

        [Test]
        public void Adjacent_colour_is_preferred_over_Unrelated_and_Same()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);
            Place(s, 200, 1, new LedgePosition(1, 7), new[] { LedgeColor.Rha });   // Same
            Place(s, 201, 1, new LedgePosition(0, 6), new[] { LedgeColor.Glei });  // Unrelated
            Place(s, 202, 1, new LedgePosition(0, 8), new[] { LedgeColor.Wim });   // Adjacent (Dau-Wim)

            Assert.IsTrue(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var target));
            Assert.AreEqual(new LedgePosition(0, 8), target);
        }

        [Test]
        public void Unrelated_is_preferred_over_Same_only()
        {
            var s = Setup();
            var attacker = PlaceMonoRhaAttacker(s);
            Place(s, 200, 1, new LedgePosition(1, 7), new[] { LedgeColor.Rha });   // Same-only
            Place(s, 201, 1, new LedgePosition(0, 6), new[] { LedgeColor.Glei });  // Unrelated

            Assert.IsTrue(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var target));
            Assert.AreEqual(new LedgePosition(0, 6), target);
        }

        [Test]
        public void A_candidate_with_both_Same_and_Opposite_counts_as_Opposite()
        {
            // The reason matching must use HasRelationship rather than
            // Strongest: Strongest ranks Same above Opposite as a display
            // convention, which would hide exactly the relationship a Dark
            // action is looking for.
            var s = Setup();
            var attacker = PlaceAttacker(s);
            Place(s, 200, 1, new LedgePosition(1, 7),
                new[] { LedgeColor.Rha, LedgeColor.Ela });                        // Same AND Opposite
            Place(s, 201, 1, new LedgePosition(0, 6), new[] { LedgeColor.Glei });  // Unrelated

            Assert.IsTrue(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var target));
            Assert.AreEqual(new LedgePosition(1, 7), target);
        }

        [Test]
        public void A_candidate_with_no_registered_colours_ranks_as_unknown_not_Same()
        {
            var s = Setup();
            var attacker = PlaceMonoRhaAttacker(s);
            Place(s, 200, 1, new LedgePosition(1, 7), new[] { LedgeColor.Rha });  // Same-only
            Place(s, 201, 1, new LedgePosition(0, 6));                            // no colours

            Assert.IsTrue(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var target));
            Assert.AreEqual(new LedgePosition(0, 6), target,
                "unknown ranks above Same-only");
        }

        // ---- 6. deterministic tie-break ----

        [Test]
        public void Ties_break_by_reach_order_not_by_dictionary_or_rng()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);
            // Four equally-ranked Opposite enemies, one off-column across.
            Place(s, 200, 1, new LedgePosition(0, 3), new[] { LedgeColor.Ela });
            Place(s, 201, 1, new LedgePosition(0, 6), new[] { LedgeColor.Ela });
            Place(s, 202, 1, new LedgePosition(1, 7), new[] { LedgeColor.Ela });
            Place(s, 203, 1, new LedgePosition(1, 8), new[] { LedgeColor.Ela });

            var order = LedgeFightReach.ReachOf(s, new LedgePosition(0, 7)).ToArray();
            var expectedFirst = order.First(
                p => LedgeFightMatcher.GetCandidates(s, attacker).Any(c => c.Position == p));

            Assert.IsTrue(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var target));
            Assert.AreEqual(expectedFirst, target);
        }

        [Test]
        public void Repeated_calls_return_the_same_answer()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);
            Place(s, 200, 1, new LedgePosition(0, 3), new[] { LedgeColor.Ela });
            Place(s, 201, 1, new LedgePosition(0, 6), new[] { LedgeColor.Ela });

            LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var a);
            LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var b);
            Assert.AreEqual(a, b);

            CollectionAssert.AreEqual(
                LedgeFightMatcher.GetCandidates(s, attacker).Select(c => c.Position).ToArray(),
                LedgeFightMatcher.GetCandidates(s, attacker).Select(c => c.Position).ToArray());
        }

        // ---- 7. confusion removes allegiance only ----

        [Test]
        public void A_confused_attacker_may_select_an_ally()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s, LedgeOrientation.FaceUpUpsideDown);
            Assert.IsTrue(s.GetCardState(attacker).Orientation.IsConfused());

            // Ally is the better colour match; enemy is Same-only.
            Place(s, 101, 0, new LedgePosition(0, 6), new[] { LedgeColor.Ela });  // ally, Opposite
            Place(s, 200, 1, new LedgePosition(1, 7), new[] { LedgeColor.Rha });  // enemy, Same

            Assert.IsTrue(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var target));
            Assert.AreEqual(new LedgePosition(0, 6), target);
        }

        [Test]
        public void Confusion_removes_allegiance_only_range_still_applies()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s, LedgeOrientation.FaceUpUpsideDown);
            // Ally out of range.
            Place(s, 101, 0, new LedgePosition(0, 0), new[] { LedgeColor.Ela });

            var candidates = LedgeFightMatcher.GetCandidates(s, attacker);

            CollectionAssert.IsEmpty(candidates.ToArray(),
                "confusion does not extend reach");
        }

        [Test]
        public void Confusion_removes_allegiance_only_colour_ranking_still_applies()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s, LedgeOrientation.FaceUpUpsideDown);
            Place(s, 101, 0, new LedgePosition(0, 6), new[] { LedgeColor.Rha });  // ally, Same
            Place(s, 200, 1, new LedgePosition(1, 7), new[] { LedgeColor.Ela });  // enemy, Opposite

            Assert.IsTrue(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var target));
            Assert.AreEqual(new LedgePosition(1, 7), target,
                "the better colour match wins regardless of side");
        }

        [Test]
        public void An_unconfused_attacker_still_refuses_the_same_ally()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);
            Place(s, 101, 0, new LedgePosition(0, 6), new[] { LedgeColor.Ela });

            Assert.IsFalse(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out _));
        }

        // ---- 8. no candidates ----

        [Test]
        public void No_candidates_returns_false_without_throwing_or_mutating()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s);
            var before = s.GetCardState(attacker).Orientation;

            Assert.DoesNotThrow(
                () => LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out _));
            Assert.IsFalse(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var target));
            Assert.AreEqual(default(LedgePosition), target);
            Assert.AreEqual(before, s.GetCardState(attacker).Orientation);
            Assert.AreEqual(0, s.DarkCountAt(new LedgePosition(1, 7)));
        }

        [Test]
        public void Neutral_cards_are_candidates_but_never_outrank_colour()
        {
            // Neutral is neither ally nor enemy, so it stays eligible — but in
            // a lower tier than enemies. Colour orders within a tier, never
            // across one. See the allegiance-preference tests below.
            var s = Setup();
            s.AddPlayer(new LedgePlayer(2, "Neutral") { IsNeutral = true });
            var attacker = PlaceAttacker(s);
            Place(s, 300, 2, new LedgePosition(1, 7), new[] { LedgeColor.Rha });  // neutral, Same
            Place(s, 200, 1, new LedgePosition(0, 6), new[] { LedgeColor.Ela });  // enemy, Opposite

            var positions = LedgeFightMatcher.GetCandidates(s, attacker)
                .Select(c => c.Position).ToArray();
            CollectionAssert.Contains(positions, new LedgePosition(1, 7));

            Assert.IsTrue(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var target));
            Assert.AreEqual(new LedgePosition(0, 6), target);
        }

        // ---- runtime colour registry ----

        [Test]
        public void Registered_colours_are_retrievable()
        {
            var s = Setup();
            var id = new LedgeCardId(500);
            s.RegisterCardColors(id, new[] { LedgeColor.Rha, LedgeColor.Dau });

            Assert.IsTrue(s.TryGetCardColors(id, out var colors));
            CollectionAssert.AreEqual(
                new[] { LedgeColor.Rha, LedgeColor.Dau }, colors.ToArray());
        }

        [Test]
        public void Unregistered_cards_report_no_colours()
        {
            var s = Setup();
            Assert.IsFalse(s.TryGetCardColors(new LedgeCardId(999), out _));
        }

        // ---- allegiance preference: enemy before neutral (CP016 decision #6) ----

        [Test]
        public void A_neutral_Opposite_does_not_outrank_an_enemy_Same()
        {
            // Fight declares an allegiance preference defaulting to enemy, so
            // allegiance is a coarser key than colour: the worst enemy still
            // beats the best neutral. Colour only orders within a tier.
            var s = Setup();
            s.AddPlayer(new LedgePlayer(2, "Neutral") { IsNeutral = true });
            var attacker = PlaceMonoRhaAttacker(s);
            Place(s, 300, 2, new LedgePosition(1, 7), new[] { LedgeColor.Ela });  // neutral, Opposite
            Place(s, 200, 1, new LedgePosition(0, 6), new[] { LedgeColor.Rha });  // enemy, Same-only

            Assert.IsTrue(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var target));
            Assert.AreEqual(new LedgePosition(0, 6), target,
                "the enemy is preferred even though the neutral is the better colour match");
        }

        [Test]
        public void Neutral_candidates_sort_after_every_legal_enemy()
        {
            // The neutral sits EARLIER in adjacency order and has the better
            // colour, so it would lead on colour rank alone.
            var s = Setup();
            s.AddPlayer(new LedgePlayer(2, "Neutral") { IsNeutral = true });
            var attacker = PlaceAttacker(s);
            Place(s, 300, 2, new LedgePosition(0, 8), new[] { LedgeColor.Ela });   // neutral, Opposite
            Place(s, 200, 1, new LedgePosition(0, 6), new[] { LedgeColor.Glei });  // enemy, Unrelated

            var ordered = LedgeFightMatcher.GetCandidates(s, attacker).ToArray();

            Assert.AreEqual(2, ordered.Length);
            Assert.AreEqual(new LedgePosition(0, 6), ordered[0].Position, "enemy first");
            Assert.AreEqual(new LedgePosition(0, 8), ordered[1].Position, "neutral last");
        }

        [Test]
        public void Enemies_still_order_among_themselves_by_colour()
        {
            var s = Setup();
            s.AddPlayer(new LedgePlayer(2, "Neutral") { IsNeutral = true });
            var attacker = PlaceAttacker(s);
            Place(s, 200, 1, new LedgePosition(0, 8), new[] { LedgeColor.Glei });  // enemy, Unrelated
            Place(s, 201, 1, new LedgePosition(0, 6), new[] { LedgeColor.Ela });   // enemy, Opposite
            Place(s, 300, 2, new LedgePosition(1, 7), new[] { LedgeColor.Ela });   // neutral, Opposite

            var ordered = LedgeFightMatcher.GetCandidates(s, attacker).ToArray();

            Assert.AreEqual(new LedgePosition(0, 6), ordered[0].Position, "best enemy");
            Assert.AreEqual(new LedgePosition(0, 8), ordered[1].Position, "worse enemy still beats neutral");
            Assert.AreEqual(new LedgePosition(1, 7), ordered[2].Position, "neutral last");
        }

        [Test]
        public void Neutrals_order_among_themselves_by_colour_and_adjacency()
        {
            var s = Setup();
            s.AddPlayer(new LedgePlayer(2, "Neutral") { IsNeutral = true });
            var attacker = PlaceAttacker(s);
            Place(s, 300, 2, new LedgePosition(0, 8), new[] { LedgeColor.Glei });  // neutral, Unrelated
            Place(s, 301, 2, new LedgePosition(0, 6), new[] { LedgeColor.Ela });   // neutral, Opposite

            var ordered = LedgeFightMatcher.GetCandidates(s, attacker).ToArray();

            Assert.AreEqual(new LedgePosition(0, 6), ordered[0].Position);
            Assert.AreEqual(new LedgePosition(0, 8), ordered[1].Position);
        }

        [Test]
        public void A_space_shared_by_an_enemy_and_a_neutral_ranks_as_enemy()
        {
            var s = Setup();
            s.AddPlayer(new LedgePlayer(2, "Neutral") { IsNeutral = true });
            var attacker = PlaceAttacker(s);
            Place(s, 300, 2, new LedgePosition(0, 8), new[] { LedgeColor.Ela });   // pure neutral, Opposite
            Place(s, 301, 2, new LedgePosition(0, 6), new[] { LedgeColor.Glei });  // mixed space...
            Place(s, 200, 1, new LedgePosition(0, 6), new[] { LedgeColor.Glei });  // ...with an enemy in it

            var ordered = LedgeFightMatcher.GetCandidates(s, attacker).ToArray();

            Assert.AreEqual(new LedgePosition(0, 6), ordered[0].Position,
                "hitting that space hits an enemy, so it is an enemy candidate");
        }

        // ---- confusion: allegiance PREFERENCE lifts too, not just the filter ----

        [Test]
        public void A_confused_attacker_applies_no_enemy_preference()
        {
            // Confusion removes allegiance filtering (CP016 #5). A preference
            // tier is still allegiance-based discrimination, so it lifts with
            // the filter — otherwise a confused card would remain perfectly
            // able to tell friend from foe, which is the opposite of confused.
            // Within one tier, pure colour ranking decides.
            var s = Setup();
            s.AddPlayer(new LedgePlayer(2, "Neutral") { IsNeutral = true });
            var attacker = PlaceAttacker(s, LedgeOrientation.FaceUpUpsideDown);
            Place(s, 300, 2, new LedgePosition(1, 7), new[] { LedgeColor.Ela });   // neutral, Opposite
            Place(s, 200, 1, new LedgePosition(0, 6), new[] { LedgeColor.Glei });  // enemy, Unrelated

            Assert.IsTrue(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var target));
            Assert.AreEqual(new LedgePosition(1, 7), target,
                "confused: best colour wins regardless of side");
        }

        [Test]
        public void A_confused_attacker_still_prefers_the_best_colour_among_allies_and_enemies()
        {
            var s = Setup();
            var attacker = PlaceAttacker(s, LedgeOrientation.FaceUpUpsideDown);
            Place(s, 101, 0, new LedgePosition(0, 6), new[] { LedgeColor.Ela });   // ally, Opposite
            Place(s, 200, 1, new LedgePosition(0, 8), new[] { LedgeColor.Glei });  // enemy, Unrelated

            Assert.IsTrue(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var target));
            Assert.AreEqual(new LedgePosition(0, 6), target);
        }
    }
}
