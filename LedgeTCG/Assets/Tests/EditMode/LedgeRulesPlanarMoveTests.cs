using System;
using System.Linq;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// v9 (CP024) — planar free movement: a one-hex step to an EMPTY touching
    /// hex on the card's OWN board, through LedgeRules.ApplyMoveCard.
    ///
    /// Lake, 2026-12-11: "This free move would allow it to move within the
    /// area of the board ... if you were to right-click on a space, it would
    /// move to that space". Pinned here:
    ///
    ///   * the step spends the SAME single free move per card per turn as the
    ///     posture ladder (CP007r) — a card that stepped cannot also stand up,
    ///     and vice versa;
    ///   * it is not Fight's Down: a step never changes orientation, and a
    ///     Fight never spends the free move;
    ///   * every refusal — non-touching, occupied, another board, a second
    ///     move, a wrong direction name, no destination — mutates NOTHING;
    ///   * no stacking, no teleport, no enemy-board movement.
    ///
    /// Geometry: 3x3 zones, odd-r offsets. Space 4 is (col 1, row 1), an odd
    /// row, so its neighbours are 5 (Right), 3 (Left), 2 and 1 (Out, toward
    /// the back row 0), 8 and 7 (In, toward the front row 2). Spaces 0 and 6
    /// do not touch it.
    public class LedgeRulesPlanarMoveTests
    {
        private static readonly LedgePosition Centre = new(0, 4);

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
            LedgeGameState s, int id, int owner, LedgePosition pos,
            LedgeOrientation o = LedgeOrientation.FaceUpUpright, long light = 0)
        {
            var card = new LedgeCardId(id);
            s.PlaceCard(new LedgeCardState(card, owner, o, pos, 0, light));
            return card;
        }

        /// Everything a step could touch, so a refusal is proven inert.
        private static string Snapshot(LedgeGameState s)
        {
            var parts = s.CardStates.OrderBy(kv => kv.Key.Value).Select(kv =>
                $"{kv.Key.Value}@{kv.Value.Position.ZoneId}/{kv.Value.Position.SpaceId}#{kv.Value.StackIndex}"
                + $":{kv.Value.Orientation}:{kv.Value.HasUsedFreeMove}");
            var spaces = s.Zones.SelectMany(z => z.Grid.Spaces.Select(sp => $"{z.Index}/{sp.Id}:{sp.Cards.Count}"));
            return string.Join("|", parts) + "||" + string.Join(",", spaces);
        }

        private static void AssertRefusedInert(LedgeGameState s, Func<LedgeAction> action, Type expected = null)
        {
            string before = Snapshot(s);
            var ex = Assert.Catch(() => LedgeRules.Apply(s, action()));
            Assert.IsInstanceOf(expected ?? typeof(InvalidOperationException), ex, ex.Message);
            Assert.AreEqual(before, Snapshot(s), "a refused step changes nothing at all");
        }

        // ---- 1. the step itself ----

        [Test]
        public void A_step_to_an_empty_touching_hex_moves_the_card_and_spends_the_free_move()
        {
            var s = Setup();
            var card = Place(s, 100, 0, Centre);

            LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Right, new LedgePosition(0, 5)));

            var cs = s.GetCardState(card);
            Assert.AreEqual(new LedgePosition(0, 5), cs.Position);
            Assert.AreEqual(0, cs.StackIndex);
            Assert.IsTrue(s.GetSpaceAt(Centre).Cards.IsEmpty, "the vacated hex is empty");
            Assert.AreEqual(card, s.GetSpaceAt(new LedgePosition(0, 5)).Cards.Top);
            Assert.IsTrue(cs.HasUsedFreeMove, "the step spent the single free move");
            Assert.AreEqual(LedgeOrientation.FaceUpUpright, cs.Orientation, "a step is not a Down");
        }

        [Test]
        public void Every_empty_touching_hex_is_a_step_with_its_direction_name()
        {
            var s = Setup();
            var card = Place(s, 100, 0, Centre);

            var steps = LedgeMovement.GetSteps(s, card).ToDictionary(st => st.Destination.SpaceId, st => st.Direction);
            CollectionAssert.AreEquivalent(new[] { 1, 2, 3, 5, 7, 8 }, steps.Keys.ToArray());
            Assert.AreEqual(LedgeMoveDirection.Right, steps[5]);
            Assert.AreEqual(LedgeMoveDirection.Left, steps[3]);
            Assert.AreEqual(LedgeMoveDirection.Out, steps[1]);
            Assert.AreEqual(LedgeMoveDirection.Out, steps[2]);
            Assert.AreEqual(LedgeMoveDirection.In, steps[7]);
            Assert.AreEqual(LedgeMoveDirection.In, steps[8]);

            foreach (var kv in steps)
            {
                var fresh = Setup();
                var c = Place(fresh, 100, 0, Centre);
                LedgeRules.Apply(fresh, new LedgeMoveCardAction(0, c, kv.Value, new LedgePosition(0, kv.Key)));
                Assert.AreEqual(new LedgePosition(0, kv.Key), fresh.GetCardState(c).Position,
                    $"the listed step to space {kv.Key} ({kv.Value}) executes");
            }
        }

        [Test]
        public void An_occupied_touching_hex_is_not_listed()
        {
            var s = Setup();
            var card = Place(s, 100, 0, Centre);
            Place(s, 101, 0, new LedgePosition(0, 5));
            Place(s, 200, 0, new LedgePosition(0, 3));
            var listed = LedgeMovement.GetSteps(s, card).Select(st => st.Destination.SpaceId).ToArray();
            CollectionAssert.DoesNotContain(listed, 5);
            CollectionAssert.DoesNotContain(listed, 3);
        }

        // ---- 2. refusals mutate nothing ----

        [Test]
        public void A_non_touching_hex_is_refused_without_mutation()
        {
            var s = Setup();
            var card = Place(s, 100, 0, Centre);
            AssertRefusedInert(s, () => new LedgeMoveCardAction(0, card, LedgeMoveDirection.Out, new LedgePosition(0, 0)));
            Assert.IsTrue(LedgeMovement.TryExplainStepRejection(s, card, new LedgePosition(0, 0), out var why));
            Assert.AreEqual(LedgeStepRejection.NotAdjacent, why);
        }

        [Test]
        public void An_occupied_hex_is_refused_without_mutation_so_nothing_stacks()
        {
            var s = Setup();
            var card = Place(s, 100, 0, Centre);
            Place(s, 101, 0, new LedgePosition(0, 5));
            AssertRefusedInert(s, () => new LedgeMoveCardAction(0, card, LedgeMoveDirection.Right, new LedgePosition(0, 5)));
            Assert.IsTrue(LedgeMovement.TryExplainStepRejection(s, card, new LedgePosition(0, 5), out var why));
            Assert.AreEqual(LedgeStepRejection.Occupied, why);
        }

        [Test]
        public void Another_board_is_refused_even_the_facing_front_row_hex()
        {
            var s = Setup();
            var card = Place(s, 100, 0, new LedgePosition(0, 7));   // front row, facing (1,7)
            AssertRefusedInert(s, () => new LedgeMoveCardAction(0, card, LedgeMoveDirection.In, new LedgePosition(1, 7)));
            Assert.IsTrue(LedgeMovement.TryExplainStepRejection(s, card, new LedgePosition(1, 7), out var why));
            Assert.AreEqual(LedgeStepRejection.OtherZone, why);
        }

        [Test]
        public void A_card_standing_on_someone_elses_board_has_no_steps()
        {
            var s = Setup();
            var card = Place(s, 100, 0, new LedgePosition(1, 4));   // Alice's card on Bob's board
            CollectionAssert.IsEmpty(LedgeMovement.GetSteps(s, card).ToArray());
            AssertRefusedInert(s, () => new LedgeMoveCardAction(0, card, LedgeMoveDirection.Right, new LedgePosition(1, 5)));
            Assert.IsTrue(LedgeMovement.TryExplainStepRejection(s, card, new LedgePosition(1, 5), out var why));
            Assert.AreEqual(LedgeStepRejection.NotOwnBoard, why);
        }

        [Test]
        public void A_second_move_in_the_same_turn_is_refused_without_mutation()
        {
            var s = Setup();
            var card = Place(s, 100, 0, Centre);
            LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Right, new LedgePosition(0, 5)));
            // From space 5 (col 2, row 1): space 4 touches it again, and is empty now.
            AssertRefusedInert(s, () => new LedgeMoveCardAction(0, card, LedgeMoveDirection.Left, Centre));
            Assert.AreEqual(new LedgePosition(0, 5), s.GetCardState(card).Position);
        }

        [Test]
        public void A_wrong_direction_name_is_refused_without_mutation()
        {
            var s = Setup();
            var card = Place(s, 100, 0, Centre);
            AssertRefusedInert(s, () => new LedgeMoveCardAction(0, card, LedgeMoveDirection.Left, new LedgePosition(0, 5)));
        }

        [Test]
        public void A_planar_move_without_a_destination_is_refused_without_mutation()
        {
            foreach (var dir in new[] { LedgeMoveDirection.In, LedgeMoveDirection.Out,
                                        LedgeMoveDirection.Left, LedgeMoveDirection.Right })
            {
                var s = Setup();
                var card = Place(s, 100, 0, Centre);
                AssertRefusedInert(s, () => new LedgeMoveCardAction(0, card, dir));
            }
        }

        [Test]
        public void An_off_board_destination_is_refused_like_an_off_board_Fight_target()
        {
            var s = Setup();
            var card = Place(s, 100, 0, Centre);
            AssertRefusedInert(s, () => new LedgeMoveCardAction(0, card, LedgeMoveDirection.Right, new LedgePosition(0, 99)),
                typeof(ArgumentOutOfRangeException));
            AssertRefusedInert(s, () => new LedgeMoveCardAction(0, card, LedgeMoveDirection.Right, new LedgePosition(9, 0)));
        }

        [Test]
        public void Steps_follow_the_usual_step_owner_and_turn_gates()
        {
            var s = Setup();
            var card = Place(s, 100, 0, Centre);
            var bobs = Place(s, 200, 1, new LedgePosition(1, 4));

            s.SetTurnStep(LedgeTurnStep.CardPlacement);
            AssertRefusedInert(s, () => new LedgeMoveCardAction(0, card, LedgeMoveDirection.Right, new LedgePosition(0, 5)));
            s.SetTurnStep(LedgeTurnStep.Execution);
            AssertRefusedInert(s, () => new LedgeMoveCardAction(0, bobs, LedgeMoveDirection.Right, new LedgePosition(1, 5)));
            AssertRefusedInert(s, () => new LedgeMoveCardAction(1, bobs, LedgeMoveDirection.Right, new LedgePosition(1, 5)));
        }

        [Test]
        public void Only_planar_directions_take_a_destination()
        {
            var card = new LedgeCardId(100);
            Assert.Throws<ArgumentException>(
                () => new LedgeMoveCardAction(0, card, LedgeMoveDirection.Up, new LedgePosition(0, 5)));
            Assert.Throws<ArgumentException>(
                () => new LedgeMoveCardAction(0, card, LedgeMoveDirection.Over, new LedgePosition(0, 5)));
        }

        // ---- 3. one free move, shared with the posture ladder; not Fight's Down ----

        [Test]
        public void A_step_and_a_posture_change_share_the_one_free_move_either_way_round()
        {
            var s = Setup();
            var card = Place(s, 100, 0, Centre);
            LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Right, new LedgePosition(0, 5)));
            AssertRefusedInert(s, () => new LedgeMoveCardAction(0, card, LedgeMoveDirection.Down));

            var t = Setup();
            var other = Place(t, 100, 0, Centre);
            LedgeRules.Apply(t, new LedgeMoveCardAction(0, other, LedgeMoveDirection.Down));
            AssertRefusedInert(t, () => new LedgeMoveCardAction(0, other, LedgeMoveDirection.Right, new LedgePosition(0, 5)));
        }

        [Test]
        public void A_Fight_does_not_spend_the_free_move_and_a_step_does_not_pay_Down()
        {
            var s = Setup();
            var card = Place(s, 100, 0, new LedgePosition(0, 7));        // front row
            Place(s, 200, 1, new LedgePosition(1, 8), light: 5);         // off-column enemy front row

            LedgeRules.Apply(s, new LedgeFightAction(0, card, new LedgePosition(1, 8)));
            Assert.IsTrue(s.GetCardState(card).Orientation.IsKneeling(), "Fight paid its Down");
            Assert.IsFalse(s.GetCardState(card).HasUsedFreeMove, "Fight did not spend the free move");

            // (0,7) is (col 1, row 2): space 4 is touching, one row back.
            LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Out, Centre));
            Assert.AreEqual(Centre, s.GetCardState(card).Position, "the step still had its free move");
            Assert.IsTrue(s.GetCardState(card).Orientation.IsKneeling(), "the step changed no orientation");
        }

        [Test]
        public void The_allowance_returns_when_turns_advance()
        {
            var s = Setup();
            var card = Place(s, 100, 0, Centre);
            LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Right, new LedgePosition(0, 5)));
            s.AdvanceTurn();
            s.AdvanceTurn();
            s.SetTurnStep(LedgeTurnStep.Execution);
            LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Left, Centre));
            Assert.AreEqual(Centre, s.GetCardState(card).Position);
        }

        [Test]
        public void Stack_directions_are_still_unimplemented()
        {
            foreach (var dir in new[] { LedgeMoveDirection.Over, LedgeMoveDirection.Under })
            {
                var s = Setup();
                var card = Place(s, 100, 0, Centre);
                AssertRefusedInert(s, () => new LedgeMoveCardAction(0, card, dir), typeof(NotSupportedException));
            }
        }
    }
}
