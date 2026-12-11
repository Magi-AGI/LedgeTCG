using System;
using Magi.LedgeBoardGame.Models;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// CP007 Lake decision — movement is a free Execution action, and it is
    /// what makes the Down price renewable:
    ///
    ///   "During the execution phase, it's possible for cards to perform
    ///    multiple actions. The most basic type of action is movement...
    ///    as a free move. This is analogous to the untap step in MTG... the
    ///    down cost can be paid this turn to attack, and then undone next
    ///    turn, allowing the creature to attack (and down itself) again,
    ///    without risking that it turns upside down."
    ///
    /// CP007r bounds that: **one free movement per card per turn**. The
    /// distinction the tests below pin is ONE recovery, not unlimited
    /// recovery. A card may Fight, spend its single free move to stand back
    /// up, and Fight again — but it cannot stand up a second time in the
    /// same turn, so Fight → Up → Fight → Up → … terminates.
    ///
    /// Fight's own Down is a Fight COST, not a movement, so fighting never
    /// consumes the movement allowance. A voluntary MoveCard(Down) does.
    ///
    /// This file pins the ORIENTATION directions (Up, Down). Since v9 the
    /// planar directions (In, Out, Left, Right) are a real one-hex step —
    /// see LedgeRulesPlanarMoveTests — and only the stack directions (Over,
    /// Under) still throw NotSupportedException rather than silently doing
    /// nothing.
    ///
    /// Confused-state targeting (an upside-down card being unable to tell
    /// allies from enemies) is explicitly NOT part of this slice.
    public class LedgeRulesMoveCardTests
    {
        private static LedgeGameState Setup(out LedgePosition alicePos, out LedgePosition bobPos)
        {
            alicePos = new LedgePosition(0, 7);
            bobPos = new LedgePosition(1, 7);
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            s.SetTurnStep(LedgeTurnStep.Execution);
            return s;
        }

        /// v10: Dark 1 = one counter at Scale 0 (cards hit for printed Dark).
        private static LedgeCardId Place(
            LedgeGameState s, int cardId, int ownerIndex, LedgePosition pos,
            long light = 0, LedgeOrientation o = LedgeOrientation.FaceUpUpright, long dark = 1)
        {
            var id = new LedgeCardId(cardId);
            s.PlaceCard(new LedgeCardState(id, ownerIndex, o, pos, stackIndex: 0, light, dark));
            return id;
        }

        // ---- 1. Up restores the ladder, free of charge ----

        [Test]
        public void Up_during_Execution_restores_kneeling_to_standing()
        {
            var s = Setup(out var alicePos, out _);
            var card = Place(s, 100, 0, alicePos, o: LedgeOrientation.FaceUpSideRight);

            LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Up));

            Assert.AreEqual(LedgeOrientation.FaceUpUpright, s.GetCardState(card).Orientation);
        }

        [Test]
        public void Up_costs_no_energy_and_does_not_advance_the_turn()
        {
            var s = Setup(out var alicePos, out _);
            s.GrantEnergyBudget(1, 1);
            var card = Place(s, 100, 0, alicePos, o: LedgeOrientation.FaceUpSideRight);

            LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Up));

            Assert.AreEqual(1, s.LightEnergyRemaining, "Movement is free");
            Assert.AreEqual(1, s.DarkEnergyRemaining, "Movement is free");
            Assert.AreEqual(LedgeTurnStep.Execution, s.TurnStep, "Movement is not a Pass");
            Assert.AreEqual(0, s.ActivePlayerIndex);
            Assert.AreEqual(0, s.TurnNumber);
        }

        [Test]
        public void Up_does_not_move_the_card_on_the_grid()
        {
            // Up is the orientation rung, not planar movement.
            var s = Setup(out var alicePos, out _);
            var card = Place(s, 100, 0, alicePos, o: LedgeOrientation.FaceUpSideRight);

            LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Up));

            Assert.AreEqual(alicePos, s.GetCardState(card).Position);
            Assert.AreEqual(0, s.GetCardState(card).StackIndex);
        }

        [Test]
        public void Down_is_also_available_as_a_free_move()
        {
            var s = Setup(out var alicePos, out _);
            var card = Place(s, 100, 0, alicePos);

            LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Down));

            Assert.AreEqual(LedgeOrientation.FaceUpSideRight, s.GetCardState(card).Orientation);
        }

        // ---- 2. The economy rule: Fight, recover, Fight again ----

        [Test]
        public void Fight_then_Up_then_Fight_then_second_Up_is_rejected_until_next_turn()
        {
            // The heart of CP007r. One free move buys exactly ONE recovery,
            // so the card gets a second Fight but cannot then stand up again
            // this turn. That is what terminates Fight -> Up -> Fight -> Up.
            var s = Setup(out var alicePos, out var bobPos);
            var attacker = Place(s, 100, 0, alicePos);
            Place(s, 200, 1, bobPos, light: 5);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos));
            Assert.IsTrue(s.GetCardState(attacker).Orientation.IsKneeling());

            LedgeRules.Apply(s, new LedgeMoveCardAction(0, attacker, LedgeMoveDirection.Up));
            Assert.IsTrue(s.GetCardState(attacker).Orientation.IsStandingUp());

            // Fight costs a Down, not a movement — so this is still legal
            // even though the free move is now spent.
            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos));
            Assert.IsTrue(s.GetCardState(attacker).Orientation.IsKneeling());
            Assert.AreEqual(2, s.DarkCountAt(bobPos), "Both Fights landed");

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(
                    s, new LedgeMoveCardAction(0, attacker, LedgeMoveDirection.Up)),
                "the card's one free movement was already spent this turn");

            Assert.IsTrue(s.GetCardState(attacker).Orientation.IsKneeling(),
                "rejected move must not change orientation");
            Assert.AreEqual(2, s.DarkCountAt(bobPos),
                "rejected move must not add energy");
        }

        [Test]
        public void Fight_does_not_consume_the_free_move_allowance()
        {
            // Fight pays its own Down. If that also burned the movement
            // allowance, a card could never recover after attacking and the
            // across-turn oscillation Lake described would be impossible.
            var s = Setup(out var alicePos, out var bobPos);
            var attacker = Place(s, 100, 0, alicePos);
            Place(s, 200, 1, bobPos, light: 5);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos));

            Assert.DoesNotThrow(
                () => LedgeRules.Apply(
                    s, new LedgeMoveCardAction(0, attacker, LedgeMoveDirection.Up)),
                "Fight's Down is a cost, not a movement");
            Assert.IsTrue(s.GetCardState(attacker).Orientation.IsStandingUp());
        }

        [Test]
        public void Voluntary_Down_consumes_the_free_move_allowance()
        {
            // Down and Up draw on the same single allowance, so choosing to
            // kneel voluntarily forfeits the recovery for that turn.
            var s = Setup(out var alicePos, out _);
            var card = Place(s, 100, 0, alicePos);

            LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Down));
            Assert.IsTrue(s.GetCardState(card).Orientation.IsKneeling());

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(
                    s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Up)),
                "the free movement was spent on the voluntary Down");

            Assert.IsTrue(s.GetCardState(card).Orientation.IsKneeling());
        }

        [Test]
        public void Free_move_allowance_resets_on_turn_advance()
        {
            var s = Setup(out var alicePos, out _);
            var card = Place(s, 100, 0, alicePos);

            LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Down));
            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(
                    s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Up)));

            // Round the table and back to Alice's Execution.
            LedgeRules.Apply(s, new LedgePassAction(0));
            for (int i = 0; i < 3; i++) LedgeRules.Apply(s, new LedgePassAction(1));
            LedgeRules.Apply(s, new LedgePassAction(0));
            LedgeRules.Apply(s, new LedgePassAction(0));
            Assert.AreEqual(LedgeTurnStep.Execution, s.TurnStep);
            Assert.AreEqual(0, s.ActivePlayerIndex);

            Assert.DoesNotThrow(
                () => LedgeRules.Apply(
                    s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Up)),
                "the allowance refreshes when turns advance");
            Assert.IsTrue(s.GetCardState(card).Orientation.IsStandingUp());
        }

        [Test]
        public void A_rejected_move_does_not_spend_the_allowance()
        {
            // Up from standing is illegal by orientation. It must not quietly
            // burn the allowance on the way out, or the card would lose its
            // move to a no-op.
            var s = Setup(out var alicePos, out _);
            var card = Place(s, 100, 0, alicePos);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(
                    s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Up)));

            Assert.DoesNotThrow(
                () => LedgeRules.Apply(
                    s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Down)),
                "the failed Up must not have consumed the allowance");
            Assert.IsTrue(s.GetCardState(card).Orientation.IsKneeling());
        }

        [Test]
        public void An_unsupported_direction_does_not_spend_the_allowance()
        {
            var s = Setup(out var alicePos, out _);
            var card = Place(s, 100, 0, alicePos);

            // v9: Left is a real planar step now; Over (stacking) is still
            // unimplemented, so it carries this test's intent.
            Assert.Throws<NotSupportedException>(
                () => LedgeRules.Apply(
                    s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Over)));

            Assert.DoesNotThrow(
                () => LedgeRules.Apply(
                    s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Down)));
        }

        [Test]
        public void Down_cost_paid_this_turn_can_be_undone_next_turn()
        {
            // Lake's phrasing was across turns, so pin that shape too: Alice
            // fights, the turn cycles all the way back to her Execution, and
            // she stands the card up ready to fight again.
            var s = Setup(out var alicePos, out var bobPos);
            var attacker = Place(s, 100, 0, alicePos);
            Place(s, 200, 1, bobPos, light: 9);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos));
            Assert.IsTrue(s.GetCardState(attacker).Orientation.IsKneeling());

            // Alice ends Execution; Bob takes a full turn; Alice returns to
            // her own Execution step.
            LedgeRules.Apply(s, new LedgePassAction(0));
            for (int i = 0; i < 3; i++) LedgeRules.Apply(s, new LedgePassAction(1));
            LedgeRules.Apply(s, new LedgePassAction(0));
            LedgeRules.Apply(s, new LedgePassAction(0));
            Assert.AreEqual(LedgeTurnStep.Execution, s.TurnStep);
            Assert.AreEqual(0, s.ActivePlayerIndex);

            LedgeRules.Apply(s, new LedgeMoveCardAction(0, attacker, LedgeMoveDirection.Up));
            Assert.IsTrue(s.GetCardState(attacker).Orientation.IsStandingUp());

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos));
            Assert.IsTrue(s.GetCardState(attacker).Orientation.IsKneeling());
        }

        // ---- 3 & 4. Rejections leave state untouched ----

        [Test]
        public void Up_is_rejected_outside_Execution_and_mutates_nothing()
        {
            foreach (var step in new[] { LedgeTurnStep.CardPlacement, LedgeTurnStep.EnergyPlacement })
            {
                var s = Setup(out var alicePos, out _);
                s.SetTurnStep(step);
                var card = Place(s, 100, 0, alicePos, o: LedgeOrientation.FaceUpSideRight);

                Assert.Throws<InvalidOperationException>(
                    () => LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Up)));

                Assert.AreEqual(
                    LedgeOrientation.FaceUpSideRight, s.GetCardState(card).Orientation,
                    $"Rejected during {step} must not move the ladder");
                Assert.AreEqual(step, s.TurnStep);
            }
        }

        [Test]
        public void Up_is_rejected_for_another_players_card_and_mutates_nothing()
        {
            var s = Setup(out _, out var bobPos);
            var bobsCard = Place(s, 200, 1, bobPos, o: LedgeOrientation.FaceUpSideRight);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeMoveCardAction(0, bobsCard, LedgeMoveDirection.Up)));

            Assert.AreEqual(
                LedgeOrientation.FaceUpSideRight, s.GetCardState(bobsCard).Orientation);
        }

        [Test]
        public void Move_is_rejected_from_the_inactive_player()
        {
            var s = Setup(out _, out var bobPos);
            var bobsCard = Place(s, 200, 1, bobPos, o: LedgeOrientation.FaceUpSideRight);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeMoveCardAction(1, bobsCard, LedgeMoveDirection.Up)));
        }

        [Test]
        public void Move_is_rejected_for_a_card_that_is_not_on_the_grid()
        {
            var s = Setup(out _, out _);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(
                    s, new LedgeMoveCardAction(0, new LedgeCardId(999), LedgeMoveDirection.Up)));
        }

        [Test]
        public void Up_from_standing_is_rejected_and_mutates_nothing()
        {
            var s = Setup(out var alicePos, out _);
            var card = Place(s, 100, 0, alicePos);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Up)));

            Assert.AreEqual(LedgeOrientation.FaceUpUpright, s.GetCardState(card).Orientation);
        }

        [Test]
        public void Up_from_face_down_is_rejected_because_that_would_be_a_Reveal()
        {
            // Face-up/face-down is Reveal/Conceal — a Mental MAJOR state
            // change, which CP003 decision #1 reserves for declared intent.
            // A free move must not perform one.
            var s = Setup(out var alicePos, out _);
            var card = Place(s, 100, 0, alicePos, o: LedgeOrientation.FaceDownUpright);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, LedgeMoveDirection.Up)));

            Assert.AreEqual(
                LedgeOrientation.FaceDownUpright, s.GetCardState(card).Orientation);
        }

        // ---- 5. Unimplemented directions fail loudly ----

        [Test]
        public void Stack_directions_throw_NotSupported()
        {
            foreach (var dir in new[] { LedgeMoveDirection.Over, LedgeMoveDirection.Under })
            {
                var s = Setup(out var alicePos, out _);
                var card = Place(s, 100, 0, alicePos);

                Assert.Throws<NotSupportedException>(
                    () => LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, dir)),
                    $"{dir} is not implemented yet and must not silently no-op");
                Assert.AreEqual(
                    LedgeOrientation.FaceUpUpright, s.GetCardState(card).Orientation);
                Assert.AreEqual(alicePos, s.GetCardState(card).Position);
            }
        }

        [Test]
        public void Planar_directions_without_a_destination_are_refused_and_move_nothing()
        {
            // v9: planar steps are implemented, but only as a named
            // destination hex — the bare direction cannot pick one of six
            // neighbours, so it is a refused action, not a NotSupported one.
            foreach (var dir in new[]
                     {
                         LedgeMoveDirection.In, LedgeMoveDirection.Out,
                         LedgeMoveDirection.Left, LedgeMoveDirection.Right,
                     })
            {
                var s = Setup(out var alicePos, out _);
                var card = Place(s, 100, 0, alicePos);

                Assert.Throws<InvalidOperationException>(
                    () => LedgeRules.Apply(s, new LedgeMoveCardAction(0, card, dir)));
                Assert.AreEqual(alicePos, s.GetCardState(card).Position);
                Assert.IsFalse(s.GetCardState(card).HasUsedFreeMove,
                    "a refused step must not spend the allowance");
            }
        }
    }
}
