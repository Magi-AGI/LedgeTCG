using System.Collections.Generic;
using System.Linq;
using Magi.LedgeBoardGame.Models;
using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.PlayMode
{
    /// Fight target selection through the hot-seat controller.
    ///
    /// The controller must surface LedgeFightMatcher's answer rather than
    /// re-derive it: every legal target is listed, the default is a
    /// suggestion that hides nothing, and an explicit choice — default or
    /// not — goes through LedgeFightAction and LedgeRules.ApplyFight
    /// unchanged.
    ///
    /// The board is built from data-bearing scenario cards, so colours and
    /// Light reach the rules state through LedgeScenarioBuilder rather than
    /// the imported wiki cache:
    ///
    ///   (0,7) Alice's attacker, Rha+Dau, front-row centre
    ///   (1,7) Bob, Ela     across the front line; Opposite, so the default
    ///   (2,7) Carol, Glei  across the OTHER front line; Unrelated, ranked 2nd
    ///   (0,4) Alice, Glei  adjacent ally; a target only while confused
    ///   (1,1) Bob, Ela     Bob's back row; never in range
    ///
    /// THREE players, three zones (v6). The two ranked enemies used to be
    /// (1,7) and (0,6) — i.e. one of them sat on ALICE's own board while
    /// belonging to Bob. LedgeScenarioBuilder.Apply now rejects that as a
    /// self-contradicting seat, and rightly: it is the exact defect that made
    /// Lake's demo board read as confused.
    ///
    /// The fixture keeps its original intent by giving the second enemy its
    /// OWN zone instead, so there are genuinely two reachable enemy spaces,
    /// both in the enemy tier — which is what lets COLOUR, not allegiance,
    /// decide the ranking these tests are about. (v9: a front-row attacker now
    /// reaches every column of each other front row, CP024; the other
    /// front-row spaces here are empty, so the candidate set is unchanged.)
    ///
    /// Every card has Light 5 at encounter scale 0, so one dark counter never
    /// breaches: a hit stays visible as DarkCount instead of being cleared
    /// by destruction.
    public class LedgeMatchControllerFightTests
    {
        private static readonly LedgePosition AttackerPos = new(0, 7);
        private static readonly LedgePosition DefaultPos = new(1, 7);
        private static readonly LedgePosition AlternativePos = new(2, 7);
        private static readonly LedgePosition AllyPos = new(0, 4);
        private static readonly LedgePosition FarPos = new(1, 1);

        private readonly List<Object> created = new();

        /// Destroys the match GameObject and the scenario/card assets each
        /// test creates.
        [TearDown]
        public void DestroyCreated()
        {
            foreach (var obj in created)
                if (obj != null) Object.DestroyImmediate(obj);
            created.Clear();
        }

        [Test]
        public void Fight_targets_are_exactly_the_matcher_candidates()
        {
            var c = BuildMatch(LedgeOrientation.FaceUpUpright);
            var attacker = AttackerOf(c);

            var listed = Positions(c.GetFightTargets(attacker));

            CollectionAssert.AreEqual(
                Positions(LedgeFightMatcher.GetCandidates(c.State, attacker)), listed,
                "the controller passes matcher output through; it does not re-derive legality");
            CollectionAssert.AreEqual(new[] { DefaultPos, AlternativePos }, listed,
                "both in-range enemies are listed, best-ranked first");
            CollectionAssert.DoesNotContain(listed, AllyPos,
                "an unconfused attacker never lists its ally");
            CollectionAssert.DoesNotContain(listed, FarPos, "the back row is out of range");
        }

        [Test]
        public void The_default_suggestion_leaves_every_alternative_listed()
        {
            var c = BuildMatch(LedgeOrientation.FaceUpUpright);
            var attacker = AttackerOf(c);

            Assert.IsTrue(c.TryGetDefaultFightTarget(attacker, out var suggested));
            Assert.AreEqual(DefaultPos, suggested, "Opposite outranks Unrelated");

            var listed = Positions(c.GetFightTargets(attacker));
            CollectionAssert.AreEqual(new[] { DefaultPos, AlternativePos }, listed,
                "suggesting a default must not narrow the list");
            Assert.AreEqual(suggested, listed[0],
                "the default heads the list rather than replacing it");

            Assert.AreEqual(LedgeOrientation.FaceUpUpright, c.State.GetCardState(attacker).Orientation,
                "querying is not fighting: no Down is paid");
            Assert.AreEqual(0, DarkAt(c, DefaultPos));
        }

        [Test]
        public void An_explicit_non_default_choice_hits_the_chosen_target_not_the_default()
        {
            var c = BuildMatch(LedgeOrientation.FaceUpUpright);
            var attacker = AttackerOf(c);
            Assert.IsTrue(c.TryGetDefaultFightTarget(attacker, out var suggested));
            Assert.AreNotEqual(AlternativePos, suggested,
                "precondition: the choice must override the default");

            Assert.IsTrue(c.TryFight(attacker, AlternativePos));

            Assert.AreEqual(1, DarkAt(c, AlternativePos), "the chosen space takes the hit");
            Assert.AreEqual(0, DarkAt(c, DefaultPos), "the default is left alone");
            Assert.AreEqual(LedgeOrientation.FaceUpSideRight, c.State.GetCardState(attacker).Orientation,
                "an override pays the normal Down cost");
        }

        [Test]
        public void Fighting_without_a_choice_hits_the_suggested_target()
        {
            var c = BuildMatch(LedgeOrientation.FaceUpUpright);
            var attacker = AttackerOf(c);

            Assert.IsTrue(c.TryFight(attacker));

            Assert.AreEqual(1, DarkAt(c, DefaultPos));
            Assert.AreEqual(0, DarkAt(c, AlternativePos));
        }

        [Test]
        public void Explicit_targets_outside_the_candidates_are_rejected_without_mutation()
        {
            // Override is a choice AMONG legal candidates, not a bypass: the
            // controller submits the target unchanged and ApplyFight refuses it.
            var c = BuildMatch(LedgeOrientation.FaceUpUpright);
            var attacker = AttackerOf(c);

            Assert.IsFalse(c.TryFight(attacker, AllyPos), "an unconfused attacker cannot hit its ally");
            Assert.IsFalse(c.TryFight(attacker, FarPos), "range still applies to an explicit choice");

            Assert.AreEqual(LedgeOrientation.FaceUpUpright, c.State.GetCardState(attacker).Orientation,
                "a rejected Fight must not pay the Down cost");
            Assert.AreEqual(0, DarkAt(c, AllyPos));
            Assert.AreEqual(0, DarkAt(c, FarPos));
        }

        [Test]
        public void A_confused_attacker_lists_and_can_fight_its_adjacent_ally()
        {
            // Confusion lifts the ally rule (CP016 decision #5), so the ally is
            // an ordinary candidate. How the UI should flag that choice is still
            // open; the controller only guarantees it is neither hidden nor
            // refused.
            var c = BuildMatch(LedgeOrientation.FaceUpUpsideDown);
            var attacker = AttackerOf(c);

            CollectionAssert.Contains(Positions(c.GetFightTargets(attacker)), AllyPos);

            Assert.IsTrue(c.TryFight(attacker, AllyPos));

            Assert.AreEqual(1, DarkAt(c, AllyPos), "the ally's space takes the hit");
            Assert.AreEqual(0, DarkAt(c, DefaultPos));
            Assert.AreEqual(LedgeOrientation.FaceDownUpright, c.State.GetCardState(attacker).Orientation,
                "a confused attacker pays Down like any other");
        }

        private LedgeMatchController BuildMatch(LedgeOrientation attackerOrientation)
        {
            var scenario = Track(ScriptableObject.CreateInstance<LedgeScenario>());
            scenario.startingTurnStep = LedgeTurnStep.Execution;
            scenario.players.Add(new LedgeScenario.PlayerConfig { displayName = "Alice" });
            scenario.players.Add(new LedgeScenario.PlayerConfig { displayName = "Bob" });
            scenario.players.Add(new LedgeScenario.PlayerConfig { displayName = "Carol" });

            const LedgeOrientation Standing = LedgeOrientation.FaceUpUpright;
            Seat(scenario, "Attacker", 0, AttackerPos, attackerOrientation, LedgeColor.Rha, LedgeColor.Dau);
            Seat(scenario, "OppositeEnemy", 1, DefaultPos, Standing, LedgeColor.Ela);
            Seat(scenario, "UnrelatedEnemy", 2, AlternativePos, Standing, LedgeColor.Glei);
            Seat(scenario, "Ally", 0, AllyPos, Standing, LedgeColor.Glei);
            Seat(scenario, "BackRowEnemy", 1, FarPos, Standing, LedgeColor.Ela);

            var go = Track(new GameObject("Match"));
            go.SetActive(false);
            var c = go.AddComponent<LedgeMatchController>();
            c.EnableInput = false;
            c.Scenario = scenario;
            go.SetActive(true);
            c.Initialize();
            return c;
        }

        private void Seat(
            LedgeScenario scenario, string name, int ownerIndex, LedgePosition pos,
            LedgeOrientation orientation, params LedgeColor[] colors)
        {
            var card = Track(ScriptableObject.CreateInstance<LedgeCard>());
            card.displayName = name;
            card.light = 5;
            // v10: a Fight hits for the printed Dark; 1 is one counter at
            // Scale 0, so a hit still shows as exactly one counter.
            card.dark = 1;
            card.colors.AddRange(colors);
            scenario.prePlaced.Add(new LedgeScenario.PrePlacedCard
            {
                card = card,
                ownerIndex = ownerIndex,
                zoneId = pos.ZoneId,
                spaceId = pos.SpaceId,
                orientation = orientation,
            });
        }

        private T Track<T>(T obj) where T : Object
        {
            created.Add(obj);
            return obj;
        }

        private static LedgeCardId AttackerOf(LedgeMatchController c) =>
            c.State.GetSpaceAt(AttackerPos).Cards.Top;

        private static int DarkAt(LedgeMatchController c, LedgePosition pos) =>
            c.State.DarkCountAt(pos);

        private static LedgePosition[] Positions(IEnumerable<LedgeFightCandidate> candidates) =>
            candidates.Select(t => t.Position).ToArray();
    }
}
