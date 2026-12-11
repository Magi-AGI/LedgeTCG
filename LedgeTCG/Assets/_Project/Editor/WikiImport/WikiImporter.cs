using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Magi.LedgeBoardGame.Models;
using UnityEditor;
using UnityEngine;

namespace Magi.LedgeTCG.Editor.WikiImport
{
    internal static class WikiImporter
    {
        private const string CardResourcesRelPath = "Assets/_Project/Resources/Ledge/Cards";
        private const string KeywordResourcesRelPath = "Assets/_Project/Resources/Ledge/Keywords";

        [MenuItem("Ledge/Wiki/Import LG_Card + LG_Keyword")]
        public static void ImportMenu()
        {
            _ = RunAsync();
        }

        private static async Task RunAsync()
        {
            var secrets = WikiSecrets.TryLoad(out var err);
            if (secrets == null)
            {
                EditorUtility.DisplayDialog("Wiki Import", err, "OK");
                return;
            }

            using var cts = new CancellationTokenSource();
            using var client = new WikiApiClient(secrets.BaseUrl);
            try
            {
                EditorUtility.DisplayProgressBar("Wiki Import", "Authenticating...", 0f);
                await client.AuthenticateAsync(secrets.Username, secrets.Password, secrets.Role, cts.Token);

                EditorUtility.DisplayProgressBar("Wiki Import", "Listing LG_Cards...", 0.05f);
                var cardSummaries = await client.ListByTypeAsync("LG_Card", cts.Token);
                EditorUtility.DisplayProgressBar("Wiki Import", "Listing LG_Keywords...", 0.1f);
                var keywordSummaries = await client.ListByTypeAsync("LG_Keyword", cts.Token);

                EnsureFolder(CardResourcesRelPath);
                EnsureFolder(KeywordResourcesRelPath);

                int totalCards = cardSummaries.Count;
                int totalKeywords = keywordSummaries.Count;
                int totalAll = Math.Max(1, totalCards + totalKeywords);
                int done = 0;
                int created = 0, updated = 0, skipped = 0, refusedWrites = 0;
                int bakeFailures = 0;
                int hashBackfilled = 0;
                int thresholdParseFailures = 0;
                int renderedReads = 0;
                var writtenCardPaths = new HashSet<string>();
                var writtenKeywordPaths = new HashSet<string>();

                foreach (var summary in cardSummaries)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    EditorUtility.DisplayProgressBar(
                        "Wiki Import",
                        $"[{done + 1}/{totalAll}] LG_Card: {summary.Name}",
                        (float)done / totalAll);
                    var detail = await client.GetCardAsync(summary.Name, cts.Token);

                    var assetPath = $"{CardResourcesRelPath}/{Sanitize(detail.Name)}.asset";
                    // Added even when the write is refused, so ReconcileFolder
                    // never deletes a good asset because one cycle failed.
                    writtenCardPaths.Add(assetPath);
                    var existing = AssetDatabase.LoadAssetAtPath<LedgeCard>(assetPath);

                    // The rendered READ is the only async step, so it is resolved
                    // here and handed to ImportCardStep; the step owns the gate,
                    // the parse, the refusals and the write decision. A read
                    // failure is captured and rethrown inside the step, which
                    // treats it exactly like a failure in the harness.
                    CardDetail renderedDetail = null;
                    Exception renderedError = null;
                    if (WillReadRendered(detail, existing))
                    {
                        try
                        {
                            renderedDetail = await client.GetCardAsync(
                                summary.Name, rendered: true, cts.Token);
                        }
                        catch (Exception ex)
                        {
                            renderedError = ex;
                        }
                    }

                    var step = ImportCardStep(detail, existing, () =>
                    {
                        if (renderedError != null) ExceptionDispatchInfo.Capture(renderedError).Throw();
                        return renderedDetail;
                    }, ref hashBackfilled);

                    if (step.RenderedReadAttempted) renderedReads++;
                    if (step.RenderedReadAttempted && step.Parsed == null) bakeFailures++;
                    if (step.Parsed?.State == WikiThresholdState.ParseFailed) thresholdParseFailures++;
                    UpsertCard(step, existing, assetPath);
                    CountOutcome(step.Outcome, ref created, ref updated, ref skipped, ref refusedWrites);
                    done++;
                }

                foreach (var summary in keywordSummaries)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    EditorUtility.DisplayProgressBar(
                        "Wiki Import",
                        $"[{done + 1}/{totalAll}] LG_Keyword: {summary.Name}",
                        (float)done / totalAll);
                    var detail = await client.GetCardAsync(summary.Name, cts.Token);
                    var contentHash = WikiContentHash.Compute(detail.Content);
                    var assetPath = $"{KeywordResourcesRelPath}/{Sanitize(detail.Name)}.asset";
                    writtenKeywordPaths.Add(assetPath);
                    var outcome = UpsertKeywordAt(assetPath, detail, contentHash, ref hashBackfilled);
                    CountOutcome(outcome, ref created, ref updated, ref skipped, ref refusedWrites);
                    done++;
                }

                int staleCards = ReconcileFolder<LedgeCard>(CardResourcesRelPath, writtenCardPaths);
                int staleKeywords = ReconcileFolder<LedgeKeyword>(KeywordResourcesRelPath, writtenKeywordPaths);

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log(
                    $"[LedgeTCG] Wiki import complete: " +
                    $"{totalCards} cards + {totalKeywords} keywords. " +
                    $"Rendered reads: {renderedReads} (one per card, by contract). " +
                    $"Created {created}, updated {updated}, unchanged {skipped}, refused {refusedWrites}. " +
                    $"Content-hash backfilled (one-time, counted in updated): {hashBackfilled}. " +
                    $"Rendered read/bake failures: {bakeFailures}. " +
                    $"Threshold parse failures: {thresholdParseFailures}. " +
                    $"Reconciled: deleted {staleCards} stale Card assets, {staleKeywords} stale Keyword assets.");
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorUtility.DisplayDialog("Wiki Import failed", ex.Message, "OK");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        /// CORRECTED CONTRACT (supersedes CP-parsestate). The rendered read happens on
        /// EVERY card, EVERY import. Rationale, in full, because this reverses an
        /// earlier documented decision:
        ///
        /// The parent RAW payload is a byte-identical template across all cards and
        /// carries none of the per-card semantics; every value lives in a CHILD card
        /// resolved only at render time. The provider exposes no dependency revision
        /// (no ETag, no revision field, no child manifest; the parent `updated_at` does
        /// not move when a child is edited — measured). So any gate keyed on the parent
        /// is structurally incapable of seeing a child edit, and the previous gate
        /// measurably missed every one (scenarios s3/s4/s5: renderedFetches=0).
        ///
        /// Cost: 1 rendered GET per card per import (129 cards today) — the accepted
        /// price of correctness. The saving moved to the WRITE side: an unchanged
        /// semantic payload writes NOTHING (see RenderedPayloadChanged + ApplyCardUpdate).
        ///
        /// Kept as a named seam rather than inlined so the decision stays testable and
        /// the next person sees why it is unconditional.
        internal static bool NeedsRenderedFetch(LedgeCard existing, string wikiHash, string contentHash) => true;

        /// The full read decision used by ImportCardStep AND by RunAsync's async
        /// pre-read, so the two can never disagree: an empty raw payload is
        /// refused before any rendered read; otherwise NeedsRenderedFetch decides.
        internal static bool WillReadRendered(CardDetail detail, LedgeCard existing)
        {
            if (string.IsNullOrEmpty(detail.Content)) return false;
            return NeedsRenderedFetch(
                existing, detail.UpdatedAt, WikiContentHash.Compute(detail.Content));
        }

        /// Raw-payload change rule used by the upserts: a hashed asset compares
        /// payload hashes only (timestamp drift is not a change); a legacy
        /// asset with no stored hash keeps the old wikiHash timestamp comparison.
        /// Note the raw payload of an LG_Card is a shared template, so for cards
        /// this alone can never see a child edit — RenderedPayloadChanged does.
        internal static bool ContentUnchanged(
            string existingContentHash, string existingWikiHash,
            string contentHash, string wikiHash)
        {
            if (!string.IsNullOrEmpty(existingContentHash)) return existingContentHash == contentHash;
            return existingWikiHash == wikiHash;   // legacy fallback, old behaviour
        }

        /// Freshness over the payload that actually carries the semantics. The parent
        /// RAW payload is a static template, byte-identical across cards
        /// (sha256-v1:ddea6166...), so contentHash over raw can never see a child-field
        /// edit. The RENDERED payload does carry the values, so it is hashed here.
        /// Empty stored hash = legacy asset, never hashed => treat as changed once.
        /// A stored hash from the old whole-payload contract ("sha256-v1:") never
        /// equals an "rsem-sha256-v1:" hash, so it likewise counts as changed once.
        internal static bool RenderedPayloadChanged(string existingRenderedHash, string renderedHash)
        {
            if (string.IsNullOrEmpty(existingRenderedHash)) return true;
            return existingRenderedHash != renderedHash;
        }

        /// Everything one rendered payload yields, derived in one place so the
        /// importer, the E2E harness and the tests all share the derivation.
        internal sealed class RenderedParse
        {
            public string BakedHtml;
            /// Set only when the thresholds were actually Parsed.
            public long? Light;
            public long? Dark;
            /// Recorded whatever it is. Not terminal: every card is re-read
            /// every import, so a ParseFailed card is retried next import and
            /// recovers as soon as the source or the parser is fixed.
            public WikiThresholdState State;
            /// Null when .lg-card-colorinfo was absent — "leave existing
            /// colours alone".
            public IReadOnlyList<LedgeColor> Colors;
            /// v10: the printed energy cost (+energy_cost), set only when
            /// EnergyCostState is Parsed. Never defaulted to 0 — see
            /// WikiCardHtmlBaker.TryParsePrintedEnergyCost.
            public long? EnergyCost;
            public WikiThresholdState EnergyCostState;
            /// "rsem-sha256-v1:" hash of the canonical SEMANTIC payload
            /// (WikiCardHtmlBaker.CanonicalizeRenderedSemantic) — not of the raw
            /// bytes, which carry per-request Decko slot ids.
            public string RenderedHash;
        }

        /// Throws when the payload cannot be baked; ImportCardStep treats that
        /// as a failed cycle and refuses the write.
        internal static RenderedParse ParseRendered(string renderedContent)
        {
            var p = new RenderedParse
            {
                BakedHtml = WikiCardHtmlBaker.BakeCardHtml(renderedContent),
            };
            if (WikiCardHtmlBaker.TryParsePrintedThresholds(
                    renderedContent, out var lv, out var dv, out var st))
            {
                p.Light = lv;
                p.Dark = dv;
            }
            p.State = st;
            if (WikiCardHtmlBaker.TryParsePrintedColors(renderedContent, out var cv))
                p.Colors = cv;
            if (WikiCardHtmlBaker.TryParsePrintedEnergyCost(renderedContent, out var ec, out var ecState))
                p.EnergyCost = ec;
            p.EnergyCostState = ecState;
            // Hashed after the bake, so a payload that cannot bake never yields a hash.
            p.RenderedHash = WikiContentHash.ComputeRenderedSemantic(
                WikiCardHtmlBaker.CanonicalizeRenderedSemantic(renderedContent));
            return p;
        }

        /// Refused = the candidate was empty or the rendered read/bake failed:
        /// nothing was created, nothing was mutated, nothing is written.
        internal enum UpsertOutcome { Created, Updated, Unchanged, Refused }

        /// One card's pass through the pipeline. READ facts and the WRITE
        /// decision are reported separately.
        internal sealed class CardStepResult
        {
            public bool RenderedReadAttempted;   // READ counter
            public bool RenderedReadSucceeded;
            public RenderedParse Parsed;
            public UpsertOutcome Outcome;        // WRITE decision
            public string FailureReason;         // non-null on bake/parse/refusal
            public string ContentHash;
            /// The instance to persist, set only when Outcome == Created.
            public LedgeCard NewCard;
        }

        /// The per-card body shared by RunAsync and WikiImportE2EHarness.RunImport.
        /// Pure decision + in-memory mutation: it never touches the AssetDatabase.
        /// The caller persists the result with UpsertCard. `fetchRendered` is
        /// invoked at most once, and only when WillReadRendered is true.
        internal static CardStepResult ImportCardStep(
            CardDetail detail, LedgeCard existing, Func<CardDetail> fetchRendered,
            ref int hashBackfilled)
        {
            var r = new CardStepResult
            {
                ContentHash = WikiContentHash.Compute(detail.Content),
            };

            // Refusal 1: an empty raw payload is an absent/unreadable entity.
            if (string.IsNullOrEmpty(detail.Content))
            {
                r.FailureReason = "empty raw payload";
                return Refuse(r, detail, existing);
            }

            if (WillReadRendered(detail, existing))
            {
                r.RenderedReadAttempted = true;
                try
                {
                    var rendered = fetchRendered();
                    if (rendered == null || string.IsNullOrEmpty(rendered.Content))
                        throw new InvalidOperationException("rendered read returned no payload");
                    r.RenderedReadSucceeded = true;
                    r.Parsed = ParseRendered(rendered.Content);
                }
                catch (Exception ex)
                {
                    r.FailureReason = (r.RenderedReadSucceeded
                        ? "rendered bake/parse failed: "
                        : "rendered read failed: ") + ex.Message;
                }
            }

            // Refusal 2: this cycle's rendered read/bake/parse failed. Create
            // nothing, and leave every field of an existing asset untouched —
            // including raw content, so the asset stays self-consistent. The
            // card is re-read next import.
            if (r.RenderedReadAttempted && r.Parsed == null)
                return Refuse(r, detail, existing);

            if (r.Parsed?.State == WikiThresholdState.ParseFailed)
            {
                // Unreadable child value is a failure to surface, not a silent zero.
                Debug.LogWarning(
                    $"[LedgeTCG] Threshold parse FAILED for '{detail.Name}': " +
                    "child value present but unreadable (schema drift?). " +
                    "Leaving existing light/dark untouched; retried next import.");
            }

            if (existing == null)
            {
                // Create guard: no asset without a rendered payload behind it.
                if (r.Parsed == null)
                {
                    r.FailureReason = "no rendered payload read this cycle";
                    return Refuse(r, detail, null);
                }
                r.NewCard = BuildNewCard(detail, r.ContentHash, r.Parsed);
                r.Outcome = UpsertOutcome.Created;
                return r;
            }

            r.Outcome = ApplyCardUpdate(existing, detail, r.ContentHash, r.Parsed, ref hashBackfilled);
            if (r.Outcome == UpsertOutcome.Refused && r.FailureReason == null)
                r.FailureReason = "update refused";
            return r;
        }

        private static CardStepResult Refuse(CardStepResult r, CardDetail detail, LedgeCard existing)
        {
            r.Outcome = UpsertOutcome.Refused;
            r.NewCard = null;
            Debug.LogError(
                $"[LedgeTCG] Refusing write for '{detail.Name}': {r.FailureReason}. " +
                (existing != null ? "Previous good data preserved." : "No asset created."));
            return r;
        }

        /// Persists one ImportCardStep result. Shared by RunAsync and the E2E
        /// harness so the write half of the pipeline is also one implementation.
        /// Unchanged is never marked dirty, so SaveAssets does not re-serialize
        /// it — that is the write suppression. Refused writes nothing.
        internal static void UpsertCard(CardStepResult step, LedgeCard existing, string assetPath)
        {
            switch (step.Outcome)
            {
                case UpsertOutcome.Created:
                    if (step.NewCard == null)
                    {
                        Debug.LogError(
                            $"[LedgeTCG] Created outcome without an instance for '{assetPath}'; nothing written.");
                        return;
                    }
                    AssetDatabase.CreateAsset(step.NewCard, assetPath);
                    return;
                case UpsertOutcome.Updated:
                    EditorUtility.SetDirty(existing);
                    return;
            }
        }

        /// The upsert decision for an EXISTING card, in memory only: mutates
        /// `existing` and returns Updated iff anything changed. The caller
        /// marks the asset dirty (and so writes it) only on Updated.
        /// `rendered` is null when no rendered payload was read this cycle.
        ///
        /// Write coverage is field-level — every importer-persisted field is
        /// compared individually, which is strictly stronger than one
        /// aggregate hash:
        ///   displayName            — nameChanged
        ///   contentHash, rawContent — ContentUnchanged
        ///   bakedHtml              — bakeUpdated
        ///   light, dark            — thresholdsChanged
        ///   thresholdState         — thresholdStateChanged
        ///   colors                 — colorsChanged
        ///   renderedHash           — renderedChanged
        ///   energyCost, energyCostState — costChanged (v10)
        ///   wikiHash (updated_at)  — deliberately EXCLUDED: provider-ephemeral;
        ///                            refreshed only on a write something else
        ///                            already justified, never a cause of one.
        /// flavorText, tones, scale, keywords and art are never written by the
        /// importer and stay untouched.
        internal static UpsertOutcome ApplyCardUpdate(
            LedgeCard existing, CardDetail detail, string contentHash,
            RenderedParse rendered, ref int hashBackfilled)
        {
            // Refusal: an empty raw payload must not replace good raw content.
            if (string.IsNullOrEmpty(detail.Content))
            {
                Debug.LogError(
                    $"[LedgeTCG] Refusing update for '{detail.Name}': empty raw payload. " +
                    "Previous good data preserved.");
                return UpsertOutcome.Refused;
            }

            string bakedHtml = rendered?.BakedHtml;
            long? parsedLight = rendered?.Light;
            long? parsedDark = rendered?.Dark;
            WikiThresholdState? parsedState = rendered?.State;
            IReadOnlyList<LedgeColor> parsedColors = rendered?.Colors;
            string renderedHash = rendered?.RenderedHash;
            string leafName = LeafName(detail.Name);

            bool contentUnchanged = ContentUnchanged(
                existing.contentHash, existing.wikiHash, contentHash, detail.UpdatedAt);
            // A rename with an unchanged payload is still a change.
            bool nameChanged = leafName != existing.displayName;
            bool bakeUpdated = !string.IsNullOrEmpty(bakedHtml) && bakedHtml != existing.bakedHtml;
            bool thresholdsChanged =
                (parsedLight.HasValue && parsedLight.Value != existing.light) ||
                (parsedDark.HasValue  && parsedDark.Value  != existing.dark);
            // Colours must be able to dirty the asset on their own: a
            // CP018 backfill runs against cards whose hash, bake and
            // thresholds are all already current.
            bool colorsChanged =
                parsedColors != null && !SameColors(existing.colors, parsedColors);
            // A newly recorded threshold state (e.g. Unknown -> SourceAbsent,
            // Parsed -> ParseFailed, ParseFailed -> Parsed on recovery) is a
            // change worth exactly one write.
            bool thresholdStateChanged =
                parsedState.HasValue && parsedState.Value != existing.thresholdState;
            // A new or never-recorded rendered payload is a change. An
            // UNCHANGED one does not on its own force a skip: the derived
            // values above are still compared, so a baker/parser change that
            // derives differently from identical bytes is still written.
            bool renderedChanged =
                renderedHash != null && RenderedPayloadChanged(existing.renderedHash, renderedHash);
            // v10: the printed energy cost (card size) and its parse state.
            long? parsedCost = rendered?.EnergyCost;
            WikiThresholdState? parsedCostState = rendered?.EnergyCostState;
            bool costChanged =
                (parsedCost.HasValue && parsedCost.Value != existing.energyCost)
                || (parsedCostState.HasValue && parsedCostState.Value != existing.energyCostState);
            bool derivedChanged = nameChanged || bakeUpdated || thresholdsChanged || colorsChanged
                || thresholdStateChanged || renderedChanged || costChanged;
            // One-time legacy backfill: the timestamp rule says unchanged
            // and no hash was ever stored, so record the hash without
            // touching content. Any derived change that arrived this same
            // cycle still falls through and is applied.
            bool backfill = contentUnchanged
                && string.IsNullOrEmpty(existing.contentHash) && contentHash != null;
            if (backfill)
            {
                existing.contentHash = contentHash;
                existing.wikiHash = detail.UpdatedAt;
                hashBackfilled++;
                if (!derivedChanged) return UpsertOutcome.Updated;
            }
            if (contentUnchanged && !derivedChanged)
                return UpsertOutcome.Unchanged;
            if (!contentUnchanged)
            {
                existing.contentHash = contentHash;
                existing.rawContent = detail.Content;
            }
            existing.displayName = leafName;
            // Provenance only — this write is already justified above.
            existing.wikiHash = detail.UpdatedAt;
            if (!string.IsNullOrEmpty(bakedHtml)) existing.bakedHtml = bakedHtml;
            if (parsedLight.HasValue) existing.light = parsedLight.Value;
            if (parsedDark.HasValue)  existing.dark  = parsedDark.Value;
            // SourceAbsent is authoritative 0/0; ParseFailed leaves the
            // existing numbers alone but still records that we looked.
            if (parsedState == WikiThresholdState.SourceAbsent)
            {
                existing.light = 0;
                existing.dark = 0;
            }
            if (parsedState.HasValue) existing.thresholdState = parsedState.Value;
            if (parsedColors != null) ReplaceColors(existing, parsedColors);
            if (renderedHash != null) existing.renderedHash = renderedHash;
            // v10: a cost that did not parse keeps no stale number around —
            // only the recorded state says what we know.
            if (parsedCostState.HasValue)
            {
                existing.energyCostState = parsedCostState.Value;
                existing.energyCost = parsedCost ?? 0;
            }
            return UpsertOutcome.Updated;
        }

        /// The Created path's instance, not yet saved as an asset.
        /// ImportCardStep only calls this with a non-empty raw payload and a
        /// successful rendered parse.
        internal static LedgeCard BuildNewCard(
            CardDetail detail, string contentHash, RenderedParse rendered)
        {
            var created = ScriptableObject.CreateInstance<LedgeCard>();
            created.displayName = LeafName(detail.Name);
            created.wikiHash = detail.UpdatedAt;
            created.contentHash = contentHash;
            created.rawContent = detail.Content;
            if (rendered != null)
            {
                if (!string.IsNullOrEmpty(rendered.BakedHtml)) created.bakedHtml = rendered.BakedHtml;
                if (rendered.Light.HasValue) created.light = rendered.Light.Value;
                if (rendered.Dark.HasValue)  created.dark  = rendered.Dark.Value;
                created.thresholdState = rendered.State;
                if (rendered.Colors != null) ReplaceColors(created, rendered.Colors);
                created.renderedHash = rendered.RenderedHash;
                created.energyCostState = rendered.EnergyCostState;
                created.energyCost = rendered.EnergyCost ?? 0;
            }
            return created;
        }

        /// Order-sensitive comparison — the parser emits ring order, so a
        /// difference in order is a real difference, not noise.
        private static bool SameColors(
            List<LedgeColor> current, IReadOnlyList<LedgeColor> parsed)
        {
            if (current == null) return parsed.Count == 0;
            if (current.Count != parsed.Count) return false;
            for (int i = 0; i < current.Count; i++)
                if (current[i] != parsed[i]) return false;
            return true;
        }

        /// Replaces in place so the serialized list instance is reused;
        /// assigning a new List would work too but this keeps the field
        /// non-null for any caller that already holds a reference.
        private static void ReplaceColors(LedgeCard card, IReadOnlyList<LedgeColor> parsed)
        {
            if (card.colors == null) card.colors = new List<LedgeColor>();
            card.colors.Clear();
            card.colors.AddRange(parsed);
        }

        /// Keyword upsert at an explicit path, shared by RunAsync and the E2E
        /// harness. Keywords are raw-only (no rendered dependency); the
        /// persisted set is displayName, wikiHash, contentHash, rawContent.
        internal static UpsertOutcome UpsertKeywordAt(
            string assetPath, CardDetail detail, string contentHash, ref int hashBackfilled)
        {
            // Refusal: an empty raw payload never creates or overwrites a keyword.
            if (string.IsNullOrEmpty(detail.Content))
            {
                Debug.LogError(
                    $"[LedgeTCG] Refusing keyword write for '{detail.Name}': empty raw payload. " +
                    "Previous good data (if any) preserved; no asset created.");
                return UpsertOutcome.Refused;
            }

            var existing = AssetDatabase.LoadAssetAtPath<LedgeKeyword>(assetPath);
            if (existing != null)
            {
                string leafName = LeafName(detail.Name);
                bool nameChanged = leafName != existing.displayName;
                bool contentUnchanged = ContentUnchanged(
                    existing.contentHash, existing.wikiHash, contentHash, detail.UpdatedAt);
                if (contentUnchanged)
                {
                    // One-time legacy backfill, same shape as ApplyCardUpdate.
                    bool backfill = string.IsNullOrEmpty(existing.contentHash) && contentHash != null;
                    if (!backfill && !nameChanged) return UpsertOutcome.Unchanged;
                    if (backfill)
                    {
                        existing.contentHash = contentHash;
                        existing.wikiHash = detail.UpdatedAt;
                        hashBackfilled++;
                    }
                    existing.displayName = leafName;
                    EditorUtility.SetDirty(existing);
                    return UpsertOutcome.Updated;
                }
                existing.displayName = leafName;
                existing.wikiHash = detail.UpdatedAt;
                existing.contentHash = contentHash;
                existing.rawContent = detail.Content;
                EditorUtility.SetDirty(existing);
                return UpsertOutcome.Updated;
            }
            var created = ScriptableObject.CreateInstance<LedgeKeyword>();
            created.displayName = LeafName(detail.Name);
            created.wikiHash = detail.UpdatedAt;
            created.contentHash = contentHash;
            created.rawContent = detail.Content;
            AssetDatabase.CreateAsset(created, assetPath);
            return UpsertOutcome.Created;
        }

        /// Deletes assets of type T under folderRel whose paths are not in writtenPaths.
        /// Only runs after a successful full fetch so partial failures do not cause false deletes.
        private static int ReconcileFolder<T>(string folderRel, HashSet<string> writtenPaths)
            where T : UnityEngine.Object
        {
            int deleted = 0;
            var guids = AssetDatabase.FindAssets($"t:{typeof(T).Name}", new[] { folderRel });
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (writtenPaths.Contains(path)) continue;
                Debug.LogWarning(
                    $"[LedgeTCG] Deleting stale {typeof(T).Name} asset not in wiki snapshot: {path}. " +
                    "Any scene/prefab reference to it will become missing.");
                if (AssetDatabase.DeleteAsset(path)) deleted++;
            }
            return deleted;
        }

        private static void CountOutcome(
            UpsertOutcome o, ref int created, ref int updated, ref int skipped, ref int refused)
        {
            if (o == UpsertOutcome.Created) created++;
            else if (o == UpsertOutcome.Updated) updated++;
            else if (o == UpsertOutcome.Refused) refused++;
            else skipped++;
        }

        private static string LeafName(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return fullName;
            var plus = fullName.LastIndexOf('+');
            return plus < 0 ? fullName : fullName.Substring(plus + 1);
        }

        private static string Sanitize(string fullName)
        {
            var sb = new System.Text.StringBuilder(fullName.Length);
            foreach (var c in fullName)
            {
                sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            }
            return sb.ToString();
        }

        private static void EnsureFolder(string relPath)
        {
            var parts = relPath.Split('/');
            var cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                var next = $"{cur}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                {
                    var projectPath = Path.Combine(Directory.GetCurrentDirectory(), next);
                    if (!Directory.Exists(projectPath))
                        Directory.CreateDirectory(projectPath);
                    AssetDatabase.Refresh();
                }
                cur = next;
            }
        }
    }
}
