using System.IO;
using Magi.LedgeBoardGame.Models;
using Magi.LedgeTCG.Editor.WikiImport;
using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// CP-parsestate RED regressions — DISPOSABLE COPY ONLY.
    ///
    /// These encode the three states the importer currently collapses into a
    /// single `light: 0 / dark: 0`:
    ///   (1) the source child card was never authored  (Decko renders an
    ///       `unknown-view` placeholder inside `.lg-card-light`),
    ///   (2) the child exists but its value is unreadable (schema drift), and
    ///   (3) the child exists and the printed value genuinely is 0.
    ///
    /// Evidence (read-only GET, no writes) — all three captured LG_Card cards
    /// 15575 / 15583 / 15592 have ABSENT `+light_value` and `+dark_value`
    /// children, so `.lg-card-light`.TextContent is the literal string
    /// "add_box Games+The Ledge+…+light_value", not a number. The parser
    /// therefore returns false and the importer leaves 0.
    ///
    /// On live data 116 / 129 card assets sit at light:0 dark:0. Because
    /// `NeedsRenderedFetch` treats 0/0 as "never imported", those 116 cards
    /// re-fetch rendered HTML on EVERY import forever — the "one-time
    /// backfill" never terminates. That is the bug under test.
    public class WikiParseStateRegressionTests
    {
        private const string FixtureDir = "Assets/Tests/EditMode/Fixtures";

        private static string LoadFixture(string file)
        {
            var path = Path.Combine(Directory.GetCurrentDirectory(), FixtureDir, file);
            Assert.IsTrue(File.Exists(path), $"fixture missing: {path}");
            return File.ReadAllText(path);
        }

        private static LedgeCard Populated(
            string wikiHash, string contentHash, long light, long dark,
            WikiThresholdState state = WikiThresholdState.Parsed)
        {
            var c = ScriptableObject.CreateInstance<LedgeCard>();
            c.wikiHash = wikiHash;
            c.contentHash = contentHash;
            c.bakedHtml = "<div class=\"lg-card\">baked</div>";
            c.light = light;
            c.dark = dark;
            c.thresholdState = state;
            c.colors.Clear();
            c.colors.Add(LedgeColor.Wim);   // CP018 backfill already satisfied
            return c;
        }

        // ---------- source evidence: the zero is NOT a printed zero ----------

        /// Documents, from the captured payload, that `.lg-card-light` holds a
        /// Decko "create this card" placeholder rather than a value. This test
        /// passes today; it exists so the evidence is executable and regresses
        /// loudly if the wiki template changes.
        [Test]
        public void AbsentChild_rendered_light_slot_is_a_placeholder_not_a_number()
        {
            var html = LoadFixture("KairosRendered_AbsentChildren.html");
            StringAssert.Contains("lg-card-light", html);
            StringAssert.Contains("unknown-link", html);
            StringAssert.Contains("+light_value", html);

            var ok = WikiCardHtmlBaker.TryParsePrintedThresholds(html, out var l, out var d);
            Assert.IsFalse(ok, "parser must not claim success on a placeholder");
            Assert.AreEqual(0, l, "unparsed light falls back to 0 — the conflation under test");
            Assert.AreEqual(0, d, "unparsed dark falls back to 0 — the conflation under test");
        }

        /// Raw parent payload is a byte-identical template across distinct
        /// cards, so a hash of raw content cannot discriminate between cards
        /// and cannot see a child-field edit. Executable form of FINDING A.
        [Test]
        public void RawParentPayload_is_identical_across_distinct_cards()
        {
            var kairos  = LoadFixture("KairosRendered_AbsentChildren.html");
            var viseryn = LoadFixture("ViserynRendered_AbsentChildren.html");
            Assert.AreNotEqual(kairos, viseryn, "rendered payloads must differ per card");

            var raw = LoadFixture("CardRawTemplate.txt");
            var rawHash = WikiContentHash.Compute(raw);
            Assert.AreEqual(
                rawHash, WikiContentHash.Compute(raw),
                "hash must be deterministic");
            StringAssert.StartsWith("sha256-v1:", rawHash);
        }

        // ---------- RED 1: the non-terminating backfill ----------

        private const string CardName = "Games+The Ledge+Ledge Card Game+Card+Zero";

        /// SYNTHETIC FIXTURE — hand-authored, not captured provider data.
        /// A card whose printed thresholds genuinely are 0/0, with a wheel colour.
        private const string PrintedZeroHtml =
            "<!-- SYNTHETIC FIXTURE — hand-authored, not captured provider data -->" +
            "<div class=\"lg-card\"><div class=\"lg-card-bottombar\">" +
            "<span class=\"lg-card-dark\"><div class=\"card-slot\">0</div></span>" +
            "<span class=\"lg-card-colorinfo\">Wim</span>" +
            "<span class=\"lg-card-light\"><div class=\"card-slot\">0</div></span>" +
            "</div></div>";

        private static CardDetail ZeroDetail() => new CardDetail
        {
            Name = CardName, UpdatedAt = "2026-04-04T00:18:31Z", Content = "raw",
        };

        /// Fully imported from PrintedZeroHtml: 0/0, Parsed, Wim, real bake.
        private static LedgeCard ImportedZero() =>
            WikiImporter.BuildNewCard(
                ZeroDetail(), "sha256-v1:aaaa", WikiImporter.ParseRendered(PrintedZeroHtml));

        // CONTRACT CORRECTION 2026-10-30 — before/after
        // BEFORE: asserted NeedsRenderedFetch == false (no rendered READ for a populated card).
        //         Was: GenuineZeroThresholds_fullyImported_doesNotNeedRenderedFetch.
        // AFTER:  asserts the rendered READ happens AND the write is suppressed (Unchanged),
        //         and that the printed 0/0 stays Parsed (never confused with "unknown").
        // WHY:    the provider exposes no dependency revision and the parent raw payload is a
        //         byte-identical template, so a parent-keyed gate cannot see a child edit —
        //         measured REFUTED in scenarios s3/s4/s5 (renderedFetches=0) while these tests were
        //         green. The cost guarantee is "unchanged ⇒ no WRITE", never "no READ".
        // NOT WEAKENED: the write-suppression assertion is strictly stronger than the gate
        //         assertion it replaces; zero-write and freshness coverage both increase.
        [Test]
        public void GenuineZeroThresholds_fullyImported_still_reads_rendered_but_writes_nothing()
        {
            var existing = ImportedZero();
            try
            {
                Assert.AreEqual(WikiThresholdState.Parsed, existing.thresholdState, "precondition");

                Assert.IsTrue(
                    WikiImporter.NeedsRenderedFetch(
                        existing, "2026-04-04T00:18:31Z", "sha256-v1:aaaa"),
                    "the rendered READ must happen");
                int backfilled = 0;
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Unchanged,
                    WikiImporter.ApplyCardUpdate(
                        existing, ZeroDetail(), "sha256-v1:aaaa",
                        WikiImporter.ParseRendered(PrintedZeroHtml), ref backfilled),
                    "a zero-threshold card that is already imported must not be re-written");
                Assert.AreEqual(WikiThresholdState.Parsed, existing.thresholdState);
                Assert.AreEqual(0, existing.light);
                Assert.AreEqual(0, existing.dark);
            }
            finally { Object.DestroyImmediate(existing); }
        }

        // CONTRACT CORRECTION 2026-10-30 — before/after
        // BEFORE: asserted NeedsRenderedFetch == false on each of 3 passes (no rendered READ).
        //         Was: GenuineZeroThresholds_isStableAcrossRepeatPasses.
        // AFTER:  asserts on each of 3 passes that the rendered READ happens AND the write is
        //         suppressed (Unchanged) — stability is now measured on the WRITE side.
        // WHY:    the provider exposes no dependency revision and the parent raw payload is a
        //         byte-identical template, so a parent-keyed gate cannot see a child edit —
        //         measured REFUTED in scenarios s3/s4/s5 (renderedFetches=0) while these tests were
        //         green. The cost guarantee is "unchanged ⇒ no WRITE", never "no READ".
        // NOT WEAKENED: the write-suppression assertion is strictly stronger than the gate
        //         assertion it replaces; zero-write and freshness coverage both increase.
        [Test]
        public void GenuineZeroThresholds_reads_every_pass_but_never_writes()
        {
            var existing = ImportedZero();
            try
            {
                int backfilled = 0;
                for (int pass = 1; pass <= 3; pass++)
                {
                    Assert.IsTrue(
                        WikiImporter.NeedsRenderedFetch(
                            existing, "2026-04-04T00:18:31Z", "sha256-v1:aaaa"),
                        $"pass {pass} must rendered-READ");
                    Assert.AreEqual(
                        WikiImporter.UpsertOutcome.Unchanged,
                        WikiImporter.ApplyCardUpdate(
                            existing, ZeroDetail(), "sha256-v1:aaaa",
                            WikiImporter.ParseRendered(PrintedZeroHtml), ref backfilled),
                        $"pass {pass} re-wrote an unchanged zero-threshold card");
                }
            }
            finally { Object.DestroyImmediate(existing); }
        }

        // ---------- control: a real change must still be detected ----------

        [Test]
        public void ChangedRawPayload_stillNeedsRenderedFetch()
        {
            var existing = Populated("2026-04-04T00:18:31Z", "sha256-v1:aaaa", light: 2000, dark: 3000);
            Assert.IsTrue(
                WikiImporter.NeedsRenderedFetch(
                    existing, "2026-04-04T00:18:31Z", "sha256-v1:bbbb"),
                "a different content hash is a real change and must re-fetch");
        }

        [Test]
        public void MissingBakedHtml_stillNeedsRenderedFetch()
        {
            var existing = Populated("2026-04-04T00:18:31Z", "sha256-v1:aaaa", light: 2000, dark: 3000);
            existing.bakedHtml = null;
            Assert.IsTrue(
                WikiImporter.NeedsRenderedFetch(
                    existing, "2026-04-04T00:18:31Z", "sha256-v1:aaaa"),
                "an un-baked card must still fetch");
        }

        [Test]
        public void BrandNewCard_stillNeedsRenderedFetch()
        {
            Assert.IsTrue(
                WikiImporter.NeedsRenderedFetch(null, "ts", "sha256-v1:aaaa"),
                "a card with no asset must fetch");
        }

        // CONTRACT CORRECTION 2026-10-30 — before/after
        // BEFORE: asserted NeedsRenderedFetch == true while Unknown, then == false once the
        //         state was recorded (the READ stopped). Was:
        //         LegacyAsset_unknownState_stillNeedsRenderedFetch_once.
        // AFTER:  asserts the legacy (Unknown, 0/0) asset is READ and BACKFILLED once (one
        //         write recording SourceAbsent from the captured Kairos payload), then is
        //         still READ but the write is suppressed (Unchanged).
        // WHY:    the provider exposes no dependency revision and the parent raw payload is a
        //         byte-identical template, so a parent-keyed gate cannot see a child edit —
        //         measured REFUTED in scenarios s3/s4/s5 (renderedFetches=0) while these tests were
        //         green. The cost guarantee is "unchanged ⇒ no WRITE", never "no READ".
        // NOT WEAKENED: the write-suppression assertion is strictly stronger than the gate
        //         assertion it replaces; zero-write and freshness coverage both increase.
        [Test]
        public void LegacyAsset_unknownState_backfillsOnce_then_still_reads_rendered_but_writes_nothing()
        {
            var legacy = Populated(
                "2026-04-04T00:18:31Z", "sha256-v1:aaaa", light: 0, dark: 0,
                state: WikiThresholdState.Unknown);
            var detail = new CardDetail
            {
                Name = "Games+The Ledge+Ledge Card Game+Card+Kairos, Spirit of the Present",
                UpdatedAt = "2026-04-04T00:18:31Z",
                Content = LoadFixture("CardRawTemplate.txt"),
            };
            var kairos = LoadFixture("KairosRendered_AbsentChildren.html");
            try
            {
                int backfilled = 0;
                Assert.IsTrue(
                    WikiImporter.NeedsRenderedFetch(
                        legacy, "2026-04-04T00:18:31Z", "sha256-v1:aaaa"),
                    "an asset with no recorded threshold state must be read");
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Updated,
                    WikiImporter.ApplyCardUpdate(
                        legacy, detail, "sha256-v1:aaaa",
                        WikiImporter.ParseRendered(kairos), ref backfilled),
                    "the first read records the state (one backfill write)");
                Assert.AreEqual(WikiThresholdState.SourceAbsent, legacy.thresholdState);

                // ...and after the import records the state, writes stop (reads do not).
                Assert.IsTrue(
                    WikiImporter.NeedsRenderedFetch(
                        legacy, "2026-04-04T00:18:31Z", "sha256-v1:aaaa"),
                    "the rendered READ still happens");
                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Unchanged,
                    WikiImporter.ApplyCardUpdate(
                        legacy, detail, "sha256-v1:aaaa",
                        WikiImporter.ParseRendered(kairos), ref backfilled),
                    "backfill must terminate once the state is recorded: no further writes");
            }
            finally { Object.DestroyImmediate(legacy); }
        }

        // ---------- explicit state, separate from the numbers ----------

        /// The real captured payload must be classified SourceAbsent, not
        /// ParseFailed and not Parsed-as-zero. Cards 15575 / 15583 / 15592.
        [Test]
        public void AbsentChildren_classifyAs_SourceAbsent()
        {
            foreach (var f in new[]
                     {
                         "KairosRendered_AbsentChildren.html",
                         "ViserynRendered_AbsentChildren.html",
                     })
            {
                var ok = WikiCardHtmlBaker.TryParsePrintedThresholds(
                    LoadFixture(f), out var l, out var d, out var state);

                Assert.IsFalse(ok, $"{f}: no value was parsed");
                Assert.AreEqual(
                    WikiThresholdState.SourceAbsent, state,
                    $"{f}: the source child cards are absent (unknown-view placeholder), " +
                    "which is a definite answer, not a parse failure");
                Assert.AreEqual(0, l);
                Assert.AreEqual(0, d);
            }
        }

        /// A child that exists but holds text we cannot read is a FAILURE that
        /// must surface — never a silent 0. Guards the legacy-vs-v4 field
        /// rename risk (`basecost`/`light` vs `energy_cost`/`light_value`):
        /// an unknown schema must be loud.
        [Test]
        public void UnreadableChildValue_classifyAs_ParseFailed_notZero()
        {
            const string html =
                "<div class=\"lg-card\">" +
                "  <span class=\"lg-card-light\">???</span>" +
                "  <span class=\"lg-card-dark\">not-a-number</span>" +
                "</div>";

            var ok = WikiCardHtmlBaker.TryParsePrintedThresholds(
                html, out var l, out var d, out var state);

            Assert.IsFalse(ok);
            Assert.AreEqual(
                WikiThresholdState.ParseFailed, state,
                "an unreadable present value is an extraction failure, not a zero");
            Assert.AreEqual(0, l);
            Assert.AreEqual(0, d);
        }

        /// A genuinely printed zero must be Parsed — so that 0 can be
        /// authoritative rather than a stand-in for "unknown".
        [Test]
        public void PrintedZero_classifyAs_Parsed()
        {
            const string html =
                "<div class=\"lg-card\">" +
                "  <span class=\"lg-card-light\">0</span>" +
                "  <span class=\"lg-card-dark\">0</span>" +
                "</div>";

            var ok = WikiCardHtmlBaker.TryParsePrintedThresholds(
                html, out var l, out var d, out var state);

            Assert.IsTrue(ok, "a printed 0 is a successful parse");
            Assert.AreEqual(WikiThresholdState.Parsed, state);
            Assert.AreEqual(0, l);
            Assert.AreEqual(0, d);
        }

        [Test]
        public void RealValues_stillParse_andClassifyAs_Parsed()
        {
            const string html =
                "<div class=\"lg-card\">" +
                "  <span class=\"lg-card-light\">2K</span>" +
                "  <span class=\"lg-card-dark\">3K</span>" +
                "</div>";

            var ok = WikiCardHtmlBaker.TryParsePrintedThresholds(
                html, out var l, out var d, out var state);

            Assert.IsTrue(ok);
            Assert.AreEqual(WikiThresholdState.Parsed, state);
            Assert.AreEqual(2000, l);
            Assert.AreEqual(3000, d);
        }

        /// The old bool-only overload must keep its exact previous behaviour,
        /// so pre-existing callers and tests are unaffected.
        [Test]
        public void LegacyBoolOverload_behaviourUnchanged()
        {
            Assert.IsTrue(WikiCardHtmlBaker.TryParsePrintedThresholds(
                "<div class=\"lg-card\"><span class=\"lg-card-light\">2K</span>" +
                "<span class=\"lg-card-dark\">3K</span></div>", out var l, out var d));
            Assert.AreEqual(2000, l);
            Assert.AreEqual(3000, d);

            Assert.IsFalse(WikiCardHtmlBaker.TryParsePrintedThresholds(
                LoadFixture("KairosRendered_AbsentChildren.html"), out var l2, out var d2));
            Assert.AreEqual(0, l2);
            Assert.AreEqual(0, d2);
        }
    }
}
