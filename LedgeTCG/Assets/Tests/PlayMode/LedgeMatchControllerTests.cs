using Magi.LedgeBoardGame.Models;
using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.PlayMode
{
    /// PlayMode smoke test for the M3.3 hot-seat driver. Exercises the
    /// TryApply dispatch path end-to-end: setup seeds two cores on the
    /// grid, Pass actions rotate step/turn, MoveEnergy writes through to
    /// the TokenStack, and a forced core removal stamps a winner.
    public class LedgeMatchControllerTests
    {
        private static LedgeMatchController BuildController()
        {
            var go = new GameObject("Match");
            go.SetActive(false);
            var controller = go.AddComponent<LedgeMatchController>();
            controller.EnableInput = false;
            go.SetActive(true);
            controller.Initialize();
            return controller;
        }

        [Test]
        public void Initialize_seeds_two_cores_on_the_grid()
        {
            var c = BuildController();
            try
            {
                Assert.AreEqual(2, c.State.Players.Count);
                Assert.AreEqual(2, c.State.Zones.Count);
                Assert.AreEqual(2, c.State.CardStates.Count);
                Assert.IsNotNull(c.State.Players[0].CoreCardId);
                Assert.IsNotNull(c.State.Players[1].CoreCardId);
                Assert.AreEqual(0, c.State.ActivePlayerIndex);
                Assert.AreEqual(LedgeTurnStep.CardPlacement, c.State.TurnStep);
                Assert.IsFalse(c.IsGameOver);
            }
            finally { Object.DestroyImmediate(c.gameObject); }
        }

        [Test]
        public void Pass_through_TryApply_advances_step_and_turn()
        {
            var c = BuildController();
            try
            {
                Assert.IsTrue(c.TryApply(new LedgePassAction(0)));
                Assert.AreEqual(LedgeTurnStep.EnergyPlacement, c.State.TurnStep);
                Assert.AreEqual(0, c.State.ActivePlayerIndex);

                Assert.IsTrue(c.TryApply(new LedgePassAction(0)));
                Assert.AreEqual(LedgeTurnStep.CardPlacement, c.State.TurnStep);
                Assert.AreEqual(1, c.State.ActivePlayerIndex);
            }
            finally { Object.DestroyImmediate(c.gameObject); }
        }

        [Test]
        public void MoveEnergy_onto_own_core_writes_to_TokenStack()
        {
            var c = BuildController();
            try
            {
                c.TryApply(new LedgePassAction(0));
                var coreId = c.State.Players[0].CoreCardId.Value;
                var corePos = c.State.GetCardState(coreId).Position;

                Assert.IsTrue(c.TryApply(new LedgeMoveEnergyAction(0, Tone.Light, corePos)));
                var stack = c.State.GetSpaceAt(corePos).Energy;
                Assert.AreEqual(1, stack.LightCount);
                Assert.AreEqual(Tone.Light, stack.BottomTone);
            }
            finally { Object.DestroyImmediate(c.gameObject); }
        }

        [Test]
        public void Rejected_action_leaves_state_unchanged_and_returns_false()
        {
            var c = BuildController();
            try
            {
                var before = c.State.TurnStep;
                // Wrong player — Bob acting during Alice's turn.
                Assert.IsFalse(c.TryApply(new LedgePassAction(1)));
                Assert.AreEqual(before, c.State.TurnStep);
                Assert.AreEqual(0, c.State.ActivePlayerIndex);
            }
            finally { Object.DestroyImmediate(c.gameObject); }
        }

        [Test]
        public void Forcing_core_removal_flips_IsGameOver_after_next_action()
        {
            var c = BuildController();
            try
            {
                var aliceCore = c.State.Players[0].CoreCardId.Value;
                c.State.RemoveCard(aliceCore);

                Assert.IsTrue(c.TryApply(new LedgePassAction(0)));
                Assert.IsTrue(c.IsGameOver);
                Assert.AreEqual(1, c.State.WinnerIndex);

                // Subsequent dispatch is ignored while the game is over.
                Assert.IsFalse(c.TryApply(new LedgePassAction(c.State.ActivePlayerIndex)));
            }
            finally { Object.DestroyImmediate(c.gameObject); }
        }
    }
}
