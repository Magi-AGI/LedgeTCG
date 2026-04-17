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
        public void Pass_from_EnergyPlacement_rotates_player_and_resets_step()
        {
            var s = TwoPlayerState();
            LedgeRules.Apply(s, new LedgePassAction(0));
            LedgeRules.Apply(s, new LedgePassAction(0));

            Assert.AreEqual(LedgeTurnStep.CardPlacement, s.TurnStep);
            Assert.AreEqual(1, s.ActivePlayerIndex);
            Assert.AreEqual(0, s.TurnNumber);
        }

        [Test]
        public void Pass_cycle_back_to_player0_increments_TurnNumber()
        {
            var s = TwoPlayerState();
            LedgeRules.Apply(s, new LedgePassAction(0));
            LedgeRules.Apply(s, new LedgePassAction(0));
            LedgeRules.Apply(s, new LedgePassAction(1));
            LedgeRules.Apply(s, new LedgePassAction(1));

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
