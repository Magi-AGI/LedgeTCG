using System;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeRulesTests
    {
        private static LedgeGameState TwoPlayerState()
        {
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, ownerIndex: 0, width: 3, height: 3));
            s.AddZone(new LedgeZone(1, ownerIndex: 1, width: 3, height: 3));
            return s;
        }

        [Test]
        public void Initial_state_is_player0_turn0_cardplacement()
        {
            var s = TwoPlayerState();
            Assert.AreEqual(0, s.ActivePlayerIndex);
            Assert.AreEqual(0, s.TurnNumber);
            Assert.AreEqual(LedgeTurnStep.CardPlacement, s.TurnStep);
            Assert.IsTrue(s.ResolutionQueue.IsEmpty);
        }

        [Test]
        public void Pass_from_CardPlacement_advances_step_same_player()
        {
            var s = TwoPlayerState();
            LedgeRules.Apply(s, new LedgePassAction(0));

            Assert.AreEqual(LedgeTurnStep.EnergyPlacement, s.TurnStep);
            Assert.AreEqual(0, s.ActivePlayerIndex);
            Assert.AreEqual(0, s.TurnNumber);
        }

        [Test]
        public void Pass_from_EnergyPlacement_advances_to_Execution_same_player()
        {
            // CP004 decision #3 inserted Execution after EnergyPlacement.
            var s = TwoPlayerState();
            LedgeRules.Apply(s, new LedgePassAction(0));
            LedgeRules.Apply(s, new LedgePassAction(0));

            Assert.AreEqual(LedgeTurnStep.Execution, s.TurnStep);
            Assert.AreEqual(0, s.ActivePlayerIndex);
            Assert.AreEqual(0, s.TurnNumber);
        }

        [Test]
        public void Pass_from_Execution_rotates_player_and_resets_step()
        {
            var s = TwoPlayerState();
            LedgeRules.Apply(s, new LedgePassAction(0));
            LedgeRules.Apply(s, new LedgePassAction(0));
            LedgeRules.Apply(s, new LedgePassAction(0));

            Assert.AreEqual(LedgeTurnStep.CardPlacement, s.TurnStep);
            Assert.AreEqual(1, s.ActivePlayerIndex);
            Assert.AreEqual(0, s.TurnNumber);
        }

        [Test]
        public void Pass_from_an_unhandled_turn_step_throws_and_mutates_nothing()
        {
            // CP005 guard. ApplyPass used to route every step that was not
            // CardPlacement/EnergyPlacement through the rotate-and-draw
            // branch, so a future LedgeTurnStep value would silently end the
            // turn and deal a card instead of failing loudly. The assertions
            // below are deliberately about the absence of mutation — a throw
            // alone would not catch a half-applied rotation.
            var s = TwoPlayerState();
            s.Players[0].Deck.Add(new LedgeCardId(10));
            s.Players[1].Deck.Add(new LedgeCardId(20));
            var unhandled = (LedgeTurnStep)999;
            s.SetTurnStep(unhandled);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgePassAction(0)));

            Assert.AreEqual(unhandled, s.TurnStep, "Step must not advance");
            Assert.AreEqual(0, s.ActivePlayerIndex, "Turn must not rotate");
            Assert.AreEqual(0, s.TurnNumber);
            Assert.AreEqual(0, s.LightEnergyRemaining, "No budget may be granted");
            Assert.AreEqual(0, s.DarkEnergyRemaining);
            Assert.IsEmpty(s.Players[0].Hand, "No draw may fire");
            Assert.IsEmpty(s.Players[1].Hand);
        }

        [Test]
        public void Energy_budget_is_cleared_on_leaving_EnergyPlacement()
        {
            var s = TwoPlayerState();
            LedgeRules.Apply(s, new LedgePassAction(0));
            Assert.AreEqual(1, s.LightEnergyRemaining);
            Assert.AreEqual(1, s.DarkEnergyRemaining);

            LedgeRules.Apply(s, new LedgePassAction(0));

            Assert.AreEqual(LedgeTurnStep.Execution, s.TurnStep);
            Assert.AreEqual(0, s.LightEnergyRemaining, "Unspent energy does not carry into Execution");
            Assert.AreEqual(0, s.DarkEnergyRemaining);
        }

        [Test]
        public void Pass_cycle_back_to_player0_increments_TurnNumber()
        {
            var s = TwoPlayerState();
            // Three steps per player now: CP → EP → Execution → rotate.
            for (int i = 0; i < 3; i++) LedgeRules.Apply(s, new LedgePassAction(0));
            for (int i = 0; i < 3; i++) LedgeRules.Apply(s, new LedgePassAction(1));

            Assert.AreEqual(0, s.ActivePlayerIndex);
            Assert.AreEqual(1, s.TurnNumber);
            Assert.AreEqual(LedgeTurnStep.CardPlacement, s.TurnStep);
        }

        [Test]
        public void Action_from_wrong_player_is_rejected()
        {
            var s = TwoPlayerState();
            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgePassAction(1)));
            Assert.AreEqual(LedgeTurnStep.CardPlacement, s.TurnStep);
            Assert.AreEqual(0, s.ActivePlayerIndex);
        }

        [Test]
        public void Null_state_throws()
        {
            Assert.Throws<ArgumentNullException>(
                () => LedgeRules.Apply(null, new LedgePassAction(0)));
        }

        [Test]
        public void Null_action_throws()
        {
            var s = TwoPlayerState();
            Assert.Throws<ArgumentNullException>(() => LedgeRules.Apply(s, null));
        }

        [Test]
        public void LedgeAction_rejects_negative_player_index()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new LedgePassAction(-1));
        }
    }
}
