using System.IO;
using System.Linq;
using Magi.LedgeBoardGame.Models;
using Magi.LedgeTCG.Editor.WikiImport;
using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// Integration test for the full baker pipeline. Feeds a Wild-Grove-shaped
    /// rendered fragment through WikiCardHtmlBaker.BakeCardHtml and verifies
    /// the expected post-conditions (styles applied, colorinfo linkified,
    /// rules variables substituted, tags rewritten, scripts stripped).
    ///
    /// The primitives that produce each piece of CSS are covered by
    /// LedgeCardHtmlBakerTests; this test checks the orchestration — that
    /// BakeCardHtml wires the DOM pass to the primitives correctly.
    public class WikiCardHtmlBakerTests
    {
        private const string FixturePath =
            "Assets/Tests/EditMode/Fixtures/WildGroveRendered.html";

        private static string LoadFixture()
        {
            var full = Path.Combine(Application.dataPath, "..", FixturePath);
            return File.ReadAllText(full);
        }

        [Test]
        public void WildGrove_bake_produces_expected_structure()
        {
            var input = LoadFixture();
            var baked = WikiCardHtmlBaker.BakeCardHtml(input);

            Assert.That(baked, Is.Not.Null.And.Not.Empty);
            StringAssert.Contains("<div class=\"lg-card\"", baked);
            Assert.That(baked, Does.Not.Contain("<script"),
                "<script> elements must be stripped");
        }

        [Test]
        public void WildGrove_bake_applies_dau_gradient_to_namebar()
        {
            var baked = WikiCardHtmlBaker.BakeCardHtml(LoadFixture());
            // Dau is rgb(192,64,128); single-color gradient is rgb(c) → rgb(c-32)
            StringAssert.Contains("linear-gradient(135deg", baked);
            StringAssert.Contains("rgb(192,64,128)", baked);
        }

        [Test]
        public void WildGrove_bake_sets_card_border_color()
        {
            var baked = WikiCardHtmlBaker.BakeCardHtml(LoadFixture());
            // avgDark = round(192*0.7), round(64*0.7), round(128*0.7) = 134,45,90
            StringAssert.Contains("border-color: rgb(134,45,90)", baked);
        }

        [Test]
        public void WildGrove_bake_linkifies_colorinfo()
        {
            var baked = WikiCardHtmlBaker.BakeCardHtml(LoadFixture());
            StringAssert.Contains(
                "href=\"/Games+The_Ledge+Ledge_Card_Game+Color+Dau\"", baked);
            StringAssert.Contains(">DAU<", baked);
        }

        [Test]
        public void WildGrove_bake_linkifies_rarity()
        {
            var baked = WikiCardHtmlBaker.BakeCardHtml(LoadFixture());
            StringAssert.Contains(
                "href=\"/Games+The_Ledge+Ledge_Card_Game+Rarity+Common\"", baked);
        }

        [Test]
        public void WildGrove_bake_substitutes_rules_variables()
        {
            var baked = WikiCardHtmlBaker.BakeCardHtml(LoadFixture());
            Assert.That(baked, Does.Not.Contain("%ec%"),
                "variable placeholders must be substituted");
            Assert.That(baked, Does.Not.Contain("%cn%"));
            StringAssert.Contains("1K light or 1K dark to Wild Grove", baked);
        }

        [Test]
        public void WildGrove_bake_rewrites_tag_pills()
        {
            var baked = WikiCardHtmlBaker.BakeCardHtml(LoadFixture());
            StringAssert.Contains("class=\"lg-card-tag\"", baked);
            StringAssert.Contains(
                "href=\"/Games+The_Ledge+Ledge_Card_Game+Keywords+Wild\"", baked);
            StringAssert.Contains(
                "href=\"/Games+The_Ledge+Ledge_Card_Game+Keywords+Energy\"", baked);
            StringAssert.Contains(
                "href=\"/Games+The_Ledge+Ledge_Card_Game+Keywords+Source\"", baked);
        }

        [Test]
        public void WildGrove_bake_emits_no_warning_for_single_color()
        {
            var baked = WikiCardHtmlBaker.BakeCardHtml(LoadFixture());
            Assert.That(baked, Does.Not.Contain("lg-card-color-warn"),
                "Dau alone is a valid combo — no warning should appear");
        }

        [Test]
        public void WildGrove_threshold_parse_yields_long_values_from_K_notation()
        {
            // Fixture prints "2K" for both .lg-card-light and .lg-card-dark.
            // Parser must expand K → 1e3 and round into long so the SO can
            // carry values that overflow int (realistic upper bound ~9B).
            var ok = WikiCardHtmlBaker.TryParsePrintedThresholds(
                LoadFixture(), out var light, out var dark);
            Assert.IsTrue(ok, "Both thresholds present in fixture");
            Assert.AreEqual(2000L, light);
            Assert.AreEqual(2000L, dark);
        }

        [Test]
        public void Threshold_parse_returns_false_when_selectors_missing()
        {
            const string noThresholds =
                "<div class=\"lg-card\"><div class=\"lg-card-name\">X</div></div>";
            var ok = WikiCardHtmlBaker.TryParsePrintedThresholds(
                noThresholds, out var light, out var dark);
            Assert.IsFalse(ok);
            Assert.AreEqual(0L, light);
            Assert.AreEqual(0L, dark);
        }

        // ---- CP018: wheel colour ingestion from .lg-card-colorinfo ----
        //
        // The wiki authors colour per card as a +card_color subcard, which the
        // rendered HTML surfaces as .lg-card-colorinfo — either as
        // .pointer-item elements or as plain comma-separated text. These parse
        // into the shared twelve-colour Magi.LedgeBoardGame.Models.LedgeColor.
        //
        // Note the deliberate asymmetry with the baker's own colour handling:
        // the visual path (LedgeCardHtmlBaker.SortColorNames) knows "ohm" and
        // "wry" and orders for display starting at rha. The shared wheel enum
        // has neither, and orders by ring index. These tests pin the shared
        // model, not the visual one.

        private static string ColorInfo(string inner) =>
            "<div class=\"lg-card\"><span class=\"lg-card-colorinfo\">" + inner + "</span></div>";

        [Test]
        public void Colors_parse_from_fixture_pointer_item()
        {
            var ok = WikiCardHtmlBaker.TryParsePrintedColors(LoadFixture(), out var colors);

            Assert.IsTrue(ok);
            CollectionAssert.AreEqual(new[] { LedgeColor.Dau }, colors.ToArray());
        }

        [Test]
        public void Colors_parse_from_plain_comma_separated_text()
        {
            // The live shape for a dual-colour card, e.g. Water = "Ela, Biz".
            var ok = WikiCardHtmlBaker.TryParsePrintedColors(
                ColorInfo("Ela, Biz"), out var colors);

            Assert.IsTrue(ok);
            CollectionAssert.AreEqual(
                new[] { LedgeColor.Ela, LedgeColor.Biz }, colors.ToArray());
        }

        [Test]
        public void Colors_are_returned_in_ring_order_not_source_order()
        {
            // Rha is ring index 6, Ela is 0 — output must not echo input order.
            var ok = WikiCardHtmlBaker.TryParsePrintedColors(
                ColorInfo("Rha, Ela"), out var colors);

            Assert.IsTrue(ok);
            CollectionAssert.AreEqual(
                new[] { LedgeColor.Ela, LedgeColor.Rha }, colors.ToArray());
        }

        [Test]
        public void Colors_tolerate_casing_whitespace_and_deduplicate()
        {
            var ok = WikiCardHtmlBaker.TryParsePrintedColors(
                ColorInfo("  dau ,\n RHA \t, Dau ;rha "), out var colors);

            Assert.IsTrue(ok);
            CollectionAssert.AreEqual(
                new[] { LedgeColor.Rha, LedgeColor.Dau }, colors.ToArray());
        }

        [Test]
        public void Colors_parse_leaf_name_from_full_card_path_pointer_items()
        {
            var ok = WikiCardHtmlBaker.TryParsePrintedColors(
                ColorInfo(
                    "<div class=\"pointer-list\">"
                    + "<div class=\"pointer-item\">Games+The Ledge+Ledge Card Game+Color+Dau</div>"
                    + "<div class=\"pointer-item\">Games+The Ledge+Ledge Card Game+Color+Biz</div>"
                    + "</div>"),
                out var colors);

            Assert.IsTrue(ok);
            CollectionAssert.AreEqual(
                new[] { LedgeColor.Biz, LedgeColor.Dau }, colors.ToArray());
        }

        [Test]
        public void Non_wheel_and_unknown_names_are_ignored_without_throwing()
        {
            // Ohm and Wry exist in the visual template but are NOT part of the
            // shared twelve-colour wheel. They must be dropped, not crash.
            Assert.DoesNotThrow(() =>
            {
                var ok = WikiCardHtmlBaker.TryParsePrintedColors(
                    ColorInfo("Ohm, Dau, Wry, Banana"), out var colors);
                Assert.IsTrue(ok);
                CollectionAssert.AreEqual(new[] { LedgeColor.Dau }, colors.ToArray());
            });
        }

        [Test]
        public void Numeric_tokens_do_not_parse_as_enum_ordinals()
        {
            // Guard against Enum.TryParse accepting "0" as Ela.
            var ok = WikiCardHtmlBaker.TryParsePrintedColors(
                ColorInfo("0, 6, 11"), out var colors);

            Assert.IsTrue(ok, "colorinfo was present");
            CollectionAssert.IsEmpty(colors.ToArray());
        }

        [Test]
        public void Colorinfo_present_but_no_wheel_colours_returns_true_and_empty()
        {
            // True-with-empty is the signal to CLEAR stale colours, as distinct
            // from false, which means "leave whatever is already there".
            var ok = WikiCardHtmlBaker.TryParsePrintedColors(
                ColorInfo("Ohm"), out var colors);

            Assert.IsTrue(ok);
            CollectionAssert.IsEmpty(colors.ToArray());
        }

        [Test]
        public void Missing_colorinfo_returns_false_and_empty()
        {
            var ok = WikiCardHtmlBaker.TryParsePrintedColors(
                "<div class=\"lg-card\"><div class=\"lg-card-name\">X</div></div>",
                out var colors);

            Assert.IsFalse(ok);
            CollectionAssert.IsEmpty(colors.ToArray());
        }

        [Test]
        public void Empty_html_returns_false_and_empty()
        {
            var ok = WikiCardHtmlBaker.TryParsePrintedColors(null, out var colors);

            Assert.IsFalse(ok);
            CollectionAssert.IsEmpty(colors.ToArray());
        }

        // ---- CP018: rendered-fetch gate backfills colourless assets ----

        [Test]
        public void NeedsRenderedFetch_is_true_when_colors_are_empty()
        {
            var card = ScriptableObject.CreateInstance<LedgeCard>();
            try
            {
                card.wikiHash = "h1";
                card.bakedHtml = "<div/>";
                card.light = 2000;
                card.dark = 2000;
                card.colors.Clear();

                Assert.IsTrue(WikiImporter.NeedsRenderedFetch(card, "h1", null),
                    "an asset imported before CP018 must refetch once to backfill colours");
            }
            finally { Object.DestroyImmediate(card); }
        }

        [Test]
        public void NeedsRenderedFetch_is_true_when_colors_are_null()
        {
            var card = ScriptableObject.CreateInstance<LedgeCard>();
            try
            {
                card.wikiHash = "h1";
                card.bakedHtml = "<div/>";
                card.light = 2000;
                card.dark = 2000;
                card.colors = null;

                Assert.IsTrue(WikiImporter.NeedsRenderedFetch(card, "h1", null));
            }
            finally { Object.DestroyImmediate(card); }
        }

        // CONTRACT CORRECTION 2026-10-30 — before/after
        // BEFORE: asserted NeedsRenderedFetch == false (no rendered READ for a populated card).
        //         Was: NeedsRenderedFetch_is_false_when_fully_populated.
        // AFTER:  asserts the rendered READ happens AND the write is suppressed (Unchanged).
        // WHY:    the provider exposes no dependency revision and the parent raw payload is a
        //         byte-identical template, so a parent-keyed gate cannot see a child edit —
        //         measured REFUTED in scenarios s3/s4/s5 (renderedFetches=0) while these tests were
        //         green. The cost guarantee is "unchanged ⇒ no WRITE", never "no READ".
        // NOT WEAKENED: the write-suppression assertion is strictly stronger than the gate
        //         assertion it replaces; zero-write and freshness coverage both increase.
        [Test]
        public void NeedsRenderedFetch_is_true_when_fully_populated_but_reread_writes_nothing()
        {
            // SYNTHETIC FIXTURE — hand-authored, not captured provider data
            const string html =
                "<!-- SYNTHETIC FIXTURE — hand-authored, not captured provider data -->" +
                "<div class=\"lg-card\"><div class=\"lg-card-bottombar\">" +
                "<span class=\"lg-card-dark\"><div class=\"card-slot\">3K</div></span>" +
                "<span class=\"lg-card-colorinfo\">Dau</span>" +
                "<span class=\"lg-card-light\"><div class=\"card-slot\">2K</div></span>" +
                "</div></div>";
            var detail = new CardDetail
            {
                Name = "Games+The Ledge+Ledge Card Game+Card+Baker", UpdatedAt = "h1", Content = "raw",
            };
            // Fully populated exactly as a previous import of `html` left it.
            var card = WikiImporter.BuildNewCard(detail, null, WikiImporter.ParseRendered(html));
            try
            {
                Assert.AreEqual(2000, card.light);
                Assert.AreEqual(3000, card.dark);
                CollectionAssert.AreEqual(new[] { LedgeColor.Dau }, card.colors.ToArray());

                Assert.IsTrue(WikiImporter.NeedsRenderedFetch(card, "h1", null),
                    "a populated card is still rendered-READ");
                int backfilled = 0;
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Unchanged,
                    WikiImporter.ApplyCardUpdate(
                        card, detail, null, WikiImporter.ParseRendered(html), ref backfilled),
                    "re-reading an unchanged payload must write nothing");
            }
            finally { Object.DestroyImmediate(card); }
        }
    }
}
