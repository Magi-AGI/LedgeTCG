using System.IO;
using Magi.LedgeBoardGame.Models;
using Magi.LedgeTCG.Editor.WikiImport;
using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// CP-parsestate finish — DISPOSABLE COPY ONLY.
    ///
    /// Part 4: threshold child slots resolve under both schema generations
    /// (v4 `light_value` / `dark_value`, legacy `light` / `dark`), and the
    /// outcome mapping is not collapsed.
    /// Part 5: rendered-hash freshness, write suppression, terminating
    /// backfill, and ParseFailed surfacing as a failure rather than a zero.
    ///
    /// "Zero writes" is asserted as UpsertOutcome.Unchanged from
    /// WikiImporter.ApplyCardUpdate: the importer and the E2E harness call
    /// EditorUtility.SetDirty only on Updated, so Unchanged is never
    /// re-serialized. Nothing here creates or saves an asset.
    ///
    /// All inline HTML built below is a SYNTHETIC FIXTURE — hand-authored,
    /// not captured provider data — and every generated string carries that
    /// label as an HTML comment. The captured fixtures
    /// (KairosRendered_AbsentChildren.html, CardRawTemplate.txt) are only
    /// read here, never modified.
    public class WikiParseStateFinishTests
    {
        private const string FixtureDir = "Assets/Tests/EditMode/Fixtures";

        private static string LoadFixture(string file)
        {
            var path = Path.Combine(Directory.GetCurrentDirectory(), FixtureDir, file);
            Assert.IsTrue(File.Exists(path), $"fixture missing: {path}");
            return File.ReadAllText(path);
        }

        // ---------------- synthetic fixture builders ----------------

        // SYNTHETIC FIXTURE — hand-authored, not captured provider data
        private const string SyntheticLabel =
            "<!-- SYNTHETIC FIXTURE — hand-authored, not captured provider data -->";

        /// SYNTHETIC FIXTURE — hand-authored, not captured provider data.
        /// Shaped like Decko's authored `content-view` slot.
        private static string AuthoredSlot(string name, string value) =>
            $"<div class=\"card-slot content-view RIGHT-{name}\" " +
            $"data-card-name=\"Games+The Ledge+Ledge Card Game+Card+Synthetic+{name}\">{value}</div>";

        /// SYNTHETIC FIXTURE — hand-authored, not captured provider data.
        /// Shaped like the captured `unknown-view` placeholder (Kairos 15575).
        private static string PlaceholderSlot(string name) =>
            $"<div class=\"card-slot unknown-view RIGHT-{name}\" " +
            $"data-card-name=\"Games+The_Ledge+Ledge_Card_Game+Card+Synthetic+{name}\">" +
            $"<a rel=\"nofollow\" class=\"unknown-link slotter\" " +
            $"href=\"/Games+The_Ledge+Ledge_Card_Game+Card+Synthetic+{name}/new_in_modal\">" +
            $"<i class=\"notranslate material-icons\">add_box</i> Synthetic+{name}</a></div>";

        /// SYNTHETIC FIXTURE — hand-authored, not captured provider data.
        private static string SyntheticCard(string lightInner, string darkInner) =>
            SyntheticLabel +
            "<div class=\"lg-card\">" +
            "<div class=\"lg-card-namebar\"><span class=\"lg-card-name\">Synthetic</span></div>" +
            "<div class=\"lg-card-bottombar\">" +
            "<span class=\"lg-card-dark\">" + darkInner + "</span>" +
            "<span class=\"lg-card-colorinfo\">Wim</span>" +
            "<span class=\"lg-card-light\">" + lightInner + "</span>" +
            "</div></div>";

        private static WikiThresholdState StateOf(string html, out long light, out long dark)
        {
            WikiCardHtmlBaker.TryParsePrintedThresholds(html, out light, out dark, out var state);
            return state;
        }

        private static CardDetail Detail(string updatedAt, string raw) => new CardDetail
        {
            Name = "Games+The Ledge+Ledge Card Game+Card+Synthetic",
            UpdatedAt = updatedAt,
            Content = raw,
        };

        // ---------------- Part 4: schema aliases ----------------

        [Test]
        public void NewSchemaName_parses()
        {
            var state = StateOf(
                SyntheticCard(AuthoredSlot("light_value", "2K"), AuthoredSlot("dark_value", "3K")),
                out var l, out var d);
            Assert.AreEqual(WikiThresholdState.Parsed, state);
            Assert.AreEqual(2000, l);
            Assert.AreEqual(3000, d);
        }

        [Test]
        public void LegacyAlias_parses()
        {
            var state = StateOf(
                SyntheticCard(AuthoredSlot("light", "4K"), AuthoredSlot("dark", "5K")),
                out var l, out var d);
            Assert.AreEqual(WikiThresholdState.Parsed, state);
            Assert.AreEqual(4000, l);
            Assert.AreEqual(5000, d);
        }

        [Test]
        public void LegacyAlias_printedZero_isParsed()
        {
            var state = StateOf(
                SyntheticCard(AuthoredSlot("light", "0"), AuthoredSlot("dark", "0")),
                out var l, out var d);
            Assert.AreEqual(WikiThresholdState.Parsed, state, "a printed 0 under the alias is a value");
            Assert.AreEqual(0, l);
            Assert.AreEqual(0, d);
        }

        /// The point of checking both generations before concluding: a v4
        /// placeholder must not hide an authored legacy value.
        [Test]
        public void NewNamePlaceholder_doesNotHide_authoredLegacyAlias()
        {
            var state = StateOf(
                SyntheticCard(
                    PlaceholderSlot("light_value") + AuthoredSlot("light", "4K"),
                    PlaceholderSlot("dark_value") + AuthoredSlot("dark", "5K")),
                out var l, out var d);
            Assert.AreEqual(WikiThresholdState.Parsed, state);
            Assert.AreEqual(4000, l);
            Assert.AreEqual(5000, d);
        }

        [Test]
        public void BothNamesPlaceholder_isSourceAbsent()
        {
            var state = StateOf(
                SyntheticCard(
                    PlaceholderSlot("light_value") + PlaceholderSlot("light"),
                    PlaceholderSlot("dark_value") + PlaceholderSlot("dark")),
                out var l, out var d);
            Assert.AreEqual(WikiThresholdState.SourceAbsent, state);
            Assert.AreEqual(0, l);
            Assert.AreEqual(0, d);
        }

        [Test]
        public void PresentButGarbage_underNewName_isParseFailed()
        {
            var state = StateOf(
                SyntheticCard(AuthoredSlot("light_value", "abc"), AuthoredSlot("dark_value", "3K")),
                out _, out _);
            Assert.AreEqual(WikiThresholdState.ParseFailed, state);
        }

        [Test]
        public void PresentButGarbage_underLegacyAlias_isParseFailed()
        {
            var state = StateOf(
                SyntheticCard(AuthoredSlot("light", "2K"), AuthoredSlot("dark", "n/a")),
                out _, out _);
            Assert.AreEqual(WikiThresholdState.ParseFailed, state);
        }

        /// No threshold slot element under either name: an unreadable
        /// document, NOT a statement that the source is absent.
        [Test]
        public void NoSlotAtAll_isParseFailed_notSourceAbsent()
        {
            var state = StateOf(
                SyntheticLabel +
                "<div class=\"lg-card\"><div class=\"lg-card-name\">Synthetic</div></div>",
                out _, out _);
            Assert.AreEqual(WikiThresholdState.ParseFailed, state);
        }

        /// Placeholders are detected by Decko's structural classes, never by
        /// the visible glyph: an authored slot whose TEXT is "add_box" is a
        /// garbage value, not an absent child.
        [Test]
        public void GlyphText_withoutPlaceholderClasses_isNotSourceAbsent()
        {
            var state = StateOf(
                SyntheticCard(AuthoredSlot("light_value", "add_box"), AuthoredSlot("dark_value", "add_box")),
                out _, out _);
            Assert.AreEqual(WikiThresholdState.ParseFailed, state);
        }

        // ---------------- Part 5: regressions ----------------

        /// 1. A child-field edit leaves the parent raw payload AND the parent
        /// updated_at untouched — only the rendered payload moves. The raw
        /// gate cannot see it; RenderedPayloadChanged does.
        [Test]
        public void ChildFieldEdit_withUnchangedParentRawAndTimestamp_isDetected()
        {
            var raw = LoadFixture("CardRawTemplate.txt");
            var rawHash = WikiContentHash.Compute(raw);
            var before = WikiImporter.ParseRendered(
                SyntheticCard(AuthoredSlot("light_value", "2K"), AuthoredSlot("dark_value", "3K")));
            var after = WikiImporter.ParseRendered(
                SyntheticCard(AuthoredSlot("light_value", "4K"), AuthoredSlot("dark_value", "3K")));

            Assert.IsTrue(
                WikiImporter.ContentUnchanged(rawHash, "ts1", rawHash, "ts1"),
                "precondition: parent raw and updated_at are unchanged");
            Assert.IsTrue(
                WikiImporter.RenderedPayloadChanged(before.RenderedHash, after.RenderedHash),
                "the child edit must be visible in the rendered hash");

            var card = WikiImporter.BuildNewCard(Detail("ts1", raw), rawHash, before);
            try
            {
                int backfilled = 0;
                var outcome = WikiImporter.ApplyCardUpdate(
                    card, Detail("ts1", raw), rawHash, after, ref backfilled);
                Assert.AreEqual(WikiImporter.UpsertOutcome.Updated, outcome);
                Assert.AreEqual(4000, card.light);
                Assert.AreEqual(after.RenderedHash, card.renderedHash);
            }
            finally { Object.DestroyImmediate(card); }
        }

        /// 2. Same rendered payload, provider timestamp drifted: zero writes.
        // CONTRACT CORRECTION 2026-10-30 — before/after
        // BEFORE: asserted NeedsRenderedFetch == false (no rendered READ for a populated card).
        //         Was: UnchangedRenderedPayload_withUpdatedAtDrift_zeroWrites.
        // AFTER:  asserts the rendered READ happens AND the write is suppressed (Unchanged);
        //         the existing zero-write assertions below are kept unchanged.
        // WHY:    the provider exposes no dependency revision and the parent raw payload is a
        //         byte-identical template, so a parent-keyed gate cannot see a child edit —
        //         measured REFUTED in scenarios s3/s4/s5 (renderedFetches=0) while these tests were
        //         green. The cost guarantee is "unchanged ⇒ no WRITE", never "no READ".
        // NOT WEAKENED: the write-suppression assertion is strictly stronger than the gate
        //         assertion it replaces; zero-write and freshness coverage both increase.
        [Test]
        public void UnchangedRenderedPayload_withUpdatedAtDrift_still_reads_rendered_but_writes_nothing()
        {
            var raw = LoadFixture("CardRawTemplate.txt");
            var rawHash = WikiContentHash.Compute(raw);
            var rendered = SyntheticCard(AuthoredSlot("light_value", "2K"), AuthoredSlot("dark_value", "3K"));

            var card = WikiImporter.BuildNewCard(
                Detail("2026-04-04T00:18:31Z", raw), rawHash, WikiImporter.ParseRendered(rendered));
            try
            {
                var drifted = Detail("2026-10-29T12:00:00Z", raw);
                int backfilled = 0;

                Assert.IsTrue(
                    WikiImporter.NeedsRenderedFetch(card, drifted.UpdatedAt, rawHash),
                    "the rendered READ happens every import; only the WRITE is suppressed");
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Unchanged,
                    WikiImporter.ApplyCardUpdate(card, drifted, rawHash, null, ref backfilled),
                    "no rendered read + drift: zero writes");

                // Even if the payload IS re-read, identical bytes write nothing.
                var reread = WikiImporter.ParseRendered(rendered);
                Assert.IsFalse(WikiImporter.RenderedPayloadChanged(card.renderedHash, reread.RenderedHash));
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Unchanged,
                    WikiImporter.ApplyCardUpdate(card, drifted, rawHash, reread, ref backfilled),
                    "identical rendered payload + drift: zero writes");
                Assert.AreEqual(0, backfilled);
            }
            finally { Object.DestroyImmediate(card); }
        }

        /// 3. Legacy asset (Unknown, 0/0): pass 1 backfills, pass 2 is a
        /// no-op with zero writes — the backfill terminates. Uses the
        /// CAPTURED Kairos payload (absent children), read-only.
        // CONTRACT CORRECTION 2026-10-30 — before/after
        // BEFORE: asserted NeedsRenderedFetch == false on pass 2 (no rendered READ once the
        //         state was recorded). Was: LegacyUnknownZeroZero_backfillsOnce_thenNoOp.
        // AFTER:  asserts pass 2 still READS rendered AND the write is suppressed (Unchanged);
        //         the existing zero-write assertions are kept unchanged.
        // WHY:    the provider exposes no dependency revision and the parent raw payload is a
        //         byte-identical template, so a parent-keyed gate cannot see a child edit —
        //         measured REFUTED in scenarios s3/s4/s5 (renderedFetches=0) while these tests were
        //         green. The cost guarantee is "unchanged ⇒ no WRITE", never "no READ".
        // NOT WEAKENED: the write-suppression assertion is strictly stronger than the gate
        //         assertion it replaces; zero-write and freshness coverage both increase.
        [Test]
        public void LegacyUnknownZeroZero_backfillsOnce_then_still_reads_rendered_but_writes_nothing()
        {
            var raw = LoadFixture("CardRawTemplate.txt");
            var rawHash = WikiContentHash.Compute(raw);
            var kairos = LoadFixture("KairosRendered_AbsentChildren.html");
            var detail = Detail("2026-04-04T00:18:31Z", raw);

            var legacy = ScriptableObject.CreateInstance<LedgeCard>();
            try
            {
                legacy.wikiHash = detail.UpdatedAt;
                legacy.contentHash = rawHash;
                legacy.bakedHtml = "<div class=\"lg-card\">legacy bake</div>";
                legacy.light = 0;
                legacy.dark = 0;
                legacy.thresholdState = WikiThresholdState.Unknown;
                legacy.colors.Clear();
                legacy.colors.Add(LedgeColor.Wim);
                int backfilled = 0;

                // Pass 1: the one ambiguous shape fetches, and the answer is recorded.
                Assert.IsTrue(WikiImporter.NeedsRenderedFetch(legacy, detail.UpdatedAt, rawHash));
                var pass1 = WikiImporter.ParseRendered(kairos);
                Assert.AreEqual(WikiThresholdState.SourceAbsent, pass1.State);
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Updated,
                    WikiImporter.ApplyCardUpdate(legacy, detail, rawHash, pass1, ref backfilled));
                Assert.AreEqual(WikiThresholdState.SourceAbsent, legacy.thresholdState);
                Assert.AreEqual(pass1.RenderedHash, legacy.renderedHash);

                // Pass 2: still READ, nothing written.
                Assert.IsTrue(
                    WikiImporter.NeedsRenderedFetch(legacy, detail.UpdatedAt, rawHash),
                    "the rendered READ happens every import; only the WRITE is suppressed");
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Unchanged,
                    WikiImporter.ApplyCardUpdate(legacy, detail, rawHash, null, ref backfilled));

                // ...and a forced re-read of the same payload is still a no-op.
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Unchanged,
                    WikiImporter.ApplyCardUpdate(
                        legacy, detail, rawHash, WikiImporter.ParseRendered(kairos), ref backfilled));
            }
            finally { Object.DestroyImmediate(legacy); }
        }

        /// 4. ParseFailed surfaces as a failure — recorded as such, with the
        /// previous numbers left intact — and never becomes a zero. Both the
        /// importer and the harness count a failure on exactly
        /// `RenderedParse.State == ParseFailed`, which is asserted here.
        [Test]
        public void ParseFailed_surfacesAsFailure_notZero()
        {
            var raw = LoadFixture("CardRawTemplate.txt");
            var rawHash = WikiContentHash.Compute(raw);
            var detail = Detail("ts1", raw);
            var good = WikiImporter.ParseRendered(
                SyntheticCard(AuthoredSlot("light_value", "2K"), AuthoredSlot("dark_value", "3K")));
            var garbage = WikiImporter.ParseRendered(
                SyntheticCard(AuthoredSlot("light_value", "??"), AuthoredSlot("dark_value", "not-a-number")));

            Assert.AreEqual(WikiThresholdState.ParseFailed, garbage.State, "counted as a failure");
            Assert.IsNull(garbage.Light, "a failed parse yields no number, not 0");
            Assert.IsNull(garbage.Dark, "a failed parse yields no number, not 0");

            var card = WikiImporter.BuildNewCard(detail, rawHash, good);
            try
            {
                int backfilled = 0;
                WikiImporter.ApplyCardUpdate(card, detail, rawHash, garbage, ref backfilled);
                Assert.AreEqual(WikiThresholdState.ParseFailed, card.thresholdState);
                Assert.AreEqual(2000, card.light, "existing light must not be zeroed by a failed parse");
                Assert.AreEqual(3000, card.dark, "existing dark must not be zeroed by a failed parse");
            }
            finally { Object.DestroyImmediate(card); }
        }
    }
}
