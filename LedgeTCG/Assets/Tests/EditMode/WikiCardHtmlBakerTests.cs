using System.IO;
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
    }
}
