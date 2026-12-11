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

                // CP004 decision #3: Execution sits between EnergyPlacement
                // and the rotation to the next player.
                Assert.IsTrue(c.TryApply(new LedgePassAction(0)));
                Assert.AreEqual(LedgeTurnStep.Execution, c.State.TurnStep);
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
                var stack = c.State.TopCardEnergyAt(corePos);   // v10: energy is on the card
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

        [Test]
        public void Full_turn_cycle_drives_draw_play_energy_pass_through_controller()
        {
            // Scenario-driven setup so both players have a small deck.
            // The controller must: draw Alice's opening card, accept a
            // PlayCard into her zone, rotate into EP and grant (1,1)
            // budget, accept a MoveEnergy onto the just-played card,
            // then rotate turn to Bob who also receives a draw.
            var aliceCore = ScriptableObject.CreateInstance<LedgeCard>();
            aliceCore.displayName = "AliceCore";
            var bobCore = ScriptableObject.CreateInstance<LedgeCard>();
            bobCore.displayName = "BobCore";
            var aliceDeck1 = ScriptableObject.CreateInstance<LedgeCard>();
            aliceDeck1.displayName = "AliceDeck1";
            var bobDeck1 = ScriptableObject.CreateInstance<LedgeCard>();
            bobDeck1.displayName = "BobDeck1";

            var scenario = ScriptableObject.CreateInstance<LedgeScenario>();
            scenario.zoneWidth = 3;
            scenario.zoneHeight = 3;
            scenario.players.Add(new LedgeScenario.PlayerConfig
            {
                displayName = "Alice",
                coreCard = aliceCore,
                deckList = { aliceDeck1 },
            });
            scenario.players.Add(new LedgeScenario.PlayerConfig
            {
                displayName = "Bob",
                coreCard = bobCore,
                deckList = { bobDeck1 },
            });

            var go = new GameObject("Match");
            go.SetActive(false);
            var c = go.AddComponent<LedgeMatchController>();
            c.EnableInput = false;
            c.Scenario = scenario;
            go.SetActive(true);
            c.Initialize();

            try
            {
                // Draw-at-turn-start fired during Initialize.
                Assert.AreEqual(1, c.State.Players[0].Hand.Count);
                var drawn = c.State.Players[0].Hand[0];

                // Alice plays her drawn card into her own zone (space 0).
                var playPos = new LedgePosition(0, 0);
                Assert.IsTrue(c.TryApply(new LedgePlayCardAction(0, drawn, playPos)));
                Assert.AreEqual(0, c.State.Players[0].Hand.Count);
                Assert.IsTrue(c.State.CardStates.ContainsKey(drawn));
                Assert.AreEqual(playPos, c.State.GetCardState(drawn).Position);

                // Pass → EnergyPlacement. Budget is granted (1, 1).
                Assert.IsTrue(c.TryApply(new LedgePassAction(0)));
                Assert.AreEqual(LedgeTurnStep.EnergyPlacement, c.State.TurnStep);
                Assert.AreEqual(1, c.State.LightEnergyRemaining);
                Assert.AreEqual(1, c.State.DarkEnergyRemaining);

                // Place light energy onto the just-played card.
                Assert.IsTrue(c.TryApply(new LedgeMoveEnergyAction(0, Tone.Light, playPos)));
                Assert.AreEqual(1, c.State.LightCountAt(playPos));
                Assert.AreEqual(0, c.State.LightEnergyRemaining);

                // Pass out of EP → Execution, then out of Execution →
                // rotate to Bob; Bob draws his opening card.
                Assert.IsTrue(c.TryApply(new LedgePassAction(0)));
                Assert.AreEqual(LedgeTurnStep.Execution, c.State.TurnStep);
                Assert.IsTrue(c.TryApply(new LedgePassAction(0)));
                Assert.AreEqual(1, c.State.ActivePlayerIndex);
                Assert.AreEqual(LedgeTurnStep.CardPlacement, c.State.TurnStep);
                Assert.AreEqual(1, c.State.Players[1].Hand.Count);
                // Alice's budget has been cleared; Bob's CP has no budget.
                Assert.AreEqual(0, c.State.LightEnergyRemaining);
                Assert.AreEqual(0, c.State.DarkEnergyRemaining);
            }
            finally { Object.DestroyImmediate(c.gameObject); }
        }
    }
}
