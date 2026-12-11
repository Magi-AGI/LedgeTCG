using System.Collections.Generic;
using Magi.LedgeBoardGame.Models;
using Magi.LedgeTCG.Demo;
using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.PlayMode
{
    /// v8 ask C, the ONE-SOURCE-OF-TRUTH contract: for every kind of target
    /// the live rules distinguish, the plain-language reason must (a) pick the
    /// branch the rules actually took and (b) agree with what the ENGINE then
    /// does when the action is submitted. A reason that says "can Fight"
    /// while the engine refuses — or the reverse — fails here.
    ///
    /// Each case runs on its own freshly built controller (submitting an
    /// action mutates the match).
    public class LedgeTargetReasonContractTests
    {
        // 7x7 zones; the front row is row 6, so space = 6 * 7 + column.
        private static readonly LedgePosition Attacker = new(0, 45);   // Alice, col 3 front
        private static readonly LedgePosition OwnAlly = new(0, 46);    // Alice, col 4 front (adjacent)
        private static readonly LedgePosition EmptyNext = new(0, 44);  // empty, col 2 front (adjacent)
        private static readonly LedgePosition Across = new(1, 45);     // Bob, col 3 front (cross-zone join)
        private static readonly LedgePosition Diagonal = new(1, 46);   // Bob, col 4 front (v9: in reach too)
        private static readonly LedgePosition NeutralAcross = new(2, 45); // Carol, col 3 front (joined)
        private static readonly LedgePosition BobBack = new(1, 3);     // Bob, col 3 BACK row (out of reach)
        private static readonly LedgePosition AliceBack = new(0, 3);   // Alice, col 3 BACK row
        private static readonly LedgePosition FarEmpty = new(0, 42);   // empty, col 0 front (not touching)
        private static readonly LedgePosition OtherEmpty = new(0, 38); // empty, col 3 row 5 (touching)
        private static readonly LedgePosition EnemyEmpty = new(1, 44); // empty, Bob's col 2 front

        private const LedgeOrientation Standing = LedgeOrientation.FaceUpUpright;
        private const LedgeOrientation Confused = LedgeOrientation.FaceUpUpsideDown;
        private const LedgeOrientation Unconscious = LedgeOrientation.FaceDownUpright;

        private readonly List<Object> created = new();

        [TearDown]
        public void DestroyCreated()
        {
            foreach (var obj in created)
                if (obj != null) Object.DestroyImmediate(obj);
            created.Clear();
        }

        [Test] public void Enemy_directly_across_is_legal_and_the_engine_accepts() =>
            Case(Standing, LedgeTurnStep.Execution, false, Across, LedgeReasonKind.FightLegalEnemy, "Can Fight Bob1");

        // v9 (CP024): the column no longer limits targeting — Lake's rule.
        [Test] public void Enemy_in_another_column_of_the_front_row_is_legal_and_the_engine_accepts() =>
            Case(Standing, LedgeTurnStep.Execution, false, Diagonal, LedgeReasonKind.FightLegalEnemy, "Can Fight Bob2");

        [Test] public void Equal_criteria_targets_are_explained_as_tied() =>
            Case(Standing, LedgeTurnStep.Execution, false, Diagonal, LedgeReasonKind.FightLegalEnemy, "Tied with Bob1");

        // v10: range counts rows from each side's RELATIVE front; BobBack
        // stands behind Bob's front line (Bob1/Bob2), so range 1 misses it.
        [Test] public void Enemy_off_the_front_row_is_out_of_reach_and_the_engine_refuses() =>
            Case(Standing, LedgeTurnStep.Execution, false, BobBack, LedgeReasonKind.OutOfRange, "behind Bob's front line");

        [Test] public void Own_adjacent_card_is_refused_as_your_own_side() =>
            Case(Standing, LedgeTurnStep.Execution, false, OwnAlly, LedgeReasonKind.AlliedSpace, "your own card");

        // ---- v9: empty hexes are the MOVE question ----

        [Test]
        public void Empty_touching_hex_is_a_legal_move_and_the_engine_moves_there()
        {
            var c = Build(Standing, LedgeTurnStep.Execution, false);
            var me = c.State.GetSpaceAt(Attacker).Cards.Top;
            var reason = ExplainVia(c, me, EmptyNext, out var options);
            Assert.AreEqual(LedgeReasonKind.MoveLegal, reason.Kind, reason.Text);
            Assert.IsTrue(reason.Legal);
            Assert.AreEqual(1, options.Count);
            Assert.AreEqual(LedgeActionKind.Step, options[0].Kind);
            StringAssert.Contains("Move here", reason.Text);
            StringAssert.Contains("free move", reason.Text);

            Assert.IsFalse(c.TryFight(me, EmptyNext), "an empty hex is never a Fight");
            Assert.IsTrue(c.TryApply(options[0].BuildMoveAction(c.State.ActivePlayerIndex)),
                "the engine accepts exactly the move the reason offered");
            Assert.AreEqual(EmptyNext, c.State.GetCardState(me).Position, "the card is on the new hex");
            Assert.IsTrue(c.State.GetSpaceAt(Attacker).Cards.IsEmpty, "and its old hex is empty");
        }

        [Test]
        public void A_second_move_is_explained_and_the_engine_refuses_it()
        {
            var c = Build(Standing, LedgeTurnStep.Execution, false);
            var me = c.State.GetSpaceAt(Attacker).Cards.Top;
            ExplainVia(c, me, EmptyNext, out var first);
            Assert.IsTrue(c.TryApply(first[0].BuildMoveAction(c.State.ActivePlayerIndex)));

            // From (col 2, row 6) the hex (col 2, row 5) — space 37 — touches.
            var next = new LedgePosition(0, 37);
            var reason = ExplainVia(c, me, next, out var none);
            Assert.AreEqual(LedgeReasonKind.MoveAlreadyUsed, reason.Kind, reason.Text);
            Assert.AreEqual(0, none.Count);
            StringAssert.Contains("already used its 1 free move", reason.Text);

            string before = Snapshot(c);
            Assert.IsTrue(LedgeMovement.TryClassify(c.State, EmptyNext, next, out var dir));
            Assert.IsFalse(c.TryApply(new LedgeMoveCardAction(0, me, dir, next)),
                "the engine refuses the second move too");
            Assert.AreEqual(before, Snapshot(c), "and nothing changed");
        }

        [Test]
        public void An_empty_hex_that_is_not_one_step_is_refused_by_reason_and_engine()
        {
            var c = Build(Standing, LedgeTurnStep.Execution, false);
            var me = c.State.GetSpaceAt(Attacker).Cards.Top;
            var reason = ExplainVia(c, me, FarEmpty, out var none);
            Assert.AreEqual(LedgeReasonKind.MoveNotTouching, reason.Kind, reason.Text);
            Assert.AreEqual(0, none.Count);
            StringAssert.Contains("one step", reason.Text);

            string before = Snapshot(c);
            Assert.IsFalse(c.TryApply(new LedgeMoveCardAction(0, me, LedgeMoveDirection.Left, FarEmpty)));
            Assert.AreEqual(before, Snapshot(c));
        }

        [Test]
        public void An_empty_hex_on_the_enemy_board_is_not_a_move()
        {
            var c = Build(Standing, LedgeTurnStep.Execution, false);
            var me = c.State.GetSpaceAt(Attacker).Cards.Top;
            var reason = ExplainVia(c, me, EnemyEmpty, out var none);
            Assert.AreEqual(LedgeReasonKind.MoveOffBoard, reason.Kind, reason.Text);
            Assert.AreEqual(0, none.Count);
            StringAssert.Contains("own board", reason.Text);

            string before = Snapshot(c);
            Assert.IsFalse(c.TryApply(new LedgeMoveCardAction(0, me, LedgeMoveDirection.In, EnemyEmpty)));
            Assert.AreEqual(before, Snapshot(c));
        }

        [Test]
        public void A_back_row_attacker_cannot_reach_across_the_seam()
        {
            var c = Build(Standing, LedgeTurnStep.Execution, false);
            var back = c.State.GetSpaceAt(AliceBack).Cards.Top;
            var reason = ExplainVia(c, back, Across, out var none);
            Assert.AreEqual(LedgeReasonKind.OutOfRange, reason.Kind, reason.Text);
            Assert.AreEqual(0, none.Count);
            // v10: the attacker's own depth behind ITS front line uses up range 1.
            StringAssert.Contains("behind your front line", reason.Text);
            StringAssert.Contains("range 1 is used up", reason.Text);

            string before = Snapshot(c);
            Assert.IsFalse(c.TryFight(back, Across), "the engine refuses it too");
            Assert.AreEqual(before, Snapshot(c));
        }

        [Test] public void Neutral_card_across_is_legal_and_marked_neutral() =>
            Case(Standing, LedgeTurnStep.Execution, true, NeutralAcross, LedgeReasonKind.FightLegalNeutral, "(neutral)");

        [Test] public void Confused_attacker_may_hit_its_own_adjacent_card() =>
            Case(Confused, LedgeTurnStep.Execution, false, OwnAlly, LedgeReasonKind.FightLegalConfusedAlly, "Confused");

        [Test] public void Unconscious_attacker_cannot_pay_the_down_cost() =>
            Case(Unconscious, LedgeTurnStep.Execution, false, Across, LedgeReasonKind.CannotPayDown, "can't pay Fight's cost");

        [Test] public void Fights_outside_the_execution_step_are_refused() =>
            Case(Standing, LedgeTurnStep.CardPlacement, false, Across, LedgeReasonKind.WrongStep, "Execution step");

        [Test]
        public void An_opponents_card_cannot_act_for_you()
        {
            var c = Build(Standing, LedgeTurnStep.Execution, false);
            var bobCard = c.State.GetSpaceAt(Across).Cards.Top;
            var reason = ExplainVia(c, bobCard, Attacker, out var options);
            Assert.AreEqual(LedgeReasonKind.NotYourCard, reason.Kind, reason.Text);
            Assert.IsFalse(reason.Legal);
            Assert.AreEqual(0, options.Count);
            StringAssert.Contains("Bob's card", reason.Text);
            Assert.IsFalse(c.TryFight(bobCard, Attacker), "the engine refuses it too");
        }

        [Test]
        public void Own_space_offers_the_posture_ladder_and_never_a_fight()
        {
            var c = Build(Standing, LedgeTurnStep.Execution, false);
            var me = c.State.GetSpaceAt(Attacker).Cards.Top;
            var reason = ExplainVia(c, me, Attacker, out var options);
            Assert.AreEqual(LedgeReasonKind.OwnSpaceActions, reason.Kind, reason.Text);
            Assert.IsTrue(reason.Legal);
            Assert.AreEqual(1, options.Count, "a Standing card can only drop a step");
            Assert.AreEqual(LedgeActionKind.MoveDown, options[0].Kind);
            StringAssert.Contains("can't Fight itself", reason.Text);
            StringAssert.Contains("free move", reason.Text);
            Assert.IsFalse(c.TryFight(me, Attacker), "attacking your own space is refused (OwnSpace)");
            Assert.IsTrue(c.TryApply(options[0].BuildMoveAction(c.State.ActivePlayerIndex)),
                "the posture change the reason offered is accepted");

            // Free move now spent: the reason must say so, and the engine agrees.
            var after = ExplainVia(c, me, Attacker, out var none);
            Assert.AreEqual(LedgeReasonKind.OwnSpaceNoActions, after.Kind, after.Text);
            Assert.AreEqual(0, none.Count);
            StringAssert.Contains("already used its 1 free move", after.Text);
            Assert.IsFalse(c.TryApply(new LedgeMoveCardAction(0, me, LedgeMoveDirection.Up)),
                "the engine refuses a second free move too");
        }

        [Test]
        public void Legal_reasons_separate_colour_ranking_from_legality()
        {
            var c = Build(Standing, LedgeTurnStep.Execution, false);
            var me = c.State.GetSpaceAt(Attacker).Cards.Top;
            var reason = ExplainVia(c, me, Across, out _);
            StringAssert.Contains(LedgeTargetReasons.ColourIsRankingOnly, reason.Text);
            StringAssert.Contains("never legality", reason.Text);
            var refused = ExplainVia(c, me, BobBack, out _);
            StringAssert.DoesNotContain("Can Fight", refused.Text, "a refusal never claims legality");
        }

        [Test]
        public void Reasons_use_card_names_and_no_internal_jargon()
        {
            var c = Build(Standing, LedgeTurnStep.Execution, true);
            var me = c.State.GetSpaceAt(Attacker).Cards.Top;
            var texts = new List<string>();
            foreach (var target in new[] { Across, Diagonal, OwnAlly, EmptyNext, NeutralAcross, Attacker,
                                           BobBack, FarEmpty, EnemyEmpty, OtherEmpty })
                texts.Add(ExplainVia(c, me, target, out _).Text);
            texts.Add(ExplainVia(c, c.State.GetSpaceAt(AliceBack).Cards.Top, Across, out _).Text);
            var wrongStep = Build(Standing, LedgeTurnStep.CardPlacement, false);
            texts.Add(ExplainVia(wrongStep, wrongStep.State.GetSpaceAt(Attacker).Cards.Top, Across, out _).Text);

            foreach (var text in texts)
            {
                foreach (var jargon in new[] { "matcher", "candidate", "OutOfRange", "AlliedSpace", "EmptySpace",
                                               "FaceUp", "FaceDown", "CardPlacement", "TurnStep",
                                               "NotAdjacent", "OtherZone", "NotOwnBoard", "Occupied",
                                               "column", "reach order" })
                    StringAssert.DoesNotContain(jargon, text, $"\"{text}\"");
                Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(text, @"\b(zone|space) \d"),
                    $"no internal board ids in \"{text}\"");
            }
            StringAssert.Contains("card placement", texts[texts.Count - 1]);
        }

        // ---------------- helpers ----------------

        private void Case(LedgeOrientation attackerOrientation, LedgeTurnStep step, bool carolNeutral,
            LedgePosition target, LedgeReasonKind expected, string mustContain)
        {
            var c = Build(attackerOrientation, step, carolNeutral);
            var me = c.State.GetSpaceAt(Attacker).Cards.Top;
            var reason = ExplainVia(c, me, target, out var options);

            Assert.AreEqual(expected, reason.Kind, reason.Text);
            Assert.AreEqual(options.Count > 0, reason.Legal,
                "the verdict is the production option list's, never re-derived");
            StringAssert.Contains(mustContain, reason.Text);

            // THE CONTRACT: the engine does exactly what the reason said.
            string before = Snapshot(c);
            bool accepted = c.TryFight(me, target);
            Assert.AreEqual(reason.Legal, accepted,
                $"reason said legal={reason.Legal} (\"{reason.Text}\") but the engine "
                + (accepted ? "accepted" : "refused") + " the Fight");
            if (!accepted) Assert.AreEqual(before, Snapshot(c), "a refused Fight changes nothing");
        }

        private static LedgeTargetReason ExplainVia(LedgeMatchController c, LedgeCardId source,
            LedgePosition target, out List<LedgeActionOption> options)
        {
            options = new List<LedgeActionOption>();
            new LedgeRulesActionOptionSource().Collect(c, source, target, options);
            return LedgeTargetReasons.Explain(c, true, source, target, options, id => NameOf(c, id));
        }

        private static string NameOf(LedgeMatchController c, LedgeCardId id) =>
            c.TryGetCardData(id, out var d) && d != null ? d.displayName : $"Card#{id.Value}";

        private LedgeMatchController Build(LedgeOrientation attackerOrientation, LedgeTurnStep step, bool carolNeutral)
        {
            var scenario = Track(ScriptableObject.CreateInstance<LedgeScenario>());
            scenario.startingTurnStep = step;
            scenario.zoneWidth = 7;
            scenario.zoneHeight = 7;
            scenario.players.Add(new LedgeScenario.PlayerConfig { displayName = "Alice" });
            scenario.players.Add(new LedgeScenario.PlayerConfig { displayName = "Bob" });
            scenario.players.Add(new LedgeScenario.PlayerConfig { displayName = "Carol" });

            Seat(scenario, "Alice1", 0, Attacker, attackerOrientation);
            Seat(scenario, "Alice2", 0, OwnAlly, Standing);
            Seat(scenario, "Bob1", 1, Across, Standing);
            Seat(scenario, "Bob2", 1, Diagonal, Standing);
            Seat(scenario, "Bob3", 1, BobBack, Standing);
            Seat(scenario, "Alice3", 0, AliceBack, Standing);
            Seat(scenario, "Carol1", 2, NeutralAcross, Standing);

            var go = Track(new GameObject("ReasonMatch"));
            go.SetActive(false);
            var c = go.AddComponent<LedgeMatchController>();
            c.EnableInput = false;
            c.Scenario = scenario;
            go.SetActive(true);
            c.Initialize();
            // Neutrality is a player property; the builder seats Carol in her
            // own zone first, then she is declared neutral.
            if (carolNeutral) c.State.Players[2].IsNeutral = true;
            return c;
        }

        private void Seat(LedgeScenario scenario, string name, int owner, LedgePosition pos, LedgeOrientation o)
        {
            var card = Track(ScriptableObject.CreateInstance<LedgeCard>());
            card.displayName = name;
            card.light = 5;
            card.colors.Add(LedgeColor.Rha);
            scenario.prePlaced.Add(new LedgeScenario.PrePlacedCard
            {
                card = card, ownerIndex = owner, zoneId = pos.ZoneId, spaceId = pos.SpaceId, orientation = o,
            });
        }

        private static string Snapshot(LedgeMatchController c)
        {
            var s = c.State;
            var sb = new System.Text.StringBuilder();
            foreach (var kv in s.CardStates)
                sb.Append(kv.Key.Value).Append(':').Append(kv.Value.Orientation)
                  .Append('@').Append(kv.Value.Position.ZoneId).Append('/').Append(kv.Value.Position.SpaceId)
                  .Append(kv.Value.HasUsedFreeMove ? "m" : "-").Append(';');
            foreach (var z in s.Zones)
                foreach (var sp in z.Grid.Spaces)
                    sb.Append(s.DarkCountAt(new LedgePosition(z.Index, sp.Id))).Append(',');
            return sb.ToString();
        }

        private T Track<T>(T obj) where T : Object
        {
            created.Add(obj);
            return obj;
        }
    }
}
