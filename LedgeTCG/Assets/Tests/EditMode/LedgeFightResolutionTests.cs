using System.Linq;
using Magi.LedgeBoardGame.Models;
using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// v10 (CP025) — the two-way Fight exchange (LedgeFightResolution) and
    /// the ranking that uses its prediction. Lake's rulings:
    ///   * every Fight is two-way; retaliation is free and not range-gated;
    ///   * a card hits for its printed Dark (counters at the encounter scale);
    ///   * the SMALLER printed energy cost strikes first, whoever attacked;
    ///     a card destroyed by the first hit never deals its own;
    ///   * colour outranks survival in target ranking.
    /// Equal cost has no documented rule, so both strike together —
    /// PROVISIONAL, pinned here so a change to it is deliberate.
    public class LedgeFightResolutionTests
    {
        private const int Scale = 3;

        private static LedgeGameState Board(int scale = Scale)
        {
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 7, 7));
            s.AddZone(new LedgeZone(1, 1, 7, 7));
            s.SetTurnStep(LedgeTurnStep.Execution);
            s.SetEncounterScale(scale);
            return s;
        }

        private static readonly LedgePosition AliceFront = new(0, 6 * 7 + 3);
        private static readonly LedgePosition AliceFront2 = new(0, 6 * 7 + 4);
        private static readonly LedgePosition BobFront = new(1, 6 * 7 + 3);
        private static readonly LedgePosition BobFront2 = new(1, 6 * 7 + 4);

        private static LedgeCardId Put(LedgeGameState s, int id, int owner, LedgePosition pos,
            long light, long dark, long? cost, int range = 1)
        {
            var cid = new LedgeCardId(id);
            s.PlaceCard(new LedgeCardState(cid, owner, LedgeOrientation.FaceUpUpright, pos, 0,
                light, dark, cost, range));
            return cid;
        }

        private static LedgeCard LoadReal(string leaf)
        {
            var card = Resources.Load<LedgeCard>("Ledge/Cards/Games_The_Ledge_Ledge_Card_Game_Card_" + leaf);
            Assert.IsNotNull(card, $"imported card {leaf} missing from the cache");
            return card;
        }

        private static LedgeCardId PutReal(LedgeGameState s, int id, int owner, LedgePosition pos, LedgeCard card)
        {
            var cid = new LedgeCardId(id);
            s.PlaceCard(new LedgeCardState(cid, owner, LedgeOrientation.FaceUpUpright, pos, 0,
                LedgeCardStats.From(card)));
            return cid;
        }

        // ---------------- order ----------------

        [Test]
        public void Order_rules_smaller_first_equal_and_unknown_are_provisional_simultaneous()
        {
            Assert.AreEqual(LedgeStrikeOrder.AttackerFirst, LedgeFightResolution.OrderOf(1000, 2000, out var r1));
            Assert.AreEqual(LedgeStrikeOrderReason.SmallerCostFirst, r1);
            Assert.AreEqual(LedgeStrikeOrder.DefenderFirst, LedgeFightResolution.OrderOf(3000, 2000, out var r2));
            Assert.AreEqual(LedgeStrikeOrderReason.SmallerCostFirst, r2);
            Assert.AreEqual(LedgeStrikeOrder.Simultaneous, LedgeFightResolution.OrderOf(2000, 2000, out var r3));
            Assert.AreEqual(LedgeStrikeOrderReason.EqualCostProvisional, r3);
            Assert.AreEqual(LedgeStrikeOrder.Simultaneous, LedgeFightResolution.OrderOf(null, 1, out var r4),
                "an unknown cost must never count as smaller — no free first strike");
            Assert.AreEqual(LedgeStrikeOrderReason.UnknownCostProvisional, r4);
            Assert.AreEqual(LedgeStrikeOrder.Simultaneous, LedgeFightResolution.OrderOf(1, null, out _));
        }

        [Test]
        public void Switched_initiator_the_smaller_cost_card_still_strikes_first_either_way()
        {
            // Both hit for 3 counters (3000) against 3000 Light: whoever
            // strikes first destroys the other before it can answer.
            foreach (bool smallAttacks in new[] { true, false })
            {
                var s = Board();
                var small = Put(s, 1, 0, AliceFront, light: 3000, dark: 3000, cost: 1000);
                var big = Put(s, 2, 1, BobFront, light: 3000, dark: 3000, cost: 3000);
                if (!smallAttacks) s.SetActivePlayer(1);

                var attacker = smallAttacks ? small : big;
                var target = smallAttacks ? BobFront : AliceFront;
                LedgeRules.Apply(s, new LedgeFightAction(smallAttacks ? 0 : 1, attacker, target));

                var o = s.LastFight;
                Assert.AreEqual(smallAttacks ? LedgeStrikeOrder.AttackerFirst : LedgeStrikeOrder.DefenderFirst,
                    o.Order, smallAttacks ? "small attacks" : "big attacks");
                Assert.IsTrue(s.CardStates.ContainsKey(small), "the smaller card survives either way");
                Assert.IsFalse(s.CardStates.ContainsKey(big), "the bigger card is destroyed either way");
                Assert.AreEqual(0, s.GetCardState(small).Energy.DarkCount, "and never got to strike");
            }
        }

        [Test]
        public void SYNTHETIC_NonCanonical_1K_cost_3K_Dark_defender_destroys_a_healthy_Ashward_Sentinel_before_it_strikes()
        {
            // CLEARLY SYNTHETIC, NOT REAL CARD DATA: Lake's worked example — "if
            // there were a smaller card (say energy cost 1K), that somehow had
            // 3K Dark, then it would not be advisable for the Ashfang Sentinel
            // to attack it, because the Ashfang Sentinel would be destroyed
            // before it had a chance to damage it." The Sentinel is the REAL
            // imported card; the 1K/3K defender is invented for this test only.
            var sentinelCard = LoadReal("Ashward_Sentinel");
            Assert.AreEqual(2000L, sentinelCard.EnergyCostOrNull,
                "precondition: the Sentinel's imported energy cost (run the v10 cost backfill)");
            Assert.AreEqual(3000L, sentinelCard.light, "precondition: a healthy 3K-Light Sentinel");

            var s = Board();
            var sentinel = PutReal(s, 1, 0, AliceFront, sentinelCard);
            var synthetic = Put(s, 2, 1, BobFront, light: 1000, dark: 3000, cost: 1000);

            var preview = LedgeFightResolution.Preview(s, sentinel, synthetic);
            Assert.AreEqual(LedgeStrikeOrder.DefenderFirst, preview.Order);
            Assert.IsTrue(preview.AttackerDestroyedBeforeStriking);
            Assert.AreEqual("you'd be destroyed before you strike", LedgeFightMatcher.DescribeOutcome(preview));

            // And the bracket stays: a fight you would lose is still legal.
            var candidates = LedgeFightMatcher.GetCandidates(s, sentinel);
            Assert.AreEqual(1, candidates.Count);
            Assert.AreEqual(1, candidates[0].SurvivalRank);

            LedgeRules.Apply(s, new LedgeFightAction(0, sentinel, BobFront));

            Assert.IsFalse(s.CardStates.ContainsKey(sentinel), "the Sentinel is destroyed before its hit lands");
            Assert.IsTrue(s.CardStates.ContainsKey(synthetic));
            Assert.IsTrue(s.GetCardState(synthetic).Energy.IsEmpty, "the defender is left undamaged");
            Assert.IsFalse(s.LastFight.AttackerStruck);
        }

        [Test]
        public void Equal_cost_PROVISIONAL_both_strike_together_and_both_can_die()
        {
            // Real data: Ashward Sentinel and Ashfang Brute both print cost 2K.
            // No authoritative tie rule exists, so both blows land together —
            // a provisional default awaiting Lake's confirmation.
            var s = Board();
            var sentinel = PutReal(s, 1, 0, AliceFront, LoadReal("Ashward_Sentinel"));
            var brute = PutReal(s, 2, 1, BobFront, LoadReal("Ashfang_Brute"));

            LedgeRules.Apply(s, new LedgeFightAction(0, sentinel, BobFront));
            var o = s.LastFight;
            Assert.AreEqual(LedgeStrikeOrder.Simultaneous, o.Order);
            Assert.AreEqual(LedgeStrikeOrderReason.EqualCostProvisional, o.OrderReason);
            Assert.IsTrue(o.AttackerStruck && o.DefenderStruck);
            Assert.IsFalse(s.CardStates.ContainsKey(sentinel), "3 counters (3000) meet the Sentinel's Light 3000");
            Assert.IsFalse(s.CardStates.ContainsKey(brute), "2 counters (2000) meet the Brute's Light 2000");
        }

        [Test]
        public void Real_cards_Sentinel_against_Cinderlink_survives_and_destroys_it()
        {
            var s = Board();
            var sentinel = PutReal(s, 1, 0, AliceFront, LoadReal("Ashward_Sentinel"));
            var cinder = PutReal(s, 2, 1, BobFront, LoadReal("Cinderlink"));
            LedgeRules.Apply(s, new LedgeFightAction(0, sentinel, BobFront));
            Assert.IsFalse(s.CardStates.ContainsKey(cinder));
            Assert.IsTrue(s.CardStates.ContainsKey(sentinel));
            Assert.AreEqual(1, s.GetCardState(sentinel).Energy.DarkCount, "Cinderlink's Dark 1000 = 1 counter");
        }

        [Test]
        public void Unknown_cost_never_strikes_first()
        {
            var s = Board();
            var unknown = Put(s, 1, 0, AliceFront, light: 3000, dark: 3000, cost: null);
            var tiny = Put(s, 2, 1, BobFront, light: 3000, dark: 3000, cost: 1);
            var o = LedgeFightResolution.Preview(s, unknown, tiny);
            Assert.AreEqual(LedgeStrikeOrder.Simultaneous, o.Order);
            Assert.AreEqual(LedgeStrikeOrderReason.UnknownCostProvisional, o.OrderReason);
            Assert.IsTrue(o.AttackerDestroyed && o.DefenderDestroyed);
        }

        // ---------------- damage ----------------

        [Test]
        public void Printed_Dark_converts_to_whole_counters_rounding_down()
        {
            Assert.AreEqual(2, LedgeFightResolution.CountersFor(2000, 3));
            Assert.AreEqual(1, LedgeFightResolution.CountersFor(1999, 3));
            Assert.AreEqual(0, LedgeFightResolution.CountersFor(999, 3));
            Assert.AreEqual(2000, LedgeFightResolution.CountersFor(2000, 0));
            Assert.AreEqual(0, LedgeFightResolution.CountersFor(0, 3));
        }

        [Test]
        public void Counters_already_on_a_card_count_toward_its_Light()
        {
            var s = Board();
            var a = Put(s, 1, 0, AliceFront, light: 0, dark: 1000, cost: 2000);
            var d = Put(s, 2, 1, BobFront, light: 2000, dark: 0, cost: 2000);
            s.TopCardEnergyAt(BobFront).ResolveEntry(Tone.Dark, 1);
            LedgeRules.Apply(s, new LedgeFightAction(0, a, BobFront));
            Assert.IsFalse(s.CardStates.ContainsKey(d), "1 carried + 1 landed = 2000 meets Light 2000");
        }

        [Test]
        public void Incoming_Dark_cancels_Light_counters_first()
        {
            var s = Board();
            var a = Put(s, 1, 0, AliceFront, light: 0, dark: 2000, cost: 2000);
            var d = Put(s, 2, 1, BobFront, light: 1000, dark: 0, cost: 2000);
            s.TopCardEnergyAt(BobFront).ResolveEntry(Tone.Light, 2);
            LedgeRules.Apply(s, new LedgeFightAction(0, a, BobFront));
            Assert.IsTrue(s.CardStates.ContainsKey(d), "two Dark counters cancelled two Light counters");
            Assert.IsTrue(s.GetCardState(d).Energy.IsEmpty);
        }

        [Test]
        public void Retaliation_is_free_and_ignores_the_defenders_range()
        {
            var s = Board();
            Put(s, 9, 0, AliceFront2, light: 5, dark: 0, cost: 5000);       // Alice's front line
            var a = Put(s, 1, 0, new LedgePosition(0, 5 * 7 + 3), light: 5000, dark: 1000, cost: 2000, range: 2);
            var d = Put(s, 2, 1, BobFront, light: 5000, dark: 1000, cost: 2000, range: 1);
            Assert.IsFalse(LedgeFightReach.IsInReach(s, BobFront, new LedgePosition(0, 5 * 7 + 3), 1),
                "the defender could not reach the attacker with its own range");

            LedgeRules.Apply(s, new LedgeFightAction(0, a, BobFront));
            Assert.AreEqual(1, s.GetCardState(a).Energy.DarkCount, "it hits back anyway");
            Assert.AreEqual(LedgeOrientation.FaceUpUpright, s.GetCardState(d).Orientation, "and pays no Down");
        }

        // ---------------- preview == executed ----------------

        [Test]
        public void Preview_equals_the_executed_outcome_for_every_order()
        {
            var cases = new (long aL, long aD, long? aC, long dL, long dD, long? dC)[]
            {
                (3000, 2000, 2000, 2000, 1000, 2000),   // equal cost
                (3000, 2000, 2000, 1000, 3000, 1000),   // defender first (synthetic)
                (3000, 3000, 1000, 3000, 3000, 3000),   // attacker first
                (5000, 1000, null, 5000, 1000, 1),      // unknown cost
            };
            foreach (var c in cases)
            {
                var s = Board();
                var a = Put(s, 1, 0, AliceFront, c.aL, c.aD, c.aC);
                var d = Put(s, 2, 1, BobFront, c.dL, c.dD, c.dC);
                s.TopCardEnergyAt(BobFront).ResolveEntry(Tone.Dark, 1);

                var candidate = LedgeFightMatcher.GetCandidates(s, a).Single();
                var preview = candidate.Outcome;
                LedgeRules.Apply(s, new LedgeFightAction(0, a, BobFront));
                var done = s.LastFight;

                Assert.AreEqual(preview.Order, done.Order);
                Assert.AreEqual(preview.AttackerStruck, done.AttackerStruck);
                Assert.AreEqual(preview.DefenderStruck, done.DefenderStruck);
                Assert.AreEqual(preview.AttackerDestroyed, done.AttackerDestroyed);
                Assert.AreEqual(preview.DefenderDestroyed, done.DefenderDestroyed);
                Assert.AreEqual(preview.AttackerDestroyed, !s.CardStates.ContainsKey(a), "state agrees: attacker");
                Assert.AreEqual(preview.DefenderDestroyed, !s.CardStates.ContainsKey(d), "state agrees: defender");
                if (!preview.AttackerDestroyed)
                    Assert.AreEqual(preview.AttackerEnergyAfter.DarkCount, s.GetCardState(a).Energy.DarkCount);
                if (!preview.DefenderDestroyed)
                    Assert.AreEqual(preview.DefenderEnergyAfter.DarkCount, s.GetCardState(d).Energy.DarkCount);
            }
        }
    }

    /// v10 (CP025) — target ranking: allegiance, then COLOUR, then predicted
    /// SURVIVAL (Lake: "color outranks survival"). A cue, never a filter.
    public class LedgeFightRankingTests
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

        private static LedgeCardId Put(LedgeGameState s, int id, int owner, int col,
            long light, long dark, LedgeColor[] colors)
        {
            var cid = new LedgeCardId(id);
            s.PlaceCard(new LedgeCardState(cid, owner, LedgeOrientation.FaceUpUpright,
                new LedgePosition(owner, 6 * 7 + col), 0, light, dark, 2000));
            s.RegisterCardColors(cid, colors);
            return cid;
        }

        private static readonly LedgeColor[] RhaDau = { LedgeColor.Rha, LedgeColor.Dau };

        [Test]
        public void With_equal_colour_the_fight_you_survive_is_suggested_first()
        {
            // The demo's real numbers: Cinderlink (L2000 D1000) vs Ashfang
            // Brute (L2000 D3000), all Rha+Dau, attacked by a Sentinel (L3000
            // D2000). Same colour rank, so survival decides.
            var s = Board();
            var sentinel = Put(s, 1, 0, 4, 3000, 2000, RhaDau);
            var cinder = Put(s, 2, 1, 3, 2000, 1000, RhaDau);
            var brute = Put(s, 3, 1, 4, 2000, 3000, RhaDau);

            var c = LedgeFightMatcher.GetCandidates(s, sentinel);
            Assert.AreEqual(2, c.Count);
            Assert.AreEqual(cinder, c[0].BestOccupant);
            Assert.AreEqual(0, c[0].SurvivalRank);
            Assert.AreEqual(brute, c[1].BestOccupant);
            Assert.AreEqual(1, c[1].SurvivalRank);
            Assert.IsFalse(LedgeFightMatcher.IsTie(c[0], c[1]), "survival breaks what colour left tied");
            Assert.AreEqual(1, LedgeFightMatcher.PreferencePlaceOf(c, 0, out _));
            Assert.AreEqual(2, LedgeFightMatcher.PreferencePlaceOf(c, 1, out _));
        }

        [Test]
        public void Colour_outranks_survival()
        {
            // Target X: better colour match (Opposite) but the attacker dies.
            // Target Y: worse colour match (Same) but the attacker survives.
            // Colour wins: X is suggested first.
            var s = Board();
            // The opposite of Rha is Ela (same pairing LedgeFightMatcherTests uses).
            var attacker = Put(s, 1, 0, 3, 3000, 2000, new[] { LedgeColor.Rha });
            var x = Put(s, 2, 1, 3, 2000, 5000, new[] { LedgeColor.Ela });
            var y = Put(s, 3, 1, 4, 2000, 1000, new[] { LedgeColor.Rha });

            var c = LedgeFightMatcher.GetCandidates(s, attacker);
            Assert.AreEqual(x, c[0].BestOccupant, "colour first");
            Assert.AreEqual(1, c[0].SurvivalRank, "even though the attacker would be destroyed");
            Assert.AreEqual(y, c[1].BestOccupant);
            Assert.AreEqual(0, c[1].SurvivalRank);
        }

        [Test]
        public void Survival_never_removes_a_legal_target()
        {
            var s = Board();
            var attacker = Put(s, 1, 0, 3, 1000, 1000, RhaDau);
            Put(s, 2, 1, 3, 5000, 5000, RhaDau);
            var c = LedgeFightMatcher.GetCandidates(s, attacker);
            Assert.AreEqual(1, c.Count, "a fight you lose is still listed");
            Assert.AreEqual(1, c[0].SurvivalRank);
            Assert.IsTrue(LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out _));
        }
    }
}
