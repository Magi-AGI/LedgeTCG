using Magi.LedgeBoardGame.Models;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// Threshold destruction (M4.4a, Physical mode). After every energy
    /// mutation on a hex-space, every card whose Light threshold is at-
    /// or-below the space's current DarkCount is destroyed to its owner's
    /// discard. High Light = tougher, NOT healthier — the counter-
    /// intuitive inversion from the wiki damage model. The space's energy
    /// clears in a single reset event on any breach, not gradually.
    public class LedgeRulesDestructionTests
    {
        private static LedgeGameState TwoPlayerSetupInEP(out LedgePosition aliceCentre)
        {
            aliceCentre = new LedgePosition(0, 4);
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

        [Test]
        public void Dark_placement_reaching_Light_threshold_destroys_card_and_clears_energy()
        {
            var s = TwoPlayerSetupInEP(out var pos);
            PlaceCard(s, 100, 0, pos, light: 1);

            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, pos));

            Assert.IsFalse(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.Contains(new LedgeCardId(100), s.Players[0].Discard);
            var stack = s.GetSpaceAt(pos).Energy;
            Assert.IsTrue(stack.IsEmpty, "Energy must clear on breach");
            Assert.IsNull(stack.BottomTone);
        }

        [Test]
        public void Dark_placement_below_Light_threshold_leaves_card_on_grid()
        {
            var s = TwoPlayerSetupInEP(out var pos);
            PlaceCard(s, 100, 0, pos, light: 3);

            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, pos));

            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.IsEmpty(s.Players[0].Discard);
            var stack = s.GetSpaceAt(pos).Energy;
            Assert.AreEqual(1, stack.DarkCount);
            Assert.AreEqual(Tone.Dark, stack.BottomTone);
        }

        [Test]
        public void Stacked_cards_only_breached_threshold_is_destroyed()
        {
            var s = TwoPlayerSetupInEP(out var pos);
            PlaceCard(s, 100, 0, pos, light: 1);
            PlaceCard(s, 101, 0, pos, light: 5);

            // DarkCount=1 breaches Light=1 only; Light=5 survives. Energy
            // clears once even when only one card is destroyed.
            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, pos));

            Assert.IsFalse(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.Contains(new LedgeCardId(100), s.Players[0].Discard);
            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(101)));
            Assert.IsTrue(s.GetSpaceAt(pos).Energy.IsEmpty);
        }

        [Test]
        public void Stacked_cards_both_breached_both_destroyed_with_single_energy_clear()
        {
            var s = TwoPlayerSetupInEP(out var pos);
            PlaceCard(s, 100, 0, pos, light: 1);
            PlaceCard(s, 101, 0, pos, light: 1);

            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, pos));

            Assert.IsFalse(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.IsFalse(s.CardStates.ContainsKey(new LedgeCardId(101)));
            Assert.Contains(new LedgeCardId(100), s.Players[0].Discard);
            Assert.Contains(new LedgeCardId(101), s.Players[0].Discard);
            Assert.IsTrue(s.GetSpaceAt(pos).Energy.IsEmpty);
        }

        [Test]
        public void Destruction_restricted_to_space_touched_by_the_action()
        {
            var s = TwoPlayerSetupInEP(out var touched);
            var other = new LedgePosition(0, 0);
            PlaceCard(s, 100, 0, touched, light: 1);
            PlaceCard(s, 200, 0, other, light: 1);

            // Latent DarkCount on the untouched space — already at breach
            // level — must NOT trigger destruction. Only the touched space
            // runs the scan.
            var otherSpace = s.GetSpaceAt(other);
            otherSpace.Energy.SetCount(Tone.Dark, 5);
            otherSpace.Energy.BottomTone = Tone.Dark;

            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, touched));

            Assert.IsFalse(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(200)));
            Assert.AreEqual(5, otherSpace.Energy.DarkCount);
        }

        [Test]
        public void Destruction_routes_to_card_owner_discard_regardless_of_zone()
        {
            // Edge case: Alice's card pre-placed on Bob's zone via a
            // scenario path. Bob acts and breaches it. Routing must follow
            // the card's OwnerIndex, not the zone owner.
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            s.SetActivePlayer(1);
            s.SetTurnStep(LedgeTurnStep.EnergyPlacement);
            s.GrantEnergyBudget(1, 1);

            var bobZonePos = new LedgePosition(1, 4);
            s.PlaceCard(new LedgeCardState(
                new LedgeCardId(100),
                ownerIndex: 0,
                LedgeOrientation.FaceUpUpright,
                bobZonePos,
                stackIndex: 0,
                light: 1));

            LedgeRules.Apply(s, new LedgeMoveEnergyAction(1, Tone.Dark, bobZonePos));

            Assert.Contains(new LedgeCardId(100), s.Players[0].Discard);
            Assert.IsEmpty(s.Players[1].Discard);
        }

        [Test]
        public void Destroying_a_core_via_threshold_triggers_opponent_win()
        {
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
                new LedgePosition(1, 4), stackIndex: 0, light: 1));
            s.SetTurnStep(LedgeTurnStep.EnergyPlacement);
            s.GrantEnergyBudget(1, 1);

            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, new LedgePosition(0, 4)));

            Assert.IsTrue(s.IsGameOver);
            Assert.AreEqual(1, s.WinnerIndex);
            Assert.Contains(new LedgeCardId(100), s.Players[0].Discard);
        }

        [Test]
        public void Card_with_Light_zero_is_not_destroyed_by_dark_energy()
        {
            // Light=0 is the "no threshold set" sentinel (wiki import may
            // leave it unset). Treat as indestructible-by-threshold rather
            // than instantly-destroyed at DarkCount=0.
            var s = TwoPlayerSetupInEP(out var pos);
            PlaceCard(s, 100, 0, pos, light: 0);

            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Dark, pos));

            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.AreEqual(1, s.GetSpaceAt(pos).Energy.DarkCount);
        }

        [Test]
        public void Light_placement_that_clears_Dark_spares_card_below_threshold()
        {
            // Pre-seed DarkCount=1 under a Light=2 card. A Light placement
            // resolves against the Dark counter (clearing it), dropping
            // DarkCount to 0 — no breach, card survives.
            var s = TwoPlayerSetupInEP(out var pos);
            PlaceCard(s, 100, 0, pos, light: 2);
            var space = s.GetSpaceAt(pos);
            space.Energy.SetCount(Tone.Dark, 1);
            space.Energy.BottomTone = Tone.Dark;

            LedgeRules.Apply(s, new LedgeMoveEnergyAction(0, Tone.Light, pos));

            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(100)));
            Assert.AreEqual(0, space.Energy.DarkCount);
            Assert.AreEqual(0, space.Energy.LightCount);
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
