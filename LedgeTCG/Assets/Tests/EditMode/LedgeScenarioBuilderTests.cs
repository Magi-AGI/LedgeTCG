using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// Coverage for M4.2 scenario bootstrap: seed + turn state, per-player
    /// hand/deck seeding, pre-placed grid cards, core-card resolution
    /// (reuse-existing-id vs. auto-seat fallback), and rejection of
    /// non-empty starting state.
    public class LedgeScenarioBuilderTests
    {
        private static LedgeCard MakeCard(string name)
        {
            var card = ScriptableObject.CreateInstance<LedgeCard>();
            card.displayName = name;
            card.name = name;
            return card;
        }

        private static LedgeScenario BuildMinimalScenario(Action<LedgeScenario> mutate = null)
        {
            var s = ScriptableObject.CreateInstance<LedgeScenario>();
            s.zoneWidth = 3;
            s.zoneHeight = 3;
            s.players = new List<LedgeScenario.PlayerConfig>
            {
                new() { displayName = "Alice" },
                new() { displayName = "Bob" },
            };
            mutate?.Invoke(s);
            return s;
        }

        [Test]
        public void Apply_seeds_rng_players_zones_and_turn_step()
        {
            var scenario = BuildMinimalScenario(s =>
            {
                s.initialRngSeed = 12345UL;
                s.startingTurnNumber = 4;
                s.startingTurnStep = LedgeTurnStep.EnergyPlacement;
                s.startingActivePlayer = 1;
            });
            var state = new LedgeGameState();

            LedgeScenarioBuilder.Apply(scenario, state);

            Assert.AreEqual(12345UL, state.Rng.Seed);
            Assert.AreEqual(2, state.Players.Count);
            Assert.AreEqual("Alice", state.Players[0].DisplayName);
            Assert.AreEqual("Bob", state.Players[1].DisplayName);
            Assert.AreEqual(2, state.Zones.Count);
            Assert.AreEqual(LedgeTurnStep.EnergyPlacement, state.TurnStep);
            Assert.AreEqual(1, state.ActivePlayerIndex);
            Assert.AreEqual(4, state.TurnNumber);
        }

        [Test]
        public void Apply_throws_on_non_empty_state()
        {
            var scenario = BuildMinimalScenario();
            var state = new LedgeGameState();
            state.AddPlayer(new LedgePlayer(0, "Pre-seated"));

            Assert.Throws<InvalidOperationException>(
                () => LedgeScenarioBuilder.Apply(scenario, state));
        }

        [Test]
        public void Apply_throws_when_no_players_defined()
        {
            var scenario = ScriptableObject.CreateInstance<LedgeScenario>();
            Assert.Throws<InvalidOperationException>(
                () => LedgeScenarioBuilder.Apply(scenario, new LedgeGameState()));
        }

        [Test]
        public void Apply_seeds_starting_hands_in_order()
        {
            var fire = MakeCard("Fire");
            var earth = MakeCard("Earth");
            var scenario = BuildMinimalScenario(s =>
            {
                s.players[0].startingHand.Add(fire);
                s.players[0].startingHand.Add(earth);
            });
            var state = new LedgeGameState();

            var result = LedgeScenarioBuilder.Apply(scenario, state);

            Assert.AreEqual(2, state.Players[0].Hand.Count);
            Assert.AreEqual(0, state.Players[1].Hand.Count);
            Assert.AreSame(fire, result.Catalog[state.Players[0].Hand[0]]);
            Assert.AreSame(earth, result.Catalog[state.Players[0].Hand[1]]);
        }

        [Test]
        public void Apply_seeds_deck_in_list_order_without_shuffling()
        {
            var a = MakeCard("A");
            var b = MakeCard("B");
            var c = MakeCard("C");
            var scenario = BuildMinimalScenario(s =>
            {
                s.players[0].deckList.AddRange(new[] { a, b, c });
            });
            var state = new LedgeGameState();

            var result = LedgeScenarioBuilder.Apply(scenario, state);

            var deck = state.Players[0].Deck;
            Assert.AreEqual(3, deck.Count);
            Assert.AreSame(a, result.Catalog[deck[0]]);
            Assert.AreSame(b, result.Catalog[deck[1]]);
            Assert.AreSame(c, result.Catalog[deck[2]]);
        }

        [Test]
        public void Apply_places_pre_placed_cards_on_grid()
        {
            var sentinel = MakeCard("Sentinel");
            var scenario = BuildMinimalScenario(s =>
            {
                s.prePlaced.Add(new LedgeScenario.PrePlacedCard
                {
                    card = sentinel,
                    ownerIndex = 0,
                    zoneId = 0,
                    spaceId = 4,
                    orientation = LedgeOrientation.FaceUpUpright,
                });
            });
            var state = new LedgeGameState();

            var result = LedgeScenarioBuilder.Apply(scenario, state);

            Assert.AreEqual(1, state.CardStates.Count);
            var cs = state.CardStates.Values.First();
            Assert.AreEqual(new LedgePosition(0, 4), cs.Position);
            Assert.AreEqual(LedgeOrientation.FaceUpUpright, cs.Orientation);
            Assert.AreSame(sentinel, result.Catalog[cs.Id]);
        }

        [Test]
        public void Apply_rejects_pre_placed_with_bad_owner_index()
        {
            var scenario = BuildMinimalScenario(s =>
            {
                s.prePlaced.Add(new LedgeScenario.PrePlacedCard
                {
                    card = MakeCard("X"),
                    ownerIndex = 99,
                    zoneId = 0,
                    spaceId = 0,
                });
            });
            Assert.Throws<InvalidOperationException>(
                () => LedgeScenarioBuilder.Apply(scenario, new LedgeGameState()));
        }

        [Test]
        public void Core_card_reuses_existing_pre_placed_id_for_same_SO()
        {
            var core = MakeCard("Core");
            var scenario = BuildMinimalScenario(s =>
            {
                s.players[0].coreCard = core;
                s.prePlaced.Add(new LedgeScenario.PrePlacedCard
                {
                    card = core,
                    ownerIndex = 0,
                    zoneId = 0,
                    spaceId = 2,
                    orientation = LedgeOrientation.FaceDownUpright,
                });
            });
            var state = new LedgeGameState();

            LedgeScenarioBuilder.Apply(scenario, state);

            Assert.AreEqual(1, state.CardStates.Count);
            var coreId = state.Players[0].CoreCardId.Value;
            var cs = state.CardStates[coreId];
            Assert.AreEqual(new LedgePosition(0, 2), cs.Position);
            Assert.AreEqual(LedgeOrientation.FaceDownUpright, cs.Orientation);
        }

        [Test]
        public void Core_card_reuses_existing_starting_hand_id_for_same_SO()
        {
            var core = MakeCard("Core");
            var scenario = BuildMinimalScenario(s =>
            {
                s.players[0].coreCard = core;
                s.players[0].startingHand.Add(core);
            });
            var state = new LedgeGameState();

            LedgeScenarioBuilder.Apply(scenario, state);

            Assert.AreEqual(0, state.CardStates.Count, "Core was in hand — should not auto-seat on grid");
            Assert.AreEqual(1, state.Players[0].Hand.Count);
            Assert.AreEqual(state.Players[0].Hand[0], state.Players[0].CoreCardId);
        }

        [Test]
        public void Core_card_auto_seats_at_zone_centre_when_no_match_exists()
        {
            var core = MakeCard("Core");
            var scenario = BuildMinimalScenario(s =>
            {
                s.players[0].coreCard = core;
            });
            var state = new LedgeGameState();

            var result = LedgeScenarioBuilder.Apply(scenario, state);

            var coreId = state.Players[0].CoreCardId.Value;
            var cs = state.CardStates[coreId];
            // 3×3 grid → centre index (1,1) = row 1 * width 3 + col 1 = 4
            Assert.AreEqual(new LedgePosition(0, 4), cs.Position);
            Assert.AreEqual(LedgeOrientation.FaceUpUpright, cs.Orientation);
            Assert.AreSame(core, result.Catalog[coreId]);
        }

        [Test]
        public void Apply_catalog_keys_match_all_allocated_ids()
        {
            var a = MakeCard("A");
            var b = MakeCard("B");
            var c = MakeCard("C");
            var scenario = BuildMinimalScenario(s =>
            {
                s.players[0].startingHand.Add(a);
                s.players[0].deckList.Add(b);
                s.prePlaced.Add(new LedgeScenario.PrePlacedCard
                {
                    card = c, ownerIndex = 1, zoneId = 1, spaceId = 0,
                });
            });

            var result = LedgeScenarioBuilder.Apply(scenario, new LedgeGameState());

            foreach (var id in result.Ids) Assert.IsTrue(result.Catalog.ContainsKey(id));
            Assert.AreEqual(3, result.Ids.Count);
        }

        [Test]
        public void Applying_same_scenario_twice_produces_identical_ids_and_state()
        {
            LedgeScenario BuildSample()
            {
                var fire = MakeCard("Fire");
                var earth = MakeCard("Earth");
                return BuildMinimalScenario(s =>
                {
                    s.initialRngSeed = 7UL;
                    s.players[0].startingHand.Add(fire);
                    s.players[1].deckList.Add(earth);
                });
            }

            var s1 = BuildSample();
            var s2 = BuildSample();
            var a = new LedgeGameState();
            var b = new LedgeGameState();

            var r1 = LedgeScenarioBuilder.Apply(s1, a);
            var r2 = LedgeScenarioBuilder.Apply(s2, b);

            CollectionAssert.AreEqual(r1.Ids, r2.Ids);
            CollectionAssert.AreEqual(a.Players[0].Hand, b.Players[0].Hand);
            CollectionAssert.AreEqual(a.Players[1].Deck, b.Players[1].Deck);
            Assert.AreEqual(a.Rng.Seed, b.Rng.Seed);
        }

        // ---- CP004 decision #5: the encounter owns the scale ----

        [Test]
        public void Apply_defaults_encounter_scale_to_zero()
        {
            var scenario = BuildMinimalScenario();
            var state = new LedgeGameState();

            LedgeScenarioBuilder.Apply(scenario, state);

            Assert.AreEqual(0, state.EncounterScale);
        }

        [Test]
        public void Apply_propagates_scenario_encounter_scale_to_state()
        {
            var scenario = BuildMinimalScenario(s => s.encounterScale = 3);
            var state = new LedgeGameState();

            LedgeScenarioBuilder.Apply(scenario, state);

            Assert.AreEqual(3, state.EncounterScale);
        }

        [Test]
        public void Scenario_encounter_scale_controls_Fight_threshold_magnitude()
        {
            // End-to-end: a Scale-3 encounter makes one dark counter worth
            // 1000, so a K-range printed threshold falls to a single Fight.
            // Scale is authored on the encounter, never derived from cards.
            var target = MakeCard("Embersprite");
            target.light = 1000;
            // v10: a Fight hits for the attacker's printed Dark; 1000 is one
            // counter at Scale 3.
            var attackerCard = MakeCard("Attacker");
            attackerCard.dark = 1000;

            var scenario = BuildMinimalScenario(s =>
            {
                s.encounterScale = 3;
                s.prePlaced = new List<LedgeScenario.PrePlacedCard>
                {
                    new()
                    {
                        card = attackerCard, ownerIndex = 0, zoneId = 0, spaceId = 7,
                        orientation = LedgeOrientation.FaceUpUpright,
                    },
                    new()
                    {
                        card = target, ownerIndex = 1, zoneId = 1, spaceId = 7,
                        orientation = LedgeOrientation.FaceUpUpright,
                    },
                };
            });
            var state = new LedgeGameState();
            var result = LedgeScenarioBuilder.Apply(scenario, state);
            state.SetTurnStep(LedgeTurnStep.Execution);

            var attackerId = result.Ids.First(
                id => result.Catalog[id].displayName == "Attacker");
            var targetId = result.Ids.First(
                id => result.Catalog[id].displayName == "Embersprite");

            LedgeRules.Apply(
                state, new LedgeFightAction(0, attackerId, new LedgePosition(1, 7)));

            Assert.IsFalse(
                state.CardStates.ContainsKey(targetId),
                "1 counter x 10^3 must satisfy a 1000 Light threshold");
        }

        [Test]
        public void Same_scenario_at_scale_zero_leaves_a_K_range_target_alive()
        {
            // The control for the test above: identical board, scale 0.
            var target = MakeCard("Embersprite");
            target.light = 1000;

            var scenario = BuildMinimalScenario(s =>
            {
                s.encounterScale = 0;
                s.prePlaced = new List<LedgeScenario.PrePlacedCard>
                {
                    new()
                    {
                        card = MakeCard("Attacker"), ownerIndex = 0, zoneId = 0, spaceId = 7,
                        orientation = LedgeOrientation.FaceUpUpright,
                    },
                    new()
                    {
                        card = target, ownerIndex = 1, zoneId = 1, spaceId = 7,
                        orientation = LedgeOrientation.FaceUpUpright,
                    },
                };
            });
            var state = new LedgeGameState();
            var result = LedgeScenarioBuilder.Apply(scenario, state);
            state.SetTurnStep(LedgeTurnStep.Execution);

            var attackerId = result.Ids.First(
                id => result.Catalog[id].displayName == "Attacker");
            var targetId = result.Ids.First(
                id => result.Catalog[id].displayName == "Embersprite");

            LedgeRules.Apply(
                state, new LedgeFightAction(0, attackerId, new LedgePosition(1, 7)));

            Assert.IsTrue(state.CardStates.ContainsKey(targetId));
        }
    }
}
