using System.Collections.Generic;
using System.Linq;
using Magi.LedgeBoardGame.Models;
using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// The first DATA-BEARING Fight tests in the project.
    ///
    /// Every other rules test hand-builds LedgeCardState from literal ints, so
    /// nothing in the suite has ever proved that the IMPORTED wiki corpus can
    /// actually drive the engine. These load the real cached LedgeCard assets
    /// produced by the wiki importer and feed their real printed thresholds and
    /// real wheel colours into LedgeRules / LedgeFightMatcher.
    ///
    /// The three cards used here are the ones whose `card_color` child cards
    /// were authored on the production wiki most recently, so they are the
    /// end-to-end witness that a child-card edit reaches the engine:
    ///
    ///   Ember Recruit     Rha+Dau  light 2000  dark 2000
    ///   Cinderlink        Rha+Dau  light 2000  dark 1000
    ///   Ashward Sentinel  Rha+Dau  light 3000  dark 2000
    ///
    /// FAILS LOUDLY ON A MISSING CACHE, by design. The cache is gitignored and
    /// is only populated by a real import run, so a null Resources.Load here
    /// means "the import has not been run", which is exactly the regression
    /// worth catching. These tests must never quietly pass by skipping.
    ///
    /// SCALE MATTERS. Printed thresholds are K-range (2000/3000) while one
    /// energy counter is worth 10^EncounterScale, so at the authored Scale 3 a
    /// single counter carries 1000 and Ember Recruit's 2000 Light needs TWO
    /// Dark counters to breach. At the default Scale 0 these cards are
    /// effectively indestructible — the sparse-threshold trap called out in the
    /// importer notes — so every destruction case below sets Scale 3 explicitly
    /// and one test pins the Scale-0 non-destruction as real behaviour.
    public class LedgeFightImportedCardDataTests
    {
        private const string CardResourceDir = "Ledge/Cards";

        // Resource names are the importer's sanitized full wiki card paths.
        private const string EmberRecruitRes =
            "Games_The_Ledge_Ledge_Card_Game_Card_Ember_Recruit";
        private const string CinderlinkRes =
            "Games_The_Ledge_Ledge_Card_Game_Card_Cinderlink";
        private const string AshwardSentinelRes =
            "Games_The_Ledge_Ledge_Card_Game_Card_Ashward_Sentinel";

        // Real zero-Light, Rha+Dau card from the same cache: the Light gate and
        // the Same-colour ranking bucket, both from imported data.
        private const string EmberBurstRes =
            "Games_The_Ledge_Ledge_Card_Game_Card_Ember_Burst";

        // Real cached card with NO authored colours: the Unknown rank.
        private const string NoColorRes =
            "Games_The_Ledge_Ledge_Card_Game_Card_Arcane_Resourcefulness";

        /// Authored encounter scale for Deck 1 (K-range printed values).
        private const int DeckOneScale = 3;

        private static readonly LedgePosition AttackerPos = new LedgePosition(0, 7);
        private static readonly LedgePosition CrossZoneFrontPos = new LedgePosition(1, 7);
        private static readonly LedgePosition LocalAdjacentPos = new LedgePosition(0, 4);
        private static readonly LedgePosition EnemyBackRowPos = new LedgePosition(1, 0);

        // ---- cache loading ----

        /// Loads a cached card or fails the test with the reason. Never returns
        /// null and never skips: an absent cache is a real failure here.
        private static LedgeCard LoadCard(string resourceName)
        {
            var path = CardResourceDir + "/" + resourceName;
            var card = Resources.Load<LedgeCard>(path);
            Assert.IsNotNull(
                card,
                $"IMPORTED CARD CACHE MISSING: Resources.Load<LedgeCard>(\"{path}\") returned null. " +
                "These tests require a real wiki import to have populated " +
                "Assets/_Project/Resources/Ledge/Cards (gitignored). Run the importer " +
                "(Ledge/Wiki/Import LG_Card + LG_Keyword, or WikiImportBatch.RunImport in " +
                "batchmode) and re-run. This test must not pass without real data.");
            return card;
        }

        private static List<LedgeColor> ColorsOf(LedgeCard card)
        {
            Assert.IsNotNull(card.colors, $"{card.displayName}: colors list is null");
            return card.colors.ToList();
        }

        // ---- board setup ----

        private static LedgeGameState Setup(int encounterScale)
        {
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            s.SetTurnStep(LedgeTurnStep.Execution);
            s.SetEncounterScale(encounterScale);
            s.GrantEnergyBudget(99, 99);
            return s;
        }

        /// Seats a REAL imported card: its Light/Dark come from the asset's
        /// printed thresholds and its colours from the asset's imported
        /// `card_color` values. No literal stats anywhere.
        private static LedgeCardId PlaceImported(
            LedgeGameState s, int cardId, int ownerIndex, LedgePosition pos, LedgeCard card)
        {
            var id = new LedgeCardId(cardId);
            // v10: the card's full imported stats — printed Light/Dark plus its
            // printed energy cost (card size) and range.
            s.PlaceCard(new LedgeCardState(
                id,
                ownerIndex,
                LedgeOrientation.FaceUpUpright,
                pos,
                stackIndex: 0,
                LedgeCardStats.From(card)));
            var colors = ColorsOf(card);
            if (colors.Count > 0) s.RegisterCardColors(id, colors);
            return id;
        }

        /// Adds Dark counters to a space the way a Fight does, one entry at a
        /// time through the real TokenStack, WITHOUT running destruction — used
        /// to bring a space to one counter below a breach so the Fight under
        /// test is the counter that crosses the printed threshold.
        private static void PreloadDark(LedgeGameState s, LedgePosition pos, int counters)
        {
            // v10: onto the CARD standing there — energy lives on cards.
            var energy = s.TopCardEnergyAt(pos);
            for (int i = 0; i < counters; i++) energy.ResolveEntry(Tone.Dark, 1);
        }

        // ================= 1. the imported data itself =================

        [Test]
        public void The_three_newly_authored_cards_carry_imported_Rha_Dau_and_positive_Light()
        {
            var expected = new[] { LedgeColor.Rha, LedgeColor.Dau };

            foreach (var res in new[] { EmberRecruitRes, CinderlinkRes, AshwardSentinelRes })
            {
                var card = LoadCard(res);
                var colors = ColorsOf(card);

                CollectionAssert.AreEquivalent(
                    expected, colors,
                    $"{card.displayName}: expected the imported card_color child values " +
                    $"[Rha, Dau], got [{string.Join(", ", colors)}]");

                Assert.Greater(
                    card.light, 0,
                    $"{card.displayName}: Fight destruction is gated on positive Light, " +
                    "so a zero here means the imported corpus cannot drive destruction");
            }
        }

        [Test]
        public void Imported_printed_thresholds_match_the_authored_wiki_values()
        {
            // Pinned so a silent importer regression (or a wiki edit) is visible
            // as a data failure rather than a confusing rules failure later.
            Assert.AreEqual(2000L, LoadCard(EmberRecruitRes).light, "Ember Recruit light");
            Assert.AreEqual(2000L, LoadCard(EmberRecruitRes).dark, "Ember Recruit dark");
            Assert.AreEqual(2000L, LoadCard(CinderlinkRes).light, "Cinderlink light");
            Assert.AreEqual(1000L, LoadCard(CinderlinkRes).dark, "Cinderlink dark");
            Assert.AreEqual(3000L, LoadCard(AshwardSentinelRes).light, "Ashward Sentinel light");
            Assert.AreEqual(2000L, LoadCard(AshwardSentinelRes).dark, "Ashward Sentinel dark");
        }

        // ================= 2. range gating, with real cards =================

        [Test]
        public void Imported_enemy_on_the_joined_front_row_is_a_candidate()
        {
            var s = Setup(DeckOneScale);
            var attacker = PlaceImported(s, 100, 0, AttackerPos, LoadCard(CinderlinkRes));
            PlaceImported(s, 200, 1, CrossZoneFrontPos, LoadCard(EmberRecruitRes));

            var candidates = LedgeFightMatcher.GetCandidates(s, attacker);

            CollectionAssert.Contains(
                candidates.Select(c => c.Position).ToArray(), CrossZoneFrontPos,
                "Cross-zone Fight must reach the joined front-row space");
        }

        [Test]
        public void Imported_enemy_off_the_front_row_is_out_of_range_despite_being_occupied()
        {
            var s = Setup(DeckOneScale);
            var attacker = PlaceImported(s, 100, 0, AttackerPos, LoadCard(CinderlinkRes));
            // v10: Bob's front line is Ember Recruit on Bob's front row, so the
            // occupied enemy BACK row space is two rows behind Bob's RELATIVE
            // front — out of a range-1 card's reach. (Alone, it would itself be
            // Bob's front line and in reach.)
            PlaceImported(s, 201, 1, CrossZoneFrontPos, LoadCard(EmberRecruitRes));
            PlaceImported(s, 200, 1, EnemyBackRowPos, LoadCard(AshwardSentinelRes));

            var candidates = LedgeFightMatcher.GetCandidates(s, attacker);

            CollectionAssert.DoesNotContain(
                candidates.Select(c => c.Position).ToArray(), EnemyBackRowPos,
                "v10: a range-1 card reaches only the opposing RELATIVE front line, not any occupied slot");
            Assert.AreEqual(
                LedgeFightRejection.OutOfRange,
                Rejection(s, attacker, EnemyBackRowPos));
        }

        private static LedgeFightRejection Rejection(
            LedgeGameState s, LedgeCardId attacker, LedgePosition pos)
        {
            LedgeFightMatcher.TryExplainRejection(s, attacker, pos, out var rejection);
            return rejection;
        }

        // ================= 3. colour ranks but never filters =================

        [Test]
        public void Same_coloured_imported_enemy_is_still_a_legal_target()
        {
            // All three new cards are Rha+Dau, so this is a true mirror match.
            // Colour is a RANKING: a Same-coloured enemy must stay legal, or a
            // Rha+Dau card could never attack another.
            var s = Setup(DeckOneScale);
            var attacker = PlaceImported(s, 100, 0, AttackerPos, LoadCard(CinderlinkRes));
            PlaceImported(s, 200, 1, CrossZoneFrontPos, LoadCard(AshwardSentinelRes));

            Assert.AreEqual(
                LedgeFightRejection.None,
                Rejection(s, attacker, CrossZoneFrontPos));
            Assert.DoesNotThrow(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, CrossZoneFrontPos)),
                "A same-coloured enemy must remain attackable");
        }

        [Test]
        public void Allegiance_outranks_colour_for_imported_cards()
        {
            // Neutral holds a mirror-coloured (Rha+Dau) card; the enemy holds an
            // UNCOLOURED one. Colour would prefer the neutral; allegiance must
            // win anyway and pick the enemy.
            var s = Setup(DeckOneScale);
            var neutral = new LedgePlayer(2, "Neutral") { IsNeutral = true };
            s.AddPlayer(neutral);
            s.AddZone(new LedgeZone(2, 2, 3, 3));
            var neutralPos = new LedgePosition(2, 7);

            var attacker = PlaceImported(s, 100, 0, AttackerPos, LoadCard(CinderlinkRes));
            PlaceImported(s, 200, 1, CrossZoneFrontPos, LoadCard(NoColorRes));
            PlaceImported(s, 300, 2, neutralPos, LoadCard(EmberRecruitRes));

            Assert.IsTrue(
                LedgeFightMatcher.TryFindDefaultTarget(s, attacker, out var target));
            Assert.AreEqual(
                CrossZoneFrontPos, target,
                "An enemy must outrank a neutral even when the neutral's colour ranks better");
        }

        // ================= 4. destruction gated by positive Light =================

        [Test]
        public void Fight_destroys_an_imported_card_once_dark_reaches_its_printed_Light()
        {
            // v10 (CP025): a Fight hits for the attacker's PRINTED Dark. Ashward
            // Sentinel prints Dark 2000 = TWO counters at Scale 3, which meets
            // Ember Recruit's printed Light 2000. And it is two-way: Ember
            // Recruit's Dark 2000 lands two counters back on the Sentinel,
            // whose printed Light 3000 survives them.
            var s = Setup(DeckOneScale);
            var sentinel = LoadCard(AshwardSentinelRes);
            var ember = LoadCard(EmberRecruitRes);
            var attacker = PlaceImported(s, 100, 0, AttackerPos, sentinel);
            var victim = PlaceImported(s, 200, 1, CrossZoneFrontPos, ember);
            var victimState = s.GetCardState(victim);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, CrossZoneFrontPos));

            Assert.IsFalse(s.CardStates.ContainsKey(victim),
                $"{LedgeEncounterScale.Magnitude(2, DeckOneScale)} Dark meets {ember.displayName}'s printed Light {ember.light}");
            Assert.Contains(victim, s.Players[1].Discard, "A destroyed card routes to its OWNER's discard");
            Assert.IsTrue(victimState.Energy.IsEmpty, "a destroyed card's counters go with it");
            Assert.IsTrue(s.CardStates.ContainsKey(attacker), $"{sentinel.displayName} survives the hit back");
            Assert.AreEqual(2, s.GetCardState(attacker).Energy.DarkCount, "the retaliation's two counters");
        }

        [Test]
        public void A_hit_below_printed_Light_leaves_its_counters_on_the_card()
        {
            // Cinderlink prints Dark 1000 = ONE counter: below Ashward
            // Sentinel's Light 3000, so the Sentinel keeps the counter. The
            // Sentinel's Dark 2000 hits back for two, meeting Cinderlink's
            // Light 2000.
            var s = Setup(DeckOneScale);
            var attacker = PlaceImported(s, 100, 0, AttackerPos, LoadCard(CinderlinkRes));
            var victim = PlaceImported(s, 200, 1, CrossZoneFrontPos, LoadCard(AshwardSentinelRes));

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, CrossZoneFrontPos));

            Assert.IsTrue(s.CardStates.ContainsKey(victim));
            Assert.AreEqual(1, s.GetCardState(victim).Energy.DarkCount);
            Assert.IsFalse(s.CardStates.ContainsKey(attacker), "the retaliation destroys Cinderlink");
            Assert.Contains(attacker, s.Players[0].Discard);
        }

        [Test]
        public void A_tougher_imported_card_survives_the_same_pile_that_kills_a_weaker_one()
        {
            // Ember Recruit (2000) and Ashward Sentinel (3000) differ by one
            // counter at Scale 3. Each carries one counter already; a
            // Cinderlink hit (one counter) brings each to two — the weaker is
            // destroyed, the tougher survives. (v10: separate cards, separate
            // piles — energy belongs to each card.)
            var s = Setup(DeckOneScale);
            var weak = LoadCard(EmberRecruitRes);
            var tough = LoadCard(AshwardSentinelRes);
            Assert.Less(weak.light, tough.light, "fixture assumption from imported data");

            var weakPos = CrossZoneFrontPos;
            var toughPos = new LedgePosition(1, 6);
            var attackerA = PlaceImported(s, 100, 0, AttackerPos, LoadCard(CinderlinkRes));
            var attackerB = PlaceImported(s, 101, 0, new LedgePosition(0, 6), LoadCard(CinderlinkRes));
            var weakId = PlaceImported(s, 200, 1, weakPos, weak);
            var toughId = PlaceImported(s, 201, 1, toughPos, tough);
            PreloadDark(s, weakPos, 1);
            PreloadDark(s, toughPos, 1);

            LedgeRules.Apply(s, new LedgeFightAction(0, attackerA, weakPos));
            LedgeRules.Apply(s, new LedgeFightAction(0, attackerB, toughPos));

            Assert.IsFalse(s.CardStates.ContainsKey(weakId),
                $"{weak.displayName} (Light {weak.light}) must be destroyed at 2 counters");
            Assert.IsTrue(s.CardStates.ContainsKey(toughId),
                $"{tough.displayName} (Light {tough.light}) must survive 2 counters");
            Assert.AreEqual(2, s.GetCardState(toughId).Energy.DarkCount);
            Assert.Contains(weakId, s.Players[1].Discard);
        }

        [Test]
        public void An_imported_card_with_zero_Light_is_never_destroyed_by_Fight()
        {
            // Ember Burst is a REAL cached Rha+Dau card with light 0. Zero Light
            // means "no threshold authored", which the engine treats as
            // indestructible — the sparse-corpus trap, pinned as real behaviour.
            var s = Setup(DeckOneScale);
            var zeroLight = LoadCard(EmberBurstRes);
            Assert.AreEqual(0L, zeroLight.light, "fixture assumption from imported data");
            CollectionAssert.IsNotEmpty(ColorsOf(zeroLight), "Ember Burst should be coloured");

            var attacker = PlaceImported(s, 100, 0, AttackerPos, LoadCard(CinderlinkRes));
            var victim = PlaceImported(s, 200, 1, CrossZoneFrontPos, zeroLight);

            PreloadDark(s, CrossZoneFrontPos, 8);
            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, CrossZoneFrontPos));

            Assert.IsTrue(
                s.CardStates.ContainsKey(victim),
                "Destruction requires POSITIVE Light; a zero-threshold card survives any pile");
            Assert.IsEmpty(s.Players[1].Discard);
            Assert.AreEqual(9, s.GetCardState(victim).Energy.DarkCount,
                "No breach means the energy does not clear");
        }

        [Test]
        public void Imported_K_range_thresholds_are_unbreachable_at_the_default_encounter_scale()
        {
            // Scale 0: one counter is worth 1. A printed 2000 would need 2000
            // Fights. This is why the scale is set explicitly everywhere above.
            var s = Setup(0);
            var card = LoadCard(EmberRecruitRes);
            var attacker = PlaceImported(s, 100, 0, AttackerPos, LoadCard(CinderlinkRes));
            var victim = PlaceImported(s, 200, 1, CrossZoneFrontPos, card);

            LedgeRules.Apply(s, new LedgeFightAction(0, attacker, CrossZoneFrontPos));

            // v10: printed Dark converts to counters at the SAME scale the
            // thresholds are read at, so Scale 0 changes the counter count, not
            // the outcome: Cinderlink's Dark 1000 is 1000 counters worth 1 each,
            // still below Ember Recruit's printed Light 2000.
            Assert.IsTrue(s.CardStates.ContainsKey(victim));
            Assert.AreEqual(1000, s.GetCardState(victim).Energy.DarkCount);
            Assert.AreEqual(
                1L, LedgeEncounterScale.Magnitude(1, 0),
                "At Scale 0 a counter carries 1");
        }

        [Test]
        public void An_allied_imported_card_is_never_a_legal_Fight_target()
        {
            // Friendly fire guard, with real data: Fight resolves against the
            // whole space, so any allied occupant makes it illegal.
            var s = Setup(DeckOneScale);
            var attacker = PlaceImported(s, 100, 0, AttackerPos, LoadCard(CinderlinkRes));
            PlaceImported(s, 101, 0, LocalAdjacentPos, LoadCard(EmberRecruitRes));

            Assert.AreEqual(
                LedgeFightRejection.AlliedSpace,
                Rejection(s, attacker, LocalAdjacentPos));
            Assert.Throws<System.InvalidOperationException>(
                () => LedgeRules.Apply(s, new LedgeFightAction(0, attacker, LocalAdjacentPos)));
            Assert.IsTrue(s.CardStates.ContainsKey(new LedgeCardId(101)));
        }
    }
}
