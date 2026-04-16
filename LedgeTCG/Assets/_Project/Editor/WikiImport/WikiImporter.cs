using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Magi.LedgeTCG.Editor.WikiImport
{
    internal static class WikiImporter
    {
        private const string CardResourcesRelPath = "Assets/_Project/Resources/Ledge/Cards";
        private const string KeywordResourcesRelPath = "Assets/_Project/Resources/Ledge/Keywords";

        [MenuItem("LedgeTCG/Wiki/Import LG_Card + LG_Keyword")]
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

                foreach (var summary in cardSummaries)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    EditorUtility.DisplayProgressBar(
                        "Wiki Import",
                        $"[{done + 1}/{totalAll}] LG_Card: {summary.Name}",
                        (float)done / totalAll);
                    var detail = await client.GetCardAsync(summary.Name, cts.Token);
                    var outcome = UpsertCard(detail);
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
                    var outcome = UpsertKeyword(detail);
                    CountOutcome(outcome, ref created, ref updated, ref skipped);
                    done++;
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log(
                    $"[LedgeTCG] Wiki import complete: " +
                    $"{totalCards} cards + {totalKeywords} keywords. " +
                    $"Created {created}, updated {updated}, unchanged {skipped}.");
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

        private enum UpsertOutcome { Created, Updated, Unchanged }

        private static UpsertOutcome UpsertCard(CardDetail detail)
        {
            var assetPath = $"{CardResourcesRelPath}/{Sanitize(detail.Name)}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<LedgeCard>(assetPath);
            if (existing != null)
            {
                if (existing.wikiHash == detail.UpdatedAt) return UpsertOutcome.Unchanged;
                existing.displayName = LeafName(detail.Name);
                existing.wikiHash = detail.UpdatedAt;
                existing.rawContent = detail.Content;
                EditorUtility.SetDirty(existing);
                return UpsertOutcome.Updated;
            }
            var created = ScriptableObject.CreateInstance<LedgeCard>();
            created.displayName = LeafName(detail.Name);
            created.wikiHash = detail.UpdatedAt;
            created.rawContent = detail.Content;
            AssetDatabase.CreateAsset(created, assetPath);
            return UpsertOutcome.Created;
        }

        private static UpsertOutcome UpsertKeyword(CardDetail detail)
        {
            var assetPath = $"{KeywordResourcesRelPath}/{Sanitize(detail.Name)}.asset";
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
