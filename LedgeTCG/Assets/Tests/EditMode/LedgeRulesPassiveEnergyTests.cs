using System;
using Magi.LedgeBoardGame.Models;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// CP003 Lake decision #1: energy accumulates passively, but a major
    /// state change (Destroy / Convert / Conceal) requires a declared
    /// action carrying intent. Passive MoveEnergy must therefore never
    /// destroy — not at the Light threshold and not past it. The energy
    /// simply sits on the space until some declared intent spends it.
    ///
    /// This is the inverse of the M4.4a behaviour it replaces, where any
    /// dark placement auto-resolved destruction. Destruction mechanics
    /// themselves are unchanged and now live behind Fight — see
    /// LedgeRulesFightTests and LedgeRulesDestructionTests.
    public class LedgeRulesPassiveEnergyTests
    {
        private static LedgeGameState SetupInEP(out LedgePosition centre)
        {
            centre = new LedgePosition(0, 4);
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            s.SetTurnStep(LedgeTurnStep.EnergyPlacement);
            s.GrantEnergyBudget(99, 99);
            return s;
        }

        private static void PlaceCard(
            LedgeGameState s, int cardId, int ownerIndex, LedgePosition pos, long light)
        {
            s.PlaceCard(new LedgeCardState(
                new LedgeCardId(cardId), ownerIndex,
                LedgeOrientation.FaceUpUpright, pos, stackIndex: 0, light));
        }

        [Test]
        public void Dark_placement_reaching_Light_threshold_does_not_destroy()
        {
            var s = SetupInEP(out var pos);
            PlaceCard(s, 100, 0, pos, light: 1);

            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, pos));

            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(100)),
                "Passive energy placement must not destroy without declared intent");
            Assert.IsEmpty(s.Players[0].Discard);
        }

        [Test]
        public void Dark_placement_reaching_Light_threshold_leaves_energy_accumulated()
        {
            // The old model cleared the space on breach. With no breach
            // resolution in the passive path there is nothing to clear:
            // the dark counter must still be sitting there afterwards.
            var s = SetupInEP(out var pos);
            PlaceCard(s, 100, 0, pos, light: 1);

            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, pos));

            var stack = s.GetSpaceAt(pos).Energy;
            Assert.AreEqual(1, stack.DarkCount, "Energy must accumulate, not clear");
            Assert.AreEqual(Tone.Dark, stack.BottomTone);
        }

        [Test]
        public void Dark_placement_far_past_threshold_still_does_not_destroy()
        {
            var s = SetupInEP(out var pos);
            PlaceCard(s, 100, 0, pos, light: 2);

            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, pos));
            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, pos));
            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, pos));

            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.AreEqual(3, s.GetSpaceAt(pos).Energy.DarkCount);
        }

        [Test]
        public void Passive_dark_on_a_core_does_not_end_the_game()
        {
            var s = SetupInEP(out var pos);
            s.Players[0].CoreCardId = new LedgeCardId(100);
            s.Players[1].CoreCardId = new LedgeCardId(200);
            PlaceCard(s, 100, 0, pos, light: 1);
            PlaceCard(s, 200, 1, new LedgePosition(1, 4), light: 1);

            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, pos));

            Assert.IsFalse(s.IsGameOver, "A core must not fall to passive accumulation");
            Assert.IsNull(s.WinnerIndex);
        }

        [Test]
        public void MoveEnergy_still_rejects_placement_outside_the_active_players_zone()
        {
            var s = SetupInEP(out _);
            var bobPos = new LedgePosition(1, 4);
            PlaceCard(s, 200, 1, bobPos, light: 5);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, bobPos)));
        }

        [Test]
        public void MoveEnergy_still_rejects_an_empty_target_space()
        {
            var s = SetupInEP(out _);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(
                    s, new LedgeMoveEnergyAction(0, Tone.Dark, new LedgePosition(0, 0))));
        }

        [Test]
        public void MoveEnergy_still_consumes_the_dark_budget()
        {
            var s = SetupInEP(out var pos);
            PlaceCard(s, 100, 0, pos, light: 5);
            s.GrantEnergyBudget(0, 1);

            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, pos));
            Assert.AreEqual(0, s.DarkEnergyRemaining);

            Assert.Throws<InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, pos)),
                "Dark budget is exhausted");
        }
    }
}
