using Magi.LedgeBoardGame.Models;
using Magi.LedgeTCG.Editor.WikiImport;
using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// v10 (CP025) — the printed ENERGY COST (card size) is real imported
    /// data: parsed from the rendered card's `+energy_cost` slot, carried into
    /// LedgeCard and the import cache, and never invented. A cost that is not
    /// Parsed is unknown — never 0, never "small".
    public class WikiEnergyCostTests
    {
        private static string Card(string costSlot) =>
            "<div class=\"lg-card\"><span class=\"lg-card-cost\">" + costSlot + "</span></div>";

        [Test]
        public void A_rendered_cost_slot_parses_with_the_K_suffix()
        {
            var html = Card("<div class=\"card-slot content-view RIGHT-energy_cost\">2K</div>");
            Assert.IsTrue(WikiCardHtmlBaker.TryParsePrintedEnergyCost(html, out var cost, out var state));
            Assert.AreEqual(2000L, cost);
            Assert.AreEqual(WikiThresholdState.Parsed, state);
        }

        [Test]
        public void The_legacy_basecost_slot_is_read_too()
        {
            var html = Card("<div class=\"card-slot content-view RIGHT-basecost\">1.5K</div>");
            Assert.IsTrue(WikiCardHtmlBaker.TryParsePrintedEnergyCost(html, out var cost, out _));
            Assert.AreEqual(1500L, cost);
        }

        [Test]
        public void An_unauthored_cost_is_SourceAbsent_not_zero()
        {
            var html = Card("<div class=\"card-slot unknown-view RIGHT-energy_cost\">add_box</div>");
            Assert.IsFalse(WikiCardHtmlBaker.TryParsePrintedEnergyCost(html, out var cost, out var state));
            Assert.AreEqual(WikiThresholdState.SourceAbsent, state);
            Assert.AreEqual(0L, cost, "the out value is meaningless unless Parsed");
        }

        [Test]
        public void Unreadable_or_missing_cost_is_ParseFailed_and_empty_input_is_Unknown()
        {
            Assert.IsFalse(WikiCardHtmlBaker.TryParsePrintedEnergyCost(
                Card("<div class=\"card-slot RIGHT-energy_cost\">lots</div>"), out _, out var s1));
            Assert.AreEqual(WikiThresholdState.ParseFailed, s1);
            Assert.IsFalse(WikiCardHtmlBaker.TryParsePrintedEnergyCost(
                "<div class=\"lg-card\"></div>", out _, out var s2));
            Assert.AreEqual(WikiThresholdState.ParseFailed, s2);
            Assert.IsFalse(WikiCardHtmlBaker.TryParsePrintedEnergyCost("", out _, out var s3));
            Assert.AreEqual(WikiThresholdState.Unknown, s3);
        }

        [Test]
        public void An_unparsed_cost_reaches_the_rules_as_unknown_never_as_zero()
        {
            var card = ScriptableObject.CreateInstance<LedgeCard>();
            try
            {
                card.energyCost = 0;
                card.energyCostState = WikiThresholdState.ParseFailed;
                Assert.IsNull(card.EnergyCostOrNull);
                Assert.IsNull(LedgeCardStats.From(card).EnergyCost);
                card.energyCostState = WikiThresholdState.Parsed;
                card.energyCost = 3000;
                Assert.AreEqual(3000L, LedgeCardStats.From(card).EnergyCost);
                Assert.AreEqual(1, LedgeCardStats.From(card).Range, "range defaults to 1");
            }
            finally { Object.DestroyImmediate(card); }
        }

        [TestCase("Ashward_Sentinel")]
        [TestCase("Cinderlink")]
        [TestCase("Ashfang_Brute")]
        [TestCase("Ember_Recruit")]
        public void The_demo_cards_carry_their_real_imported_cost_of_2K(string leaf)
        {
            var card = Resources.Load<LedgeCard>("Ledge/Cards/Games_The_Ledge_Ledge_Card_Game_Card_" + leaf);
            Assert.IsNotNull(card, $"imported card {leaf} missing from the cache");
            Assert.AreEqual(WikiThresholdState.Parsed, card.energyCostState,
                "run the v10 energy-cost backfill (LedgeEnergyCostBackfill) so the cache carries the cost");
            Assert.AreEqual(2000L, card.energyCost, $"{leaf}: the wiki prints energy cost 2K");

            // And the stored bake still says so: the value is re-derivable.
            Assert.IsTrue(WikiCardHtmlBaker.TryParsePrintedEnergyCost(card.bakedHtml, out var again, out _));
            Assert.AreEqual(card.energyCost, again);
        }
    }
}
