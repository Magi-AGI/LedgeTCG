using System;
using System.Collections.Generic;
using System.IO;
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
                int created = 0, updated = 0, skipped = 0;
                int bakeFailures = 0;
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
                    var existing = AssetDatabase.LoadAssetAtPath<LedgeCard>(assetPath);
                    string bakedHtml = null;
                    long? parsedLight = null;
                    long? parsedDark = null;
                    IReadOnlyList<LedgeColor> parsedColors = null;
                    if (NeedsRenderedFetch(existing, detail.UpdatedAt))
                    {
                        try
                        {
                            var rendered = await client.GetCardAsync(
                                summary.Name, rendered: true, cts.Token);
                            bakedHtml = WikiCardHtmlBaker.BakeCardHtml(rendered.Content);
                            if (WikiCardHtmlBaker.TryParsePrintedThresholds(
                                    rendered.Content, out var lv, out var dv))
                            {
                                parsedLight = lv;
                                parsedDark = dv;
                            }
                            // Only assigned when .lg-card-colorinfo was present;
                            // staying null means "leave existing colours alone".
                            if (WikiCardHtmlBaker.TryParsePrintedColors(
                                    rendered.Content, out var cv))
                            {
                                parsedColors = cv;
                            }
                        }
                        catch (Exception ex)
                        {
                            Debug.LogError(
                                $"[LedgeTCG] Bake failed for '{summary.Name}': {ex.Message}. " +
                                "Leaving existing bakedHtml untouched.");
                            bakeFailures++;
                        }
                    }

                    var outcome = UpsertCard(
                        detail, bakedHtml, parsedLight, parsedDark, parsedColors, writtenCardPaths);
                    CountOutcome(outcome, ref created, ref updated, ref skipped);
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
                    var outcome = UpsertKeyword(detail, writtenKeywordPaths);
                    CountOutcome(outcome, ref created, ref updated, ref skipped);
                    done++;
                }

                int staleCards = ReconcileFolder<LedgeCard>(CardResourcesRelPath, writtenCardPaths);
                int staleKeywords = ReconcileFolder<LedgeKeyword>(KeywordResourcesRelPath, writtenKeywordPaths);

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log(
                    $"[LedgeTCG] Wiki import complete: " +
                    $"{totalCards} cards + {totalKeywords} keywords. " +
                    $"Created {created}, updated {updated}, unchanged {skipped}. " +
                    $"Bake failures: {bakeFailures}. " +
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

        /// Decides whether we need to fetch the rendered HTML for a card
        /// this import cycle. True for: (a) a brand-new card, (b) a
        /// wiki-hash change, (c) a missing bakedHtml cache, (d) an
        /// existing asset with light=0 AND dark=0 — the legacy-backfill
        /// case for cards imported before M4.4c, whose thresholds were
        /// never written, or (e) an existing asset with no wheel colours —
        /// the equivalent backfill for cards imported before CP018.
        ///
        /// Cases (d) and (e) share a tradeoff: a card whose printed
        /// thresholds really are 0/0, or which genuinely declares no wheel
        /// colour, will be re-fetched on every import. That is acceptable
        /// because (i) wiki-import is a manual editor operation, (ii) such
        /// cards are expected to be rare, and (iii) re-parsing is
        /// idempotent. A sentinel distinguishing "known empty" from "never
        /// imported" would remove it, and is deferred.
        internal static bool NeedsRenderedFetch(LedgeCard existing, string wikiHash)
        {
            if (existing == null) return true;
            if (existing.wikiHash != wikiHash) return true;
            if (string.IsNullOrEmpty(existing.bakedHtml)) return true;
            if (existing.light == 0 && existing.dark == 0) return true;
            if (existing.colors == null || existing.colors.Count == 0) return true;
            return false;
        }

        private enum UpsertOutcome { Created, Updated, Unchanged }

        private static UpsertOutcome UpsertCard(
            CardDetail detail, string bakedHtml,
            long? parsedLight, long? parsedDark,
            IReadOnlyList<LedgeColor> parsedColors,
            HashSet<string> writtenPaths)
        {
            var assetPath = $"{CardResourcesRelPath}/{Sanitize(detail.Name)}.asset";
            writtenPaths.Add(assetPath);
            var existing = AssetDatabase.LoadAssetAtPath<LedgeCard>(assetPath);
            if (existing != null)
            {
                bool hashUnchanged = existing.wikiHash == detail.UpdatedAt;
                bool bakeUpdated = bakedHtml != null && bakedHtml != existing.bakedHtml;
                bool thresholdsChanged =
                    (parsedLight.HasValue && parsedLight.Value != existing.light) ||
                    (parsedDark.HasValue  && parsedDark.Value  != existing.dark);
                // Colours must be able to dirty the asset on their own: a
                // CP018 backfill runs against cards whose hash, bake and
                // thresholds are all already current.
                bool colorsChanged =
                    parsedColors != null && !SameColors(existing.colors, parsedColors);
                if (hashUnchanged && !bakeUpdated && !thresholdsChanged && !colorsChanged)
                    return UpsertOutcome.Unchanged;
                if (!hashUnchanged)
                {
                    existing.displayName = LeafName(detail.Name);
                    existing.wikiHash = detail.UpdatedAt;
                    existing.rawContent = detail.Content;
                }
                if (bakedHtml != null) existing.bakedHtml = bakedHtml;
                if (parsedLight.HasValue) existing.light = parsedLight.Value;
                if (parsedDark.HasValue)  existing.dark  = parsedDark.Value;
                if (parsedColors != null) ReplaceColors(existing, parsedColors);
                EditorUtility.SetDirty(existing);
                return UpsertOutcome.Updated;
            }
            var created = ScriptableObject.CreateInstance<LedgeCard>();
            created.displayName = LeafName(detail.Name);
            created.wikiHash = detail.UpdatedAt;
            created.rawContent = detail.Content;
            if (bakedHtml != null) created.bakedHtml = bakedHtml;
            if (parsedLight.HasValue) created.light = parsedLight.Value;
            if (parsedDark.HasValue)  created.dark  = parsedDark.Value;
            if (parsedColors != null) ReplaceColors(created, parsedColors);
            AssetDatabase.CreateAsset(created, assetPath);
            return UpsertOutcome.Created;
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

        private static UpsertOutcome UpsertKeyword(CardDetail detail, HashSet<string> writtenPaths)
        {
            var assetPath = $"{KeywordResourcesRelPath}/{Sanitize(detail.Name)}.asset";
            writtenPaths.Add(assetPath);
            var existing = AssetDatabase.LoadAssetAtPath<LedgeKeyword>(assetPath);
            if (existing != null)
            {
                if (existing.wikiHash == detail.UpdatedAt) return UpsertOutcome.Unchanged;
                existing.displayName = LeafName(detail.Name);
                existing.wikiHash = detail.UpdatedAt;
                existing.rawContent = detail.Content;
                EditorUtility.SetDirty(existing);
                return UpsertOutcome.Updated;
            }
            var created = ScriptableObject.CreateInstance<LedgeKeyword>();
            created.displayName = LeafName(detail.Name);
            created.wikiHash = detail.UpdatedAt;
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

        private static void CountOutcome(UpsertOutcome o, ref int created, ref int updated, ref int skipped)
        {
            if (o == UpsertOutcome.Created) created++;
            else if (o == UpsertOutcome.Updated) updated++;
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
