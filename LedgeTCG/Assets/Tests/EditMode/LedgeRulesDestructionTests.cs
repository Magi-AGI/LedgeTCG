using Magi.LedgeBoardGame.Models;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// Threshold destruction mechanics (Physical mode). Every card whose
    /// Light threshold is at-or-below the space's dark magnitude is
    /// destroyed to its OWNER's discard. High Light = tougher, NOT
    /// healthier — the counter-intuitive inversion from the wiki damage
    /// model. The space's energy clears in a single reset event on any
    /// breach, not gradually.
    ///
    /// Trigger history: these originally fired from passive
    /// LedgeMoveEnergyAction. CP003 moved them behind the declared-intent
    /// LedgeFightAction (passive energy only accumulates now — see
    /// LedgeRulesPassiveEnergyTests). CP004 then moved Fight into the
    /// Execution phase and made allied targets illegal, so every target
    /// here is enemy-owned. The destruction mechanics themselves are
    /// unchanged throughout.
    public class LedgeRulesDestructionTests
    {
        private static LedgeGameState TwoPlayerSetupInExecution(out LedgePosition centre)
        {
            centre = new LedgePosition(0, 4);
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            s.SetTurnStep(LedgeTurnStep.Execution);
            s.GrantEnergyBudget(99, 99);
            return s;
        }

        private static void PlaceCard(
            LedgeGameState s, int cardId, int ownerIndex, LedgePosition pos, int light, int dark = 0)
        {
            s.PlaceCard(new LedgeCardState(
                new LedgeCardId(cardId),
                ownerIndex,
                LedgeOrientation.FaceUpUpright,
                pos,
                stackIndex: 0,
                light,
                dark));
        }

        /// Seats a standing card the acting player can spend a Down on.
        /// Light 0 keeps it out of every breach scan, so it never
        /// perturbs the assertion under test.
        private static LedgeCardId SeatAttacker(
            LedgeGameState s, int ownerIndex, LedgePosition at)
        {
            var id = new LedgeCardId(9000 + ownerIndex);
            // v10: a Fight hits for the attacker's printed Dark, so the
            // attacker carries Dark 1 = exactly one counter at Scale 0 — the
            // single-counter Fight these tests were written around. Light 0
            // keeps it out of the destruction question entirely.
            s.PlaceCard(new LedgeCardState(
                id, ownerIndex, LedgeOrientation.FaceUpUpright, at, stackIndex: 0, light: 0, dark: 1));
            return id;
        }

        [Test]
        public void Fight_reaching_Light_threshold_destroys_card_and_clears_energy()
        {
            var s = TwoPlayerSetupInExecution(out var pos);
            PlaceCard(s, 100, 1, pos, light: 1);
            var target = s.GetCardState(new LedgeCardId(100));
            var attacker = SeatAttacker(s, 0, new LedgePosition(0, 7));

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, pos));

            Assert.IsFalse(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.Contains(new LedgeCardId(100), s.Players[1].Discard);
            // v10: the counters were the destroyed CARD's, and left with it.
            Assert.IsTrue(target.Energy.IsEmpty, "Energy must clear on breach");
            Assert.IsNull(target.Energy.BottomTone);
            Assert.AreEqual(0, s.DarkCountAt(pos) + s.LightCountAt(pos), "no counters left on the hex");
        }

        [Test]
        public void Fight_below_Light_threshold_leaves_card_on_grid()
        {
            var s = TwoPlayerSetupInExecution(out var pos);
            PlaceCard(s, 100, 1, pos, light: 3);
            var attacker = SeatAttacker(s, 0, new LedgePosition(0, 7));

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, pos));

            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.IsEmpty(s.Players[1].Discard);
            var stack = s.GetCardState(new LedgeCardId(100)).Energy;
            Assert.AreEqual(1, stack.DarkCount);
            Assert.AreEqual(Tone.Dark, stack.BottomTone);
        }

        [Test]
        public void Stacked_cards_only_breached_threshold_is_destroyed()
        {
            var s = TwoPlayerSetupInExecution(out var pos);
            PlaceCard(s, 100, 1, pos, light: 1);
            PlaceCard(s, 101, 1, pos, light: 5);
            var attacker = SeatAttacker(s, 0, new LedgePosition(0, 7));

            // DarkCount=1 breaches Light=1 only; Light=5 survives. Energy
            // clears once even when only one card is destroyed.
            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, pos));

            Assert.IsFalse(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.Contains(new LedgeCardId(100), s.Players[1].Discard);
            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(101)));
            Assert.IsTrue(s.GetCardState(new LedgeCardId(101)).Energy.IsEmpty,
                "v10: the hit lands on the struck card only; its neighbour in the stack carries nothing");
        }

        [Test]
        public void Stacked_cards_only_the_struck_card_takes_the_hit()
        {
            // v10 (CP025): energy belongs to each card, so a Fight's counters
            // land on the ONE card it hits (the matcher's ranked occupant) —
            // not on a space shared by the whole stack. Before v10 both cards
            // here were destroyed by one space-wide counter.
            var s = TwoPlayerSetupInExecution(out var pos);
            PlaceCard(s, 100, 1, pos, light: 1);
            PlaceCard(s, 101, 1, pos, light: 1);
            var attacker = SeatAttacker(s, 0, new LedgePosition(0, 7));

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, pos));

            Assert.IsFalse(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.Contains(new LedgeCardId(100), s.Players[1].Discard);
            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(101)), "the other card was not hit");
            Assert.IsTrue(s.GetCardState(new LedgeCardId(101)).Energy.IsEmpty);
        }

        [Test]
        public void Destruction_restricted_to_space_touched_by_the_action()
        {
            var s = TwoPlayerSetupInExecution(out var touched);
            var other = new LedgePosition(0, 0);
            PlaceCard(s, 100, 1, touched, light: 1);
            PlaceCard(s, 200, 1, other, light: 1);
            var attacker = SeatAttacker(s, 0, new LedgePosition(0, 1));

            // Latent DarkCount on the untouched space — already at breach
            // level — must NOT trigger destruction. Only the touched space
            // runs the scan.
            var otherEnergy = s.TopCardEnergyAt(other);
            otherEnergy.SetCount(Tone.Dark, 5);
            otherEnergy.BottomTone = Tone.Dark;

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, touched));

            Assert.IsFalse(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(200)));
            Assert.AreEqual(5, otherEnergy.DarkCount);
        }

        [Test]
        public void Destruction_routes_to_card_owner_discard_regardless_of_zone()
        {
            // Edge case: Alice's card pre-placed on Bob's zone via a
            // scenario path. Bob fights it — legal, since it is enemy-owned
            // from Bob's side. Routing must follow the card's OwnerIndex,
            // not the zone owner.
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            s.SetActivePlayer(1);
            s.SetTurnStep(LedgeTurnStep.Execution);
            s.GrantEnergyBudget(1, 1);

            var bobZonePos = new LedgePosition(1, 4);
            s.PlaceCard(new LedgeCardState(
                new LedgeCardId(100),
                ownerIndex: 0,
                LedgeOrientation.FaceUpUpright,
                bobZonePos,
                stackIndex: 0,
                light: 1));
            var attacker = SeatAttacker(s, 1, new LedgePosition(1, 7));

            LedgeRules.Apply(s, new LedgeFightAction(1, attacker, bobZonePos));

            Assert.Contains(new LedgeCardId(100), s.Players[0].Discard);
            Assert.IsEmpty(s.Players[1].Discard);
        }

        [Test]
        public void Destroying_an_enemy_core_via_threshold_triggers_a_win()
        {
            // CP004: this used to have Alice fight her own core, which is
            // now illegal (allies). Rewritten as the real shape — Alice
            // kills Bob's core and wins.
            var s = new LedgeGameState();
            var alice = new LedgePlayer(0, "Alice") { CoreCardId = new LedgeCardId(100) };
            var bob = new LedgePlayer(1, "Bob") { CoreCardId = new LedgeCardId(200) };
            s.AddPlayer(alice);
            s.AddPlayer(bob);
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            s.PlaceCard(new LedgeCardState(
                new LedgeCardId(100), 0, LedgeOrientation.FaceUpUpright,
                new LedgePosition(0, 4), stackIndex: 0, light: 1));
            s.PlaceCard(new LedgeCardState(
                new LedgeCardId(200), 1, LedgeOrientation.FaceUpUpright,
                new LedgePosition(1, 7), stackIndex: 0, light: 1));
            s.SetTurnStep(LedgeTurnStep.Execution);
            s.GrantEnergyBudget(1, 1);
            var attacker = SeatAttacker(s, 0, new LedgePosition(0, 7));

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, new LedgePosition(1, 7)));

            Assert.IsTrue(s.IsGameOver);
            Assert.AreEqual(0, s.WinnerIndex);
            Assert.Contains(new LedgeCardId(200), s.Players[1].Discard);
        }

        [Test]
        public void Card_with_Light_zero_is_not_destroyed_by_a_Fight()
        {
            // Light=0 is the "no threshold set" sentinel (wiki import may
            // leave it unset). Treat as indestructible-by-threshold rather
            // than instantly-destroyed at DarkCount=0.
            var s = TwoPlayerSetupInExecution(out var pos);
            PlaceCard(s, 100, 1, pos, light: 0);
            var attacker = SeatAttacker(s, 0, new LedgePosition(0, 7));

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, pos));

            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.AreEqual(1, s.DarkCountAt(pos));
        }

        [Test]
        public void Light_placement_that_clears_Dark_leaves_the_space_neutral()
        {
            // Pre-seed DarkCount=1 under a Light=2 card. A Light placement
            // resolves against the Dark counter, clearing it. This only
            // ever exercised TokenStack tone resolution, never destruction,
            // so it stays on the passive MoveEnergy path in EnergyPlacement.
            var s = TwoPlayerSetupInExecution(out var pos);
            s.SetTurnStep(LedgeTurnStep.EnergyPlacement);
            PlaceCard(s, 100, 0, pos, light: 2);
            var energy = s.TopCardEnergyAt(pos);
            energy.SetCount(Tone.Dark, 1);
            energy.BottomTone = Tone.Dark;

            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Light, pos));

            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.AreEqual(0, energy.DarkCount);
            Assert.AreEqual(0, energy.LightCount);
        }

        [Test]
        public void PlayCard_seeds_Light_and_Dark_from_registered_card_stats()
        {
            // Integration: LedgeRules.ApplyPlayCard must look up the stats
            // registered by the scenario builder and seed them onto the
            // LedgeCardState so a later breach scan reads correct values.
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            var id = new LedgeCardId(100);
            s.Players[0].Hand.Add(id);
            s.RegisterCardStats(id, light: 3, dark: 2);

            LedgeRules.Apply(s, new LedgePlayCardAction(0, id, new LedgePosition(0, 4)));

            var cs = s.GetCardState(id);
            Assert.AreEqual(3, cs.Light);
            Assert.AreEqual(2, cs.Dark);
            Assert.AreEqual(0, cs.OwnerIndex);
        }

        [Test]
        public void PlayCard_without_registered_stats_defaults_to_zero_thresholds()
        {
            // Test fixtures that never register stats should still be able
            // to play cards — the values default to 0 (no threshold).
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            var id = new LedgeCardId(100);
            s.Players[0].Hand.Add(id);

            LedgeRules.Apply(s, new LedgePlayCardAction(0, id, new LedgePosition(0, 4)));

            var cs = s.GetCardState(id);
            Assert.AreEqual(0, cs.Light);
            Assert.AreEqual(0, cs.Dark);
        }
    }
}
