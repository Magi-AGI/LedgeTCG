using System;
using Magi.LedgeBoardGame.Models;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// CP004 Lake decision #1 — Fight target legality.
    ///
    ///   same non-neutral controller  => ally  => ILLEGAL
    ///   opponent controller          => enemy => legal
    ///   neutral-player controller    => neither ally nor enemy => legal
    ///
    /// Control is currently synonymous with ownership: the model has no
    /// separate controller field because Convert is unimplemented. When
    /// social conversion lands, "controlled by" is the concept that must
    /// drive these checks, not "owned by".
    ///
    /// Because destruction resolves against every card sharing a space,
    /// a space holding ANY ally is an illegal target — otherwise a Fight
    /// would be friendly fire on the stack.
    ///
    /// Also covers the rejected-Fight immutability guarantee Codex asked
    /// for in CP003: a rejected Fight must not Down the attacker, add
    /// energy, destroy or move cards, or flip game-over state.
    public class LedgeRulesFightTargetingTests
    {
        private static LedgeGameState Setup(out LedgePosition alicePos, out LedgePosition bobPos)
        {
            alicePos = new LedgePosition(0, 4);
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
            LedgeGameState s, int cardId, int ownerIndex, LedgePosition pos, long light = 0, long dark = 1)
        {
            var id = new LedgeCardId(cardId);
            s.PlaceCard(new LedgeCardState(
                id, ownerIndex, LedgeOrientation.FaceUpUpright, pos, stackIndex: 0, light, dark));
            return id;
        }

        // ---- ally / enemy / neutral ----

        [Test]
        public void Fighting_an_allied_card_is_illegal()
        {
            var s = Setup(out var alicePos, out _);
            var attacker = Place(s, 100, 0, new LedgePosition(0, 7));
            Place(s, 101, 0, alicePos, light: 1);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, alicePos)));
        }

        [Test]
        public void Fighting_your_own_core_is_illegal()
        {
            // The CP003 shortcut this replaces. Your core is your ally.
            var s = Setup(out var alicePos, out _);
            s.Players[0].CoreCardId = new LedgeCardId(101);
            var attacker = Place(s, 100, 0, new LedgePosition(0, 7));
            Place(s, 101, 0, alicePos, light: 1);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, alicePos)));
            Assert.IsFalse(s.IsGameOver, "An illegal Fight must not end the game");
        }

        [Test]
        public void Fighting_an_attackers_own_space_is_illegal()
        {
            // Self-targeting collapses to the ally rule: the attacker is
            // its own ally, so its space can never be a legal target.
            var s = Setup(out var alicePos, out _);
            var attacker = Place(s, 100, 0, alicePos, light: 1);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, alicePos)));
        }

        [Test]
        public void Fighting_an_enemy_card_is_legal()
        {
            var s = Setup(out _, out var bobPos);
            var attacker = Place(s, 100, 0, new LedgePosition(0, 7));
            Place(s, 200, 1, bobPos, light: 1);

            Assert.DoesNotThrow(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos)));
            Assert.IsFalse(s.CardStates.ContainsKey(new LedgeCardId(200)));
        }

        [Test]
        public void Fighting_a_neutral_players_card_is_legal()
        {
            var s = Setup(out _, out _);
            var neutral = new LedgePlayer(2, "Neutral") { IsNeutral = true };
            s.AddPlayer(neutral);
            s.AddZone(new LedgeZone(2, 2, 3, 3));
            var neutralPos = new LedgePosition(2, 7);
            var attacker = Place(s, 100, 0, new LedgePosition(0, 7));
            Place(s, 300, 2, neutralPos, light: 1);

            Assert.DoesNotThrow(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, neutralPos)));
            Assert.IsFalse(s.CardStates.ContainsKey(new LedgeCardId(300)));
        }

        [Test]
        public void A_neutral_players_own_cards_are_not_allies_of_each_other()
        {
            // Neutral creatures are "neither enemies nor allies", so even
            // a shared neutral controller does not confer allied status.
            var s = Setup(out _, out _);
            s.AddPlayer(new LedgePlayer(2, "Neutral") { IsNeutral = true });
            s.AddZone(new LedgeZone(2, 2, 3, 3));
            var attacker = Place(s, 300, 2, new LedgePosition(2, 4));
            Place(s, 301, 2, new LedgePosition(2, 7), light: 1);
            s.SetActivePlayer(2);

            Assert.DoesNotThrow(
                () => LedgeRules.Apply(s, new LedgeFightAction(2, attacker, new LedgePosition(2, 7))));
        }

        [Test]
        public void Players_default_to_non_neutral()
        {
            var p = new LedgePlayer(0, "Alice");
            Assert.IsFalse(p.IsNeutral, "Existing callers must keep the old semantics");
        }

        [Test]
        public void A_stack_containing_any_ally_is_an_illegal_target()
        {
            // Destruction resolves against the whole space, so a mixed
            // stack cannot be fought without hitting the ally too.
            var s = Setup(out _, out var bobPos);
            var attacker = Place(s, 100, 0, new LedgePosition(0, 7));
            Place(s, 200, 1, bobPos, light: 1);   // enemy
            Place(s, 101, 0, bobPos, light: 1);   // ally standing on Bob's zone

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos)));
            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(200)));
            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(101)));
        }

        // ---- rejected-Fight immutability (CP003 Codex note) ----

        [Test]
        public void Rejected_ally_Fight_leaves_attacker_and_target_untouched()
        {
            var s = Setup(out var alicePos, out _);
            var attacker = Place(s, 100, 0, new LedgePosition(0, 7));
            Place(s, 101, 0, alicePos, light: 1);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, alicePos)));

            AssertUntouched(s, attacker, alicePos, survivingTargetId: 101);
        }

        [Test]
        public void Rejected_empty_target_Fight_leaves_attacker_and_board_untouched()
        {
            var s = Setup(out _, out _);
            var attacker = Place(s, 100, 0, new LedgePosition(0, 7));
            var emptyPos = new LedgePosition(1, 7);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, emptyPos)));

            Assert.AreEqual(
                LedgeOrientation.FaceUpUpright, s.GetCardState(attacker).Orientation,
                "Rejected Fight must not spend the Down");
            Assert.AreEqual(0, s.DarkCountAt(emptyPos));
            Assert.IsFalse(s.IsGameOver);
        }

        [Test]
        public void Rejected_wrong_step_Fight_leaves_attacker_and_target_untouched()
        {
            var s = Setup(out _, out var bobPos);
            var attacker = Place(s, 100, 0, new LedgePosition(0, 7));
            Place(s, 200, 1, bobPos, light: 1);
            s.SetTurnStep(LedgeTurnStep.EnergyPlacement);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, bobPos)));

            AssertUntouched(s, attacker, bobPos, survivingTargetId: 200);
        }

        [Test]
        public void Rejected_unowned_attacker_Fight_leaves_attacker_and_target_untouched()
        {
            var s = Setup(out var alicePos, out var bobPos);
            Place(s, 100, 0, alicePos);
            var bobsCard = Place(s, 200, 1, bobPos, light: 1);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, bobsCard, alicePos)));

            Assert.AreEqual(
                LedgeOrientation.FaceUpUpright, s.GetCardState(bobsCard).Orientation);
            Assert.AreEqual(0, s.DarkCountAt(alicePos));
            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(100)));
        }

        private static void AssertUntouched(
            LedgeGameState s, LedgeCardId attacker, LedgePosition targetPos, int survivingTargetId)
        {
            Assert.AreEqual(
                LedgeOrientation.FaceUpUpright, s.GetCardState(attacker).Orientation,
                "Rejected Fight must not spend the Down");
            foreach (var cs in s.CardStates.Values)
            {
                Assert.AreEqual(0, cs.Energy.DarkCount, "Rejected Fight must not add energy");
                Assert.IsNull(cs.Energy.BottomTone);
            }
            Assert.IsTrue(
                s.CardStates.ContainsKey(new LedgeCardId(survivingTargetId)),
                "Rejected Fight must not destroy");
            Assert.IsEmpty(s.Players[0].Discard);
            Assert.IsEmpty(s.Players[1].Discard);
            Assert.IsFalse(s.IsGameOver);
        }
    }
}
