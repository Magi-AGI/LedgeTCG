using Magi.LedgeBoardGame.Models;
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
    ///
    /// CP018 added a second backfill of exactly the same shape, for wheel
    /// colours. So "fully populated" now means matching hash + baked HTML +
    /// thresholds + at least one parsed shared wheel colour. A fixture
    /// missing any one of those is a backfill candidate, not a populated
    /// card — which is why the skip-fetch tests below seed a colour
    /// explicitly rather than relying on the default empty list.
    ///
    /// CP-contenthash: change detection is driven by a content hash of the
    /// raw payload, not the provider's updated_at timestamp. Fixtures with
    /// a null contentHash are legacy assets and must keep the old
    /// timestamp rule exactly.
    ///
    /// CONTRACT CORRECTION 2026-10-30: the gate is now unconditional (every
    /// card is rendered-READ every import). The tests that asserted "no READ
    /// for a populated card" are re-specified below, each with its own
    /// before/after header, to assert the READ happens AND the WRITE is
    /// suppressed.
    public class WikiImporterGateTests
    {
        private static LedgeCard MakeExisting(
            string wikiHash, string contentHash, string bakedHtml, long light, long dark,
            params LedgeColor[] colors)
        {
            var c = ScriptableObject.CreateInstance<LedgeCard>();
            c.wikiHash = wikiHash;
            c.contentHash = contentHash;
            c.bakedHtml = bakedHtml;
            c.light = light;
            c.dark = dark;
            c.colors.Clear();
            if (colors != null) c.colors.AddRange(colors);
            return c;
        }

        private static string H(string body) => WikiContentHash.Compute(body);

        // ---- helpers for the re-specified tests ----

        private const string CardName = "Games+The Ledge+Ledge Card Game+Card+Gate";

        /// SYNTHETIC FIXTURE — hand-authored, not captured provider data.
        /// WildGrove-shaped (unnamed .card-slot values) with a Dau colour, so a
        /// card imported from it is fully populated in the CP018 sense.
        private static string Rendered(string light, string dark) =>
            "<!-- SYNTHETIC FIXTURE — hand-authored, not captured provider data -->" +
            "<div class=\"lg-card\"><div class=\"lg-card-bottombar\">" +
            "<span class=\"lg-card-dark\"><div class=\"card-slot\">" + dark + "</div></span>" +
            "<span class=\"lg-card-colorinfo\">Dau</span>" +
            "<span class=\"lg-card-light\"><div class=\"card-slot\">" + light + "</div></span>" +
            "</div></div>";

        private static CardDetail Detail(string updatedAt) =>
            new CardDetail { Name = CardName, UpdatedAt = updatedAt, Content = "body" };

        /// The asset exactly as a previous import of `rendered` left it, so a
        /// re-read of the same payload has something real to be compared to.
        private static LedgeCard Imported(string rendered, string wikiHash, string contentHash) =>
            WikiImporter.BuildNewCard(Detail(wikiHash), contentHash, WikiImporter.ParseRendered(rendered));

        [Test]
        public void Null_existing_card_fetches()
        {
            Assert.IsTrue(WikiImporter.NeedsRenderedFetch(null, "hash1", H("body")));
        }

        [Test]
        public void Hash_change_fetches()
        {
            var c = MakeExisting("old", null, "<div class=lg-card></div>", 2000, 2000);
            Assert.IsTrue(WikiImporter.NeedsRenderedFetch(c, "new", H("body")));
            Object.DestroyImmediate(c);
        }

        [Test]
        public void Missing_bakedHtml_fetches()
        {
            var c = MakeExisting("hash1", null, null, 2000, 2000);
            Assert.IsTrue(WikiImporter.NeedsRenderedFetch(c, "hash1", H("body")));
            Object.DestroyImmediate(c);
        }

        [Test]
        public void Legacy_zero_thresholds_fetches_even_when_hash_and_bake_match()
        {
            // The regression-guard for M4.4c: a card imported before the
            // threshold-write landed has bakedHtml + matching hash but
            // light=0/dark=0. Must re-fetch so parsed values backfill.
            var c = MakeExisting("hash1", null, "<div class=lg-card></div>", 0, 0);
            Assert.IsTrue(WikiImporter.NeedsRenderedFetch(c, "hash1", H("body")));
            Object.DestroyImmediate(c);
        }

        // CONTRACT CORRECTION 2026-10-30 — before/after
        // BEFORE: asserted NeedsRenderedFetch == false (no rendered READ for a populated card).
        //         Was: Fully_populated_card_with_matching_hash_skips_fetch.
        // AFTER:  asserts the rendered READ happens AND the write is suppressed (Unchanged).
        //         This legacy-shaped asset (no contentHash stored) takes the pre-existing
        //         one-time contentHash backfill on its first re-read; from then on the
        //         re-read writes nothing.
        // WHY:    the provider exposes no dependency revision and the parent raw payload is a
        //         byte-identical template, so a parent-keyed gate cannot see a child edit —
        //         measured REFUTED in scenarios s3/s4/s5 (renderedFetches=0) while these tests were
        //         green. The cost guarantee is "unchanged ⇒ no WRITE", never "no READ".
        // NOT WEAKENED: the write-suppression assertion is strictly stronger than the gate
        //         assertion it replaces; zero-write and freshness coverage both increase.
        [Test]
        public void Fully_populated_card_with_matching_hash_still_reads_rendered_but_writes_nothing_after_hash_backfill()
        {
            var html = Rendered("2K", "2K");
            var c = Imported(html, "hash1", null);
            try
            {
                Assert.AreEqual(WikiThresholdState.Parsed, c.thresholdState, "precondition: populated");
                int backfilled = 0;

                Assert.IsTrue(WikiImporter.NeedsRenderedFetch(c, "hash1", H("body")),
                    "the rendered READ must happen for a populated card");
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Updated,
                    WikiImporter.ApplyCardUpdate(
                        c, Detail("hash1"), H("body"), WikiImporter.ParseRendered(html), ref backfilled),
                    "first re-read records the one-time contentHash backfill");
                Assert.AreEqual(1, backfilled);

                Assert.IsTrue(WikiImporter.NeedsRenderedFetch(c, "hash1", H("body")));
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Unchanged,
                    WikiImporter.ApplyCardUpdate(
                        c, Detail("hash1"), H("body"), WikiImporter.ParseRendered(html), ref backfilled),
                    "an unchanged re-read must write nothing");
                Assert.AreEqual(1, backfilled, "the backfill must not repeat");
            }
            finally { Object.DestroyImmediate(c); }
        }

        // CONTRACT CORRECTION 2026-10-30 — before/after
        // BEFORE: asserted NeedsRenderedFetch == false (no rendered READ for a populated card).
        //         Was: Only_light_populated_also_skips_fetch.
        // AFTER:  asserts the rendered READ happens AND the write is suppressed (Unchanged)
        //         for a light-only (dark printed 0) card, after the same one-time contentHash
        //         backfill as above (legacy-shaped asset).
        // WHY:    the provider exposes no dependency revision and the parent raw payload is a
        //         byte-identical template, so a parent-keyed gate cannot see a child edit —
        //         measured REFUTED in scenarios s3/s4/s5 (renderedFetches=0) while these tests were
        //         green. The cost guarantee is "unchanged ⇒ no WRITE", never "no READ".
        // NOT WEAKENED: the write-suppression assertion is strictly stronger than the gate
        //         assertion it replaces; zero-write and freshness coverage both increase.
        [Test]
        public void Only_light_populated_still_reads_rendered_but_writes_nothing_after_hash_backfill()
        {
            // A card whose printed dark is 0 but light is non-zero is a
            // valid populated state. Needs a colour too, or it is a CP018
            // backfill candidate rather than a populated card.
            var html = Rendered("2K", "0");
            var c = Imported(html, "hash1", null);
            try
            {
                Assert.AreEqual(2000, c.light);
                Assert.AreEqual(0, c.dark);
                Assert.AreEqual(WikiThresholdState.Parsed, c.thresholdState);
                int backfilled = 0;

                Assert.IsTrue(WikiImporter.NeedsRenderedFetch(c, "hash1", H("body")));
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Updated,
                    WikiImporter.ApplyCardUpdate(
                        c, Detail("hash1"), H("body"), WikiImporter.ParseRendered(html), ref backfilled),
                    "first re-read records the one-time contentHash backfill");

                Assert.IsTrue(WikiImporter.NeedsRenderedFetch(c, "hash1", H("body")));
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Unchanged,
                    WikiImporter.ApplyCardUpdate(
                        c, Detail("hash1"), H("body"), WikiImporter.ParseRendered(html), ref backfilled),
                    "an unchanged re-read must write nothing");
                Assert.AreEqual(2000, c.light);
                Assert.AreEqual(0, c.dark);
            }
            finally { Object.DestroyImmediate(c); }
        }

        // ---- CP-contenthash: payload, not timestamp, decides ----

        [Test]
        public void Payload_change_with_unchanged_timestamp_fetches()
        {
            // Same-second re-save / restore / non-bumping provider: the
            // timestamp did not advance but the body did.
            var c = MakeExisting(
                "ts1", H("old body"), "<div class=lg-card></div>", 2000, 2000, LedgeColor.Dau);
            Assert.IsTrue(WikiImporter.NeedsRenderedFetch(c, "ts1", H("new body")));
            Object.DestroyImmediate(c);
        }

        // CONTRACT CORRECTION 2026-10-30 — before/after
        // BEFORE: asserted NeedsRenderedFetch == false (no rendered READ for a populated card).
        //         Was: Unchanged_payload_with_timestamp_drift_skips_fetch.
        // AFTER:  asserts the rendered READ happens AND the write is suppressed (Unchanged),
        //         and that the drifted updated_at is not written either.
        // WHY:    the provider exposes no dependency revision and the parent raw payload is a
        //         byte-identical template, so a parent-keyed gate cannot see a child edit —
        //         measured REFUTED in scenarios s3/s4/s5 (renderedFetches=0) while these tests were
        //         green. The cost guarantee is "unchanged ⇒ no WRITE", never "no READ".
        // NOT WEAKENED: the write-suppression assertion is strictly stronger than the gate
        //         assertion it replaces; zero-write and freshness coverage both increase.
        [Test]
        public void Unchanged_payload_with_timestamp_drift_still_reads_rendered_but_writes_nothing()
        {
            var html = Rendered("2K", "2K");
            var c = Imported(html, "ts1", H("body"));
            try
            {
                int backfilled = 0;
                Assert.IsTrue(WikiImporter.NeedsRenderedFetch(c, "ts2", H("body")),
                    "the rendered READ must happen");
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Unchanged,
                    WikiImporter.ApplyCardUpdate(
                        c, Detail("ts2"), H("body"), WikiImporter.ParseRendered(html), ref backfilled),
                    "updated_at drift with an identical payload must write nothing");
                Assert.AreEqual("ts1", c.wikiHash, "timestamp drift alone must not be written");
                Assert.AreEqual(0, backfilled);
            }
            finally { Object.DestroyImmediate(c); }
        }

        [Test]
        public void Legacy_asset_without_contentHash_uses_timestamp_rule()
        {
            var c = MakeExisting(
                "ts1", "", "<div class=lg-card></div>", 2000, 2000, LedgeColor.Dau);
            Assert.IsTrue(WikiImporter.NeedsRenderedFetch(c, "ts2", H("body")));
            Object.DestroyImmediate(c);
        }

        // CONTRACT CORRECTION 2026-10-30 — before/after
        // BEFORE: asserted NeedsRenderedFetch == false (no rendered READ for a populated card).
        //         Was: Legacy_fully_populated_asset_with_matching_timestamp_skips_fetch.
        // AFTER:  asserts the rendered READ happens AND the write is suppressed (Unchanged)
        //         once the one-time contentHash backfill has been recorded — the
        //         no-mass-reimport guarantee is now "one backfill write, then zero writes".
        // WHY:    the provider exposes no dependency revision and the parent raw payload is a
        //         byte-identical template, so a parent-keyed gate cannot see a child edit —
        //         measured REFUTED in scenarios s3/s4/s5 (renderedFetches=0) while these tests were
        //         green. The cost guarantee is "unchanged ⇒ no WRITE", never "no READ".
        // NOT WEAKENED: the write-suppression assertion is strictly stronger than the gate
        //         assertion it replaces; zero-write and freshness coverage both increase.
        [Test]
        public void Legacy_fully_populated_asset_with_matching_timestamp_still_reads_rendered_but_writes_nothing_after_hash_backfill()
        {
            var html = Rendered("2K", "2K");
            var c = Imported(html, "ts1", "");
            try
            {
                int backfilled = 0;
                Assert.IsTrue(WikiImporter.NeedsRenderedFetch(c, "ts1", H("body")));
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Updated,
                    WikiImporter.ApplyCardUpdate(
                        c, Detail("ts1"), H("body"), WikiImporter.ParseRendered(html), ref backfilled),
                    "first re-read records the one-time contentHash backfill");
                Assert.AreEqual(1, backfilled);
                Assert.AreEqual(H("body"), c.contentHash);

                Assert.IsTrue(WikiImporter.NeedsRenderedFetch(c, "ts1", H("body")));
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Unchanged,
                    WikiImporter.ApplyCardUpdate(
                        c, Detail("ts1"), H("body"), WikiImporter.ParseRendered(html), ref backfilled),
                    "after the backfill an unchanged re-read must write nothing");
                Assert.AreEqual(1, backfilled, "the backfill must not repeat");
            }
            finally { Object.DestroyImmediate(c); }
        }

        // ---- ContentUnchanged: the upsert-side decision seam ----

        [Test]
        public void ContentUnchanged_hashed_same_is_true()
        {
            Assert.IsTrue(WikiImporter.ContentUnchanged(H("a"), "ts1", H("a"), "ts1"));
        }

        [Test]
        public void ContentUnchanged_hashed_different_is_false()
        {
            Assert.IsFalse(WikiImporter.ContentUnchanged(H("a"), "ts1", H("b"), "ts1"));
        }

        [Test]
        public void ContentUnchanged_hashed_same_with_drifted_timestamp_is_true()
        {
            Assert.IsTrue(WikiImporter.ContentUnchanged(H("a"), "ts1", H("a"), "ts2"));
        }

        [Test]
        public void ContentUnchanged_legacy_same_timestamp_is_true()
        {
            Assert.IsTrue(WikiImporter.ContentUnchanged(null, "ts1", H("a"), "ts1"));
            Assert.IsTrue(WikiImporter.ContentUnchanged("", "ts1", H("a"), "ts1"));
        }

        [Test]
        public void ContentUnchanged_legacy_timestamp_drift_is_false()
        {
            Assert.IsFalse(WikiImporter.ContentUnchanged(null, "ts1", H("a"), "ts2"));
            Assert.IsFalse(WikiImporter.ContentUnchanged("", "ts1", H("a"), "ts2"));
        }
    }
}
