using System.IO;
using Magi.LedgeTCG.Editor.WikiImport;
using Magi.LedgeTCG.UI;
using NUnit.Framework;
using TMPro;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// Integration test across the importer→renderer seam. Loads the
    /// WildGrove rendered fixture, pipes it through WikiCardHtmlBaker, and
    /// materializes the result with LedgeCardFaceRenderer. Guards against
    /// drift between what the baker emits and what the runtime renderer
    /// accepts — a handcrafted inline fragment cannot.
    public class LedgeCardFaceRendererIntegrationTests
    {
        private const string FixturePath =
            "Assets/Tests/EditMode/Fixtures/WildGroveRendered.html";

        private static string LoadAndBakeFixture()
        {
            var full = Path.Combine(Application.dataPath, "..", FixturePath);
            var raw = File.ReadAllText(full);
            return WikiCardHtmlBaker.BakeCardHtml(raw);
        }

        [Test]
        public void WildGrove_baked_output_renders_without_throwing()
        {
            var host = new GameObject("Host");
            try
            {
                var baked = LoadAndBakeFixture();
                var renderer = host.AddComponent<LedgeCardFaceRenderer>();
                Assert.DoesNotThrow(() => renderer.Render(baked));
                Assert.IsNotNull(renderer.CardRoot);
            }
            finally { Object.DestroyImmediate(host); }
        }

        [Test]
        public void WildGrove_baked_output_builds_all_expected_slots()
        {
            var host = new GameObject("Host");
            try
            {
                host.AddComponent<LedgeCardFaceRenderer>().Render(LoadAndBakeFixture());
                var root = host.transform.Find("FaceCanvas/LgCard");
                Assert.IsNotNull(root, "LgCard root should exist");
                Assert.IsNotNull(root.Find("Namebar"));
                Assert.IsNotNull(root.Find("Artbox"));
                Assert.IsNotNull(root.Find("Overlay"));
                Assert.IsNotNull(root.Find("Textbox"));
                Assert.IsNotNull(root.Find("Bottombar"));
                Assert.IsNotNull(root.Find("Credits"));
            }
            finally { Object.DestroyImmediate(host); }
        }

        [Test]
        public void WildGrove_baked_name_and_rules_populated()
        {
            var host = new GameObject("Host");
            try
            {
                host.AddComponent<LedgeCardFaceRenderer>().Render(LoadAndBakeFixture());
                var name = host.transform.Find("FaceCanvas/LgCard/Namebar/Name")
                    .GetComponent<TextMeshProUGUI>();
                Assert.AreEqual("Wild Grove", name.text);

                var rules = host.transform.Find("FaceCanvas/LgCard/Textbox/Rules")
                    .GetComponent<TextMeshProUGUI>();
                StringAssert.Contains("<b>Wild</b>", rules.text);
                StringAssert.Contains("1K light or 1K dark to Wild Grove", rules.text);
                Assert.IsFalse(rules.text.Contains("%ec%"),
                    "Variable placeholders should have been substituted before render");
            }
            finally { Object.DestroyImmediate(host); }
        }

        [Test]
        public void WildGrove_baked_artbox_uses_supplied_sprite()
        {
            var host = new GameObject("Host");
            var tex = new Texture2D(4, 4);
            var sprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
            try
            {
                host.AddComponent<LedgeCardFaceRenderer>()
                    .Render(LoadAndBakeFixture(), sprite);
                var artbox = host.transform.Find("FaceCanvas/LgCard/Artbox")
                    .GetComponent<UnityEngine.UI.Image>();
                Assert.AreSame(sprite, artbox.sprite, "Supplied art should fill artbox");
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(sprite);
                Object.DestroyImmediate(tex);
            }
        }
    }
}
