using System;
using System.IO;
using System.Text.RegularExpressions;
using Magi.LedgeBoardGame.Models;
using Magi.LedgeTCG.Editor.WikiImport;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// Pipeline-level contract tests — the anti-recurrence gate.
    ///
    /// Every test here drives WikiImporter.ImportCardStep: the SAME per-card
    /// body that WikiImporter.RunAsync and the E2E harness run.
    /// So these assert the pipeline's READ / DETECT / WRITE behaviour end to
    /// end, not a predicate in isolation. 480 green predicate tests once
    /// coexisted with a pipeline that never saw a child edit; a regression of
    /// that kind now fails here.
    ///
    /// "No write" is asserted as UpsertOutcome.Unchanged: WikiImporter.UpsertCard
    /// marks an asset dirty only on Updated and creates one only on Created.
    ///
    /// The rendered payloads below are a SYNTHETIC FIXTURE — hand-authored, not
    /// captured provider data — and each carries that label as an HTML comment.
    /// The parent raw payload is the CAPTURED CardRawTemplate.txt (read-only),
    /// because its byte-identity across cards is the whole point.
    public class WikiPipelineContractTests
    {
        private const string FixtureDir = "Assets/Tests/EditMode/Fixtures";
        private const string CardName = "Games+The Ledge+Ledge Card Game+Card+Pipeline";
        private const string Ts = "2026-04-04T00:18:31Z";

        // SYNTHETIC FIXTURE — hand-authored, not captured provider data
        private const string SyntheticLabel =
            "<!-- SYNTHETIC FIXTURE — hand-authored, not captured provider data -->";

        private static string LoadFixture(string file)
        {
            var path = Path.Combine(Directory.GetCurrentDirectory(), FixtureDir, file);
            Assert.IsTrue(File.Exists(path), $"fixture missing: {path}");
            return File.ReadAllText(path);
        }

        /// SYNTHETIC FIXTURE — hand-authored, not captured provider data.
        /// Decko-shaped: named authored child slots, each carrying a per-render
        /// `data-slot-id` whose value is derived from `slotSeed`.
        private static string Rendered(string light, string dark, string slotSeed = "s1") =>
            SyntheticLabel +
            "<div class=\"lg-card\">" +
            "<div class=\"lg-card-namebar\"><span class=\"lg-card-name\">Pipeline</span></div>" +
            "<div class=\"lg-card-bottombar\">" +
            "<span class=\"lg-card-dark\"><div class=\"card-slot content-view RIGHT-dark_value\" " +
            $"data-card-name=\"{CardName}+dark_value\" data-slot-id=\"{slotSeed}-dark\">{dark}</div></span>" +
            "<span class=\"lg-card-colorinfo\">Wim</span>" +
            "<span class=\"lg-card-light\"><div class=\"card-slot content-view RIGHT-light_value\" " +
            $"data-card-name=\"{CardName}+light_value\" data-slot-id=\"{slotSeed}-light\">{light}</div></span>" +
            "</div></div>";

        private static CardDetail Detail(string raw, string updatedAt, string name = CardName) =>
            new CardDetail { Name = name, UpdatedAt = updatedAt, Content = raw };

        /// The rendered READ, observable: counts calls, and throws when Html is null.
        private sealed class FakeRendered
        {
            public string Html;
            public int Reads;

            public CardDetail Get()
            {
                Reads++;
                if (Html == null)
                    throw new InvalidOperationException("synthetic rendered read failure");
                return new CardDetail { Name = CardName, Content = Html };
            }
        }

        private static WikiImporter.CardStepResult Step(
            CardDetail detail, LedgeCard existing, FakeRendered src, ref int backfilled) =>
            WikiImporter.ImportCardStep(detail, existing, src.Get, ref backfilled);

        /// First import of a card: must create it from the rendered payload.
        private static LedgeCard Create(CardDetail detail, FakeRendered src, ref int backfilled)
        {
            var r = Step(detail, null, src, ref backfilled);
            Assert.AreEqual(WikiImporter.UpsertOutcome.Created, r.Outcome, "precondition: first pass creates");
            Assert.IsNotNull(r.NewCard);
            return r.NewCard;
        }

        // ---------------- 1. the test whose absence let a refuted guarantee ship ----------------

        [Test]
        public void Pipeline_childChange_underIdenticalParentRaw_isDetectedAndWritten()
        {
            var raw = LoadFixture("CardRawTemplate.txt");
            var src = new FakeRendered { Html = Rendered("2K", "2K") };
            int backfilled = 0;
            var card = Create(Detail(raw, Ts), src, ref backfilled);
            try
            {
                Assert.AreEqual(2000, card.light);
                var firstContentHash = card.contentHash;

                // A CHILD card (+light_value) is edited. The parent raw payload
                // and the parent updated_at do not move — measured provider behaviour.
                src.Html = Rendered("3K", "2K");
                var r = Step(Detail(raw, Ts), card, src, ref backfilled);

                Assert.AreEqual(firstContentHash, r.ContentHash,
                    "precondition: parent raw payload is byte-identical");
                Assert.IsTrue(r.RenderedReadAttempted,
                    "a child edit is only visible on the rendered read — it must happen");
                Assert.AreEqual(2, src.Reads);
                Assert.IsTrue(r.RenderedReadSucceeded);
                Assert.AreEqual(WikiImporter.UpsertOutcome.Updated, r.Outcome,
                    "the child edit must be detected and written");
                Assert.AreEqual(3000, card.light, "the new value must land");
                Assert.AreEqual(2000, card.dark);
                Assert.AreEqual(r.Parsed.RenderedHash, card.renderedHash);
                Assert.AreEqual(Ts, card.wikiHash);
            }
            finally { Object.DestroyImmediate(card); }
        }

        // ---------------- 2-4. write suppression ----------------

        [Test]
        public void Pipeline_identicalSemanticPayload_readsButDoesNotWrite()
        {
            var raw = LoadFixture("CardRawTemplate.txt");
            var src = new FakeRendered { Html = Rendered("2K", "3K") };
            int backfilled = 0;
            var card = Create(Detail(raw, Ts), src, ref backfilled);
            try
            {
                for (int pass = 2; pass <= 3; pass++)
                {
                    var r = Step(Detail(raw, Ts), card, src, ref backfilled);
                    Assert.IsTrue(r.RenderedReadAttempted, $"pass {pass}: the rendered READ happens");
                    Assert.AreEqual(WikiImporter.UpsertOutcome.Unchanged, r.Outcome,
                        $"pass {pass}: an identical semantic payload writes nothing");
                    Assert.AreEqual(pass, src.Reads);
                }
                Assert.AreEqual(0, backfilled);
            }
            finally { Object.DestroyImmediate(card); }
        }

        [Test]
        public void Pipeline_updatedAtDrift_identicalPayload_doesNotWrite()
        {
            var raw = LoadFixture("CardRawTemplate.txt");
            var src = new FakeRendered { Html = Rendered("2K", "3K") };
            int backfilled = 0;
            var card = Create(Detail(raw, Ts), src, ref backfilled);
            try
            {
                var r = Step(Detail(raw, "2026-10-30T09:00:00Z"), card, src, ref backfilled);
                Assert.IsTrue(r.RenderedReadAttempted);
                Assert.AreEqual(WikiImporter.UpsertOutcome.Unchanged, r.Outcome,
                    "updated_at drift alone must never cause a write");
                Assert.AreEqual(Ts, card.wikiHash, "the drifted timestamp must not be written");
            }
            finally { Object.DestroyImmediate(card); }
        }

        [Test]
        public void Pipeline_slotIdChurnOnly_doesNotWrite()
        {
            var raw = LoadFixture("CardRawTemplate.txt");
            var first = Rendered("2K", "3K", slotSeed: "a1b2c3");
            var churned = Rendered("2K", "3K", slotSeed: "f9e8d7");
            Assert.AreNotEqual(first, churned, "precondition: the raw rendered bytes differ");

            var src = new FakeRendered { Html = first };
            int backfilled = 0;
            var card = Create(Detail(raw, Ts), src, ref backfilled);
            try
            {
                Assert.That(card.bakedHtml, Does.Not.Contain("data-slot-id"),
                    "the persisted bake must not carry the per-render slot id");

                src.Html = churned;
                var r = Step(Detail(raw, Ts), card, src, ref backfilled);
                Assert.IsTrue(r.RenderedReadAttempted);
                Assert.AreEqual(WikiImporter.UpsertOutcome.Unchanged, r.Outcome,
                    "a payload that differs only in data-slot-id values must write nothing");
            }
            finally { Object.DestroyImmediate(card); }
        }

        // ---------------- 5-6. refusals ----------------

        [Test]
        public void Pipeline_emptyCandidate_refusesCreate_andLeavesNoAsset()
        {
            const string neverPath = "Assets/Tests/EditMode/__PipelineRefused_NeverCreated.asset";
            int backfilled = 0;

            // (a) empty raw payload: refused before any rendered read.
            var src = new FakeRendered { Html = Rendered("2K", "3K") };
            LogAssert.Expect(LogType.Error, new Regex("Refusing write.*empty raw payload"));
            var empty = Step(Detail("", Ts), null, src, ref backfilled);
            Assert.AreEqual(WikiImporter.UpsertOutcome.Refused, empty.Outcome);
            Assert.IsNull(empty.NewCard, "no instance may be built for an empty candidate");
            Assert.IsFalse(empty.RenderedReadAttempted);
            Assert.AreEqual(0, src.Reads);
            WikiImporter.UpsertCard(empty, null, neverPath);

            // (b) good raw, failed rendered read: refused, nothing built.
            var failing = new FakeRendered { Html = null };
            LogAssert.Expect(LogType.Error, new Regex("Refusing write.*rendered read failed"));
            var failed = Step(Detail(LoadFixture("CardRawTemplate.txt"), Ts), null, failing, ref backfilled);
            Assert.AreEqual(WikiImporter.UpsertOutcome.Refused, failed.Outcome);
            Assert.IsNull(failed.NewCard, "no instance may be built when the rendered read failed");
            Assert.IsTrue(failed.RenderedReadAttempted);
            Assert.IsFalse(failed.RenderedReadSucceeded);
            Assert.IsNotNull(failed.FailureReason);
            WikiImporter.UpsertCard(failed, null, neverPath);

            // The persistence half is a no-op for Refused: nothing on disk.
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<LedgeCard>(neverPath));
            Assert.IsFalse(File.Exists(Path.Combine(Directory.GetCurrentDirectory(), neverPath)));
        }

        [Test]
        public void Pipeline_failedParse_doesNotDegradeExistingGoodData_thenRecovers()
        {
            var raw = LoadFixture("CardRawTemplate.txt");
            var src = new FakeRendered { Html = Rendered("2K", "3K") };
            int backfilled = 0;
            var card = Create(Detail(raw, Ts), src, ref backfilled);
            try
            {
                Assert.AreEqual(WikiThresholdState.Parsed, card.thresholdState);

                // Damaged pass: the child exists but is unreadable => ParseFailed,
                // recorded as such, and the good numbers are NOT zeroed.
                src.Html = Rendered("??", "not-a-number");
                var damaged = Step(Detail(raw, Ts), card, src, ref backfilled);
                Assert.IsTrue(damaged.RenderedReadAttempted);
                Assert.AreEqual(WikiThresholdState.ParseFailed, damaged.Parsed.State);
                Assert.AreEqual(WikiThresholdState.ParseFailed, card.thresholdState);
                Assert.AreEqual(2000, card.light, "light must survive a failed parse");
                Assert.AreEqual(3000, card.dark, "dark must survive a failed parse");

                // Failed cycle (the read itself throws): refused, nothing mutated.
                var bakeBefore = card.bakedHtml;
                var hashBefore = card.renderedHash;
                var rawBefore = card.rawContent;
                src.Html = null;
                LogAssert.Expect(LogType.Error, new Regex("Refusing write.*Previous good data preserved"));
                var failed = Step(Detail(raw, Ts), card, src, ref backfilled);
                Assert.AreEqual(WikiImporter.UpsertOutcome.Refused, failed.Outcome);
                Assert.AreEqual(bakeBefore, card.bakedHtml);
                Assert.AreEqual(hashBefore, card.renderedHash);
                Assert.AreEqual(rawBefore, card.rawContent);
                Assert.AreEqual(2000, card.light);
                Assert.AreEqual(3000, card.dark);

                // Repaired pass: ParseFailed is not terminal — the card is read
                // again and the source's values land.
                src.Html = Rendered("4K", "5K");
                var repaired = Step(Detail(raw, Ts), card, src, ref backfilled);
                Assert.IsTrue(repaired.RenderedReadAttempted, "a ParseFailed card must be re-read");
                Assert.AreEqual(WikiImporter.UpsertOutcome.Updated, repaired.Outcome);
                Assert.AreEqual(WikiThresholdState.Parsed, card.thresholdState);
                Assert.AreEqual(4000, card.light);
                Assert.AreEqual(5000, card.dark);
                Assert.AreEqual(4, src.Reads);
            }
            finally { Object.DestroyImmediate(card); }
        }

        // ---------------- 7. displayName coverage ----------------

        [Test]
        public void Pipeline_renameWithUnchangedPayload_isWritten()
        {
            var raw = LoadFixture("CardRawTemplate.txt");
            var src = new FakeRendered { Html = Rendered("2K", "3K") };
            int backfilled = 0;
            var card = Create(
                Detail(raw, Ts, "Games+The Ledge+Ledge Card Game+Card+Old Name"), src, ref backfilled);
            try
            {
                Assert.AreEqual("Old Name", card.displayName);

                var renamed = Detail(raw, Ts, "Games+The Ledge+Ledge Card Game+Card+New Name");
                var r = Step(renamed, card, src, ref backfilled);
                Assert.AreEqual(WikiImporter.UpsertOutcome.Updated, r.Outcome,
                    "a rename with an unchanged payload must be written");
                Assert.AreEqual("New Name", card.displayName);

                Assert.AreEqual(
                    WikiImporter.UpsertOutcome.Unchanged,
                    Step(renamed, card, src, ref backfilled).Outcome,
                    "and only once");
            }
            finally { Object.DestroyImmediate(card); }
        }

        // ---------------- 8-9. canonicalisation and sentinel ----------------

        [Test]
        public void CanonicalizeRenderedSemantic_dropsOnlySlotIds()
        {
            const string html =
                SyntheticLabel +
                "<div class=\"lg-card x-unknown-class\" data-slot-id=\"abc123\" data-mystery=\"7\">" +
                "<span data-slot-id=\"def456\">v</span><script>var x = 1;</script></div>";

            var canon = WikiCardHtmlBaker.CanonicalizeRenderedSemantic(html);
            Assert.That(canon, Does.Not.Contain("data-slot-id"));
            Assert.That(canon, Does.Not.Contain("<script"));
            StringAssert.Contains("data-mystery=\"7\"", canon, "an unknown attribute must survive");
            StringAssert.Contains("x-unknown-class", canon, "an unknown class must survive");
            StringAssert.Contains(">v</span>", canon);

            Assert.AreEqual(
                canon,
                WikiCardHtmlBaker.CanonicalizeRenderedSemantic(html.Replace("abc123", "zzz999")),
                "a slot-id-only difference is not a semantic difference");
            Assert.AreNotEqual(
                canon,
                WikiCardHtmlBaker.CanonicalizeRenderedSemantic(
                    html.Replace("data-mystery=\"7\"", "data-mystery=\"8\"")),
                "a change to an unknown attribute IS reported as a change");

            // The captured provider page really does carry slot ids; they go.
            var kairos = LoadFixture("KairosRendered_AbsentChildren.html");
            StringAssert.Contains("data-slot-id", kairos);
            Assert.That(WikiCardHtmlBaker.CanonicalizeRenderedSemantic(kairos),
                Does.Not.Contain("data-slot-id"));

            Assert.Throws<ArgumentException>(() => WikiCardHtmlBaker.CanonicalizeRenderedSemantic(""));
            Assert.Throws<ArgumentException>(() => WikiCardHtmlBaker.CanonicalizeRenderedSemantic(null));
        }

        [Test]
        public void ComputeRenderedSemantic_usesDistinctVersionSentinel()
        {
            const string input = "<div class=\"lg-card\">same input</div>";
            var rsem = WikiContentHash.ComputeRenderedSemantic(input);
            var raw = WikiContentHash.Compute(input);

            StringAssert.StartsWith("rsem-sha256-v1:", rsem);
            Assert.AreNotEqual(raw, rsem, "the two payload contracts must never compare equal");
            Assert.AreEqual(
                raw.Substring("sha256-v1:".Length),
                rsem.Substring("rsem-sha256-v1:".Length),
                "one digest implementation: only the sentinel differs");
            Assert.IsNull(WikiContentHash.ComputeRenderedSemantic(null));
            Assert.IsTrue(WikiImporter.RenderedPayloadChanged(raw, rsem),
                "a hash stored under the old contract counts as changed (once)");
        }
    }
}
