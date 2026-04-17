using Magi.LedgeBoardGame.Models;
using Magi.LedgeTCG.UI;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Magi.LedgeTCG.Tests.PlayMode
{
    /// Smoke test for the world-space face renderer. Feeds the renderer a
    /// hand-crafted baked-HTML fragment that exercises the core paths
    /// (gradient namebar, border color, rules rich-text) and asserts the
    /// resulting GameObject tree contains the expected slots.
    public class LedgeCardFaceRendererTests
    {
        private const string BakedHtml =
            "<style>.lg-card { }</style>" +
            "<div class=\"lg-card\" style=\"background: rgb(240,237,232); border-color: rgb(134,45,90);\">" +
              "<div class=\"lg-card-namebar\" style=\"background: linear-gradient(135deg, rgb(192,64,128), rgb(160,32,96));\">" +
                "<span class=\"lg-card-name\">Wild Grove</span>" +
                "<span class=\"lg-card-cost\">1K</span>" +
              "</div>" +
              "<div class=\"lg-card-artbox\"></div>" +
              "<div class=\"lg-card-overlay\">" +
                "<span class=\"lg-card-flavor\"><em>Flavor</em></span>" +
                "<span class=\"lg-card-rarity\">Common</span>" +
              "</div>" +
              "<div class=\"lg-card-textbox\">" +
                "<div class=\"lg-card-rules\">" +
                  "<p><strong>Wild</strong> &#8212; Wild cards can't be Concealed.</p>" +
                  "<p>Adds energy to Wild Grove.</p>" +
                "</div>" +
              "</div>" +
              "<div class=\"lg-card-bottombar\" style=\"background: rgb(85,85,85);\">" +
                "<span class=\"lg-card-dark\">2K</span>" +
                "<span class=\"lg-card-colorinfo\">DAU</span>" +
                "<span class=\"lg-card-light\">2K</span>" +
              "</div>" +
              "<div class=\"lg-card-credits\">" +
                "<span>Imagen 3</span>" +
                "<span>Lake Watkins</span>" +
              "</div>" +
            "</div>";

        [Test]
        public void Render_builds_canvas_with_expected_slots()
        {
            var host = new GameObject("Host");
            try
            {
                var renderer = host.AddComponent<LedgeCardFaceRenderer>();
                renderer.Render(BakedHtml);

                var canvas = host.GetComponentInChildren<Canvas>();
                Assert.IsNotNull(canvas, "FaceCanvas should be built under host");
                Assert.AreEqual(RenderMode.WorldSpace, canvas.renderMode);
                Assert.IsNotNull(renderer.CardRoot, "CardRoot should be set");

                Assert.IsNotNull(host.transform.Find("FaceCanvas/LgCard/Namebar"),
                    "Namebar slot should exist");
                Assert.IsNotNull(host.transform.Find("FaceCanvas/LgCard/Bottombar"),
                    "Bottombar slot should exist");
                Assert.IsNotNull(host.transform.Find("FaceCanvas/LgCard/Textbox"),
                    "Textbox slot should exist");
            }
            finally { Object.DestroyImmediate(host); }
        }

        [Test]
        public void Render_populates_name_and_cost_text()
        {
            var host = new GameObject("Host");
            try
            {
                host.AddComponent<LedgeCardFaceRenderer>().Render(BakedHtml);
                var nameGo = host.transform.Find("FaceCanvas/LgCard/Namebar/Name");
                var costGo = host.transform.Find("FaceCanvas/LgCard/Namebar/Cost");
                Assert.IsNotNull(nameGo);
                Assert.IsNotNull(costGo);
                Assert.AreEqual("Wild Grove", nameGo.GetComponent<TextMeshProUGUI>().text);
                Assert.AreEqual("1K", costGo.GetComponent<TextMeshProUGUI>().text);
            }
            finally { Object.DestroyImmediate(host); }
        }

        [Test]
        public void Render_rules_text_uses_tmp_rich_bold_for_strong()
        {
            var host = new GameObject("Host");
            try
            {
                host.AddComponent<LedgeCardFaceRenderer>().Render(BakedHtml);
                var rules = host.transform.Find("FaceCanvas/LgCard/Textbox/Rules");
                Assert.IsNotNull(rules);
                var tmp = rules.GetComponent<TextMeshProUGUI>();
                StringAssert.Contains("<b>Wild</b>", tmp.text);
                StringAssert.Contains("\u2014", tmp.text);
                StringAssert.Contains("Adds energy to Wild Grove.", tmp.text);
            }
            finally { Object.DestroyImmediate(host); }
        }

        [Test]
        public void Render_namebar_background_is_gradient_sprite()
        {
            var host = new GameObject("Host");
            try
            {
                host.AddComponent<LedgeCardFaceRenderer>().Render(BakedHtml);
                var namebar = host.transform.Find("FaceCanvas/LgCard/Namebar");
                var image = namebar.GetComponent<Image>();
                Assert.IsNotNull(image.sprite, "Gradient should produce a sprite");
                Assert.AreEqual(64, image.sprite.texture.width);
            }
            finally { Object.DestroyImmediate(host); }
        }

        [Test]
        public void LedgeCardView_with_bakedHtml_attaches_face_renderer()
        {
            var host = new GameObject("CardUnderTest");
            try
            {
                var card = ScriptableObject.CreateInstance<LedgeCard>();
                card.displayName = "Wild Grove";
                card.primaryTone = Tone.Light;
                card.secondaryTone = Tone.Dark;
                card.bakedHtml = BakedHtml;

                var view = host.AddComponent<LedgeCardView>();
                view.Build(new LedgeCardId(42), card);

                Assert.IsNotNull(host.GetComponent<LedgeCardFaceRenderer>(),
                    "View should attach face renderer when bakedHtml is present");
                Assert.IsNull(host.GetComponentInChildren<TextMeshPro>(),
                    "Name label world-space TMP should be skipped when baked HTML renders");
                Assert.IsNotNull(host.transform.Find("FaceCanvas/LgCard"),
                    "Baked face canvas should be built");

                Object.DestroyImmediate(card);
            }
            finally { Object.DestroyImmediate(host); }
        }

        [Test]
        public void LedgeCardView_without_bakedHtml_keeps_m2a_name_label()
        {
            var host = new GameObject("CardUnderTest");
            try
            {
                var view = host.AddComponent<LedgeCardView>();
                view.Build(new LedgeCardId(1), null);

                Assert.IsNull(host.GetComponent<LedgeCardFaceRenderer>(),
                    "View should not attach face renderer when bakedHtml is null");
                Assert.IsNotNull(host.GetComponentInChildren<TextMeshPro>(),
                    "Name label world-space TMP should remain for M2a path");
            }
            finally { Object.DestroyImmediate(host); }
        }
    }
}
