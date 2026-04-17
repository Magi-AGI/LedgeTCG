using Magi.LedgeTCG.Editor.WikiImport;
using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// Exercises the narrow decision "does this card need its rendered HTML
    /// re-fetched this import cycle" — the gate the importer uses to decide
    /// whether to re-bake and re-parse thresholds. Bug we're guarding:
    /// pre-M4.4c assets had no light/dark written, and before this fix the
    /// gate only fired on hash-change or missing-bake, leaving those assets
    /// inert against real content forever.
    public class WikiImporterGateTests
    {
        private static LedgeCard MakeExisting(
            string wikiHash, string bakedHtml, long light, long dark)
        {
            var c = ScriptableObject.CreateInstance<LedgeCard>();
            c.wikiHash = wikiHash;
            c.bakedHtml = bakedHtml;
            c.light = light;
            c.dark = dark;
            return c;
        }

        [Test]
        public void Null_existing_card_fetches()
        {
            Assert.IsTrue(WikiImporter.NeedsRenderedFetch(null, "hash1"));
        }

        [Test]
        public void Hash_change_fetches()
        {
            var c = MakeExisting("old", "<div class=lg-card></div>", 2000, 2000);
            Assert.IsTrue(WikiImporter.NeedsRenderedFetch(c, "new"));
            Object.DestroyImmediate(c);
        }

        [Test]
        public void Missing_bakedHtml_fetches()
        {
            var c = MakeExisting("hash1", null, 2000, 2000);
            Assert.IsTrue(WikiImporter.NeedsRenderedFetch(c, "hash1"));
            Object.DestroyImmediate(c);
        }

        [Test]
        public void Legacy_zero_thresholds_fetches_even_when_hash_and_bake_match()
        {
            // The regression-guard for M4.4c: a card imported before the
            // threshold-write landed has bakedHtml + matching hash but
            // light=0/dark=0. Must re-fetch so parsed values backfill.
            var c = MakeExisting("hash1", "<div class=lg-card></div>", 0, 0);
            Assert.IsTrue(WikiImporter.NeedsRenderedFetch(c, "hash1"));
            Object.DestroyImmediate(c);
        }

        [Test]
        public void Fully_populated_card_with_matching_hash_skips_fetch()
        {
            var c = MakeExisting("hash1", "<div class=lg-card></div>", 2000, 2000);
            Assert.IsFalse(WikiImporter.NeedsRenderedFetch(c, "hash1"));
            Object.DestroyImmediate(c);
        }

        [Test]
        public void Only_light_populated_also_skips_fetch()
        {
            // A card whose printed dark is 0 but light is non-zero is a
            // valid populated state — the gate must not re-fetch.
            var c = MakeExisting("hash1", "<div class=lg-card></div>", 2000, 0);
            Assert.IsFalse(WikiImporter.NeedsRenderedFetch(c, "hash1"));
            Object.DestroyImmediate(c);
        }
    }
}
