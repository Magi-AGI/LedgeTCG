using Magi.LedgeBoardGame.Models;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// v10 (CP025, Lake: "its energy should travel with it when a card
    /// moves") — energy belongs to the CARD. Moving a card carries its stack;
    /// the old hex keeps nothing; no other card gains anything.
    public class LedgeCardEnergyTests
    {
        private static LedgeGameState Board()
        {
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 7, 7));
            s.AddZone(new LedgeZone(1, 1, 7, 7));
            s.SetTurnStep(LedgeTurnStep.Execution);
            s.SetEncounterScale(3);
            return s;
        }

        private static LedgePosition A(int col, int row) => new(0, row * 7 + col);
        private static LedgePosition B(int col, int row) => new(1, row * 7 + col);

        private static LedgeCardId Put(LedgeGameState s, int id, int owner, LedgePosition pos,
            long light = 3000, long dark = 1000)
        {
            var cid = new LedgeCardId(id);
            s.PlaceCard(new LedgeCardState(cid, owner, LedgeOrientation.FaceUpUpright, pos, 0,
                light, dark, 2000));
            return cid;
        }

        [Test]
        public void Fight_damage_lands_on_the_card_and_travels_with_its_step()
        {
            var s = Board();
            var attacker = Put(s, 1, 1, B(3, 6), light: 0, dark: 2000);
            var target = Put(s, 2, 0, A(3, 6));
            s.SetActivePlayer(1);
            LedgeRules.Apply(s, new LedgeFightAction(1, attacker, A(3, 6)));
            Assert.AreEqual(2, s.GetCardState(target).Energy.DarkCount);

            // Alice's turn: the damaged card steps back one hex (Out).
            s.SetActivePlayer(0);
            LedgeRules.Apply(s, new LedgeMoveCardAction(0, target, LedgeMoveDirection.Out, A(3, 5)));

            Assert.AreEqual(A(3, 5), s.GetCardState(target).Position);
            Assert.AreEqual(2, s.GetCardState(target).Energy.DarkCount, "the counters came along");
            Assert.AreEqual(2, s.DarkCountAt(A(3, 5)));
            Assert.AreEqual(0, s.DarkCountAt(A(3, 6)) + s.LightCountAt(A(3, 6)), "nothing left on the old hex");
        }

        [Test]
        public void Moving_onto_a_stack_never_duplicates_or_merges_energy()
        {
            var s = Board();
            var mover = Put(s, 1, 0, A(2, 6));
            var resident = Put(s, 2, 0, A(4, 6));
            s.GetCardState(mover).Energy.ResolveEntry(Tone.Dark, 2);
            s.GetCardState(resident).Energy.ResolveEntry(Tone.Light, 1);

            s.MoveCard(mover, A(4, 6));

            Assert.AreEqual(2, s.GetCardState(mover).Energy.DarkCount);
            Assert.AreEqual(0, s.GetCardState(mover).Energy.LightCount);
            Assert.AreEqual(1, s.GetCardState(resident).Energy.LightCount);
            Assert.AreEqual(0, s.GetCardState(resident).Energy.DarkCount, "the resident gained nothing");
            Assert.AreEqual(2, s.DarkCountAt(A(4, 6)), "the hex reports its TOP card's counters");
        }

        [Test]
        public void A_destroyed_card_takes_its_counters_with_it_and_spares_its_neighbours()
        {
            var s = Board();
            var attacker = Put(s, 1, 1, B(3, 6), light: 0, dark: 2000);
            var victim = Put(s, 2, 0, A(3, 6), light: 2000);
            var neighbour = Put(s, 3, 0, A(4, 6));
            s.GetCardState(neighbour).Energy.ResolveEntry(Tone.Dark, 1);
            var victimState = s.GetCardState(victim);
            s.SetActivePlayer(1);

            LedgeRules.Apply(s, new LedgeFightAction(1, attacker, A(3, 6)));

            Assert.IsFalse(s.CardStates.ContainsKey(victim));
            Assert.IsTrue(victimState.Energy.IsEmpty);
            Assert.AreEqual(0, s.DarkCountAt(A(3, 6)));
            Assert.AreEqual(1, s.GetCardState(neighbour).Energy.DarkCount, "the neighbour keeps its own counter");
        }

        [Test]
        public void Placed_energy_goes_onto_the_top_card()
        {
            var s = Board();
            s.SetTurnStep(LedgeTurnStep.EnergyPlacement);
            s.GrantEnergyBudget(1, 1);
            var card = Put(s, 1, 0, A(3, 6));
            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, A(3, 6)));
            Assert.AreEqual(1, s.GetCardState(card).Energy.DarkCount);
        }
    }
}
