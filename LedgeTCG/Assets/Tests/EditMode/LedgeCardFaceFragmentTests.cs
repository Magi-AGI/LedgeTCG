using System.Linq;
using Magi.LedgeTCG.UI;
using NUnit.Framework;
using TMPro;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// v7 "one real card face": proves that the REAL bakedHtml on the imported
    /// demo cards now reaches LedgeCardFaceRenderer and renders the values a
    /// player has to read, and that the face is no longer stretched.
    ///
    /// These tests load the SAME Resources assets LedgeFightDemo loads, so a
    /// re-import that changes the markup or the printed numbers fails here
    /// rather than quietly producing a wrong-looking card.
    public class LedgeCardFaceFragmentTests
    {
        private const string Sentinel = "Ledge/Cards/Games_The_Ledge_Ledge_Card_Game_Card_Ashward_Sentinel";
        private const string Cinderlink = "Ledge/Cards/Games_The_Ledge_Ledge_Card_Game_Card_Cinderlink";
        private const string EmberRecruit = "Ledge/Cards/Games_The_Ledge_Ledge_Card_Game_Card_Ember_Recruit";
        private const string AshfangBrute = "Ledge/Cards/Games_The_Ledge_Ledge_Card_Game_Card_Ashfang_Brute";

        private static readonly string[] AllDemoCards =
            { Sentinel, Cinderlink, EmberRecruit, AshfangBrute };

        private static LedgeCard Load(string path)
        {
            var card = Resources.Load<LedgeCard>(path);
            Assert.IsNotNull(card, "Missing imported card asset: " + path);
            return card;
        }

        // ============ 1. the fragment is what unblocks the renderer ============

        [Test]
        public void Raw_imported_bakedHtml_still_contains_the_tags_the_parser_rejects()
        {
            // The premise of the whole fix. If this ever fails, the importer
            // changed and the extraction may no longer be needed.
            foreach (var path in AllDemoCards)
            {
                var raw = Load(path).bakedHtml;
                Assert.IsNotEmpty(raw, path + ": bakedHtml should be populated on disk");
                StringAssert.Contains("<h2", raw, path + ": expected page chrome <h2>");
                StringAssert.Contains("<button", raw, path + ": expected page chrome <button>");
            }
        }

        [Test]
        public void Extracted_fragment_drops_the_page_chrome_and_keeps_the_face()
        {
            foreach (var path in AllDemoCards)
            {
                var fragment = LedgeCardFaceHtml.ExtractCardFragment(Load(path).bakedHtml);
                Assert.IsNotNull(fragment, path + ": extraction returned null");
                StringAssert.Contains("class=\"lg-card\"", fragment, path);
                Assert.IsFalse(fragment.Contains("<h2"), path + ": <h2> leaked into the fragment");
                Assert.IsFalse(fragment.Contains("<button"), path + ": <button> leaked into the fragment");
                StringAssert.EndsWith("</div>", fragment.TrimEnd(),
                    path + ": fragment must be a balanced subtree");
            }
        }

        [Test]
        public void Extracted_fragment_parses_under_the_UNWIDENED_parser()
        {
            // No tag was added to HtmlSubsetParser for this feature. If this
            // passes, the allow-list did not have to move.
            foreach (var path in AllDemoCards)
            {
                var fragment = LedgeCardFaceHtml.ExtractCardFragment(Load(path).bakedHtml);
                Assert.DoesNotThrow(() => HtmlSubsetParser.Parse(fragment),
                    path + ": the .lg-card fragment must parse as-is");
            }
        }

        [Test]
        public void Extraction_is_null_safe_and_never_throws_on_junk()
        {
            Assert.IsNull(LedgeCardFaceHtml.ExtractCardFragment(null));
            Assert.IsNull(LedgeCardFaceHtml.ExtractCardFragment(""));
            Assert.IsNull(LedgeCardFaceHtml.ExtractCardFragment("<div>no card here</div>"));
            // Unbalanced: must report failure, not an exception, so the demo
            // can fall back to the name label.
            Assert.IsNull(LedgeCardFaceHtml.ExtractCardFragment("<div class=\"lg-card\"><span>"));
        }

        [Test]
        public void Extraction_survives_angle_brackets_inside_attribute_values()
        {
            // A regex-based scan ends the tag early on these. The imported
            // pages really do carry '>' inside data-* and title payloads.
            const string html =
                "<div class=\"lg-card\" data-note=\"a > b and c < d\">"
                + "<div title=\"x > y\">inner</div></div><h2>chrome</h2>";
            var fragment = LedgeCardFaceHtml.ExtractCardFragment(html);
            Assert.AreEqual(
                "<div class=\"lg-card\" data-note=\"a > b and c < d\">"
                + "<div title=\"x > y\">inner</div></div>", fragment);
        }

        // ============ 2. the rendered face shows the REAL values ============

        private static TextMeshProUGUI Text(GameObject host, string path)
        {
            var t = host.transform.Find(path);
            Assert.IsNotNull(t, "Missing face element: " + path);
            var tmp = t.GetComponent<TextMeshProUGUI>();
            Assert.IsNotNull(tmp, "Not a TMP element: " + path);
            return tmp;
        }

        private static GameObject RenderFace(string resourcePath)
        {
            var card = Load(resourcePath);
            var fragment = LedgeCardFaceHtml.ExtractCardFragment(card.bakedHtml);
            Assert.IsNotNull(fragment, resourcePath + ": no fragment to render");
            var host = new GameObject("FaceHost");
            host.AddComponent<LedgeCardFaceRenderer>().Render(fragment);
            return host;
        }

        [Test]
        public void Ashward_Sentinel_face_shows_its_real_printed_values()
        {
            // The PRIMARY acceptance target. 3K Light / 2K Dark, Rha+Dau.
            var host = RenderFace(Sentinel);
            try
            {
                Assert.AreEqual("Ashward Sentinel",
                    Text(host, "FaceCanvas/LgCard/Namebar/Name").text);
                Assert.AreEqual("2K", Text(host, "FaceCanvas/LgCard/Namebar/Cost").text);
                Assert.AreEqual("3K",
                    Text(host, "FaceCanvas/LgCard/Bottombar/Light/LightText").text,
                    "Sentinel prints 3000 Light");
                Assert.AreEqual("2K",
                    Text(host, "FaceCanvas/LgCard/Bottombar/Dark/DarkText").text,
                    "Sentinel prints 2000 Dark");
                StringAssert.Contains("RHA",
                    Text(host, "FaceCanvas/LgCard/Bottombar/ColorInfo").text.ToUpperInvariant());
                StringAssert.Contains("DAU",
                    Text(host, "FaceCanvas/LgCard/Bottombar/ColorInfo").text.ToUpperInvariant());
                Assert.AreEqual("Common",
                    Text(host, "FaceCanvas/LgCard/Overlay/Rarity").text);
            }
            finally { Object.DestroyImmediate(host); }
        }

        [Test]
        public void Contrasting_values_render_differently_Cinderlink_1K_dark_vs_Sentinel_3K_light()
        {
            // The whole point of a readable face: two cards whose numbers
            // differ must SHOW different numbers. If the renderer were pulling
            // from a template or a stale cache, these would match.
            var sentinel = RenderFace(Sentinel);
            var cinderlink = RenderFace(Cinderlink);
            try
            {
                var sLight = Text(sentinel, "FaceCanvas/LgCard/Bottombar/Light/LightText").text;
                var sDark = Text(sentinel, "FaceCanvas/LgCard/Bottombar/Dark/DarkText").text;
                var cLight = Text(cinderlink, "FaceCanvas/LgCard/Bottombar/Light/LightText").text;
                var cDark = Text(cinderlink, "FaceCanvas/LgCard/Bottombar/Dark/DarkText").text;

                Assert.AreEqual("3K", sLight);
                Assert.AreEqual("2K", sDark);
                Assert.AreEqual("2K", cLight);
                Assert.AreEqual("1K", cDark, "Cinderlink prints 1000 Dark");

                Assert.AreNotEqual(sLight, cLight, "Light must differ between these two faces");
                Assert.AreNotEqual(sDark, cDark, "Dark must differ between these two faces");
                Assert.AreNotEqual(
                    Text(sentinel, "FaceCanvas/LgCard/Namebar/Name").text,
                    Text(cinderlink, "FaceCanvas/LgCard/Namebar/Name").text);
            }
            finally
            {
                Object.DestroyImmediate(sentinel);
                Object.DestroyImmediate(cinderlink);
            }
        }

        [Test]
        public void Rendered_face_values_agree_with_the_cards_numeric_fields()
        {
            // Ties the printed glyphs to the data the rules engine reads, so a
            // face cannot drift away from the card that is actually fighting.
            foreach (var path in AllDemoCards)
            {
                var card = Load(path);
                var host = RenderFace(path);
                try
                {
                    var light = Text(host, "FaceCanvas/LgCard/Bottombar/Light/LightText").text;
                    var dark = Text(host, "FaceCanvas/LgCard/Bottombar/Dark/DarkText").text;
                    Assert.AreEqual(ThousandsLabel(card.light), light, path + " light");
                    Assert.AreEqual(ThousandsLabel(card.dark), dark, path + " dark");
                    Assert.AreEqual(card.displayName,
                        Text(host, "FaceCanvas/LgCard/Namebar/Name").text, path + " name");
                }
                finally { Object.DestroyImmediate(host); }
            }
        }

        private static string ThousandsLabel(long v) => (v / 1000L) + "K";

        [Test]
        public void All_four_demo_cards_build_every_face_slot()
        {
            foreach (var path in AllDemoCards)
            {
                var host = RenderFace(path);
                try
                {
                    var root = host.transform.Find("FaceCanvas/LgCard");
                    Assert.IsNotNull(root, path + ": no LgCard root");
                    foreach (var slot in new[]
                        { "Namebar", "Artbox", "Overlay", "Textbox", "Bottombar", "Credits" })
                        Assert.IsNotNull(root.Find(slot), path + ": missing slot " + slot);
                }
                finally { Object.DestroyImmediate(host); }
            }
        }

        // ============ 3. the face is not stretched ============

        [Test]
        public void Face_canvas_scale_is_uniform_on_both_axes()
        {
            // The legibility defect: a 350x490 face squeezed onto a 0.78x0.80
            // card used two different factors and stretched every glyph ~36%
            // horizontally. One factor, both axes.
            var host = RenderFace(Sentinel);
            try
            {
                var canvas = host.transform.Find("FaceCanvas");
                Assert.IsNotNull(canvas);
                var s = canvas.localScale;
                Assert.AreEqual(s.x, s.y, 1e-7f,
                    "Non-uniform face scale stretches the card's text");
                Assert.AreEqual(LedgeCardFaceRenderer.FaceScale, s.x, 1e-7f);
            }
            finally { Object.DestroyImmediate(host); }
        }

        [Test]
        public void Face_fits_inside_the_board_cards_world_footprint()
        {
            // Letterboxed, not cropped: the face must not spill past the card.
            float w = LedgeCardFaceRenderer.LogicalWidth * LedgeCardFaceRenderer.FaceScale;
            float h = LedgeCardFaceRenderer.LogicalHeight * LedgeCardFaceRenderer.FaceScale;
            Assert.LessOrEqual(w, LedgeCardFaceRenderer.CardWorldWidth + 1e-5f,
                "Face wider than the card");
            Assert.LessOrEqual(h, LedgeCardFaceRenderer.CardWorldHeight + 1e-5f,
                "Face taller than the card");
            // And it must actually be the LARGEST such fit, or we are throwing
            // away pixels we could have spent on legibility.
            bool touchesAnEdge =
                Mathf.Approximately(w, LedgeCardFaceRenderer.CardWorldWidth)
                || Mathf.Approximately(h, LedgeCardFaceRenderer.CardWorldHeight);
            Assert.IsTrue(touchesAnEdge, "Face should fill one axis of the card exactly");
        }

        [Test]
        public void Rendered_face_preserves_the_logical_card_aspect_ratio()
        {
            var host = RenderFace(Sentinel);
            try
            {
                var canvas = host.transform.Find("FaceCanvas");
                var rt = (RectTransform)canvas;
                float worldW = rt.sizeDelta.x * canvas.localScale.x;
                float worldH = rt.sizeDelta.y * canvas.localScale.y;
                float logical = (float)LedgeCardFaceRenderer.LogicalWidth
                              / LedgeCardFaceRenderer.LogicalHeight;
                Assert.AreEqual(logical, worldW / worldH, 1e-4f,
                    "Rendered aspect must match the baked 350x490 layout");
            }
            finally { Object.DestroyImmediate(host); }
        }

        // ============ 4. the glance fields are the biggest type ============

        [Test]
        public void Light_and_dark_badges_use_the_largest_type_on_the_face()
        {
            // Lake reads light/dark at a glance; nothing smaller may outrank
            // them. The rules body and the rarity tag are deliberately
            // secondary. (The credit strip is NOT asserted here: the imported
            // pages leave the illustrator/designer slots as unresolved stubs,
            // so those spans carry no text and the renderer builds no label.)
            var host = RenderFace(Sentinel);
            try
            {
                float badge = Text(host, "FaceCanvas/LgCard/Bottombar/Light/LightText").fontSize;
                float rules = Text(host, "FaceCanvas/LgCard/Textbox/Rules").fontSize;
                float rarity = Text(host, "FaceCanvas/LgCard/Overlay/Rarity").fontSize;
                Assert.Greater(badge, rules, "Badges must outsize the rules body");
                Assert.Greater(badge, rarity, "Badges must outsize the rarity tag");
                Assert.GreaterOrEqual(badge, 15f, "Badge type too small to read at play zoom");

                float nameSize = Text(host, "FaceCanvas/LgCard/Namebar/Name").fontSize;
                Assert.Greater(nameSize, rules, "The card name must outsize the rules body");
            }
            finally { Object.DestroyImmediate(host); }
        }
    }
}
