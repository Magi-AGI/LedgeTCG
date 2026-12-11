using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Magi.LedgeBoardGame.Models;
using UnityEditor;
using UnityEngine;

namespace Magi.LedgeTCG.Editor.WikiImport
{
    /// v10 (CP025) — OFFLINE backfill of the printed ENERGY COST into the
    /// imported card cache, so the rules engine reads a real imported value.
    ///
    /// Why offline: every imported card already carries its rendered wiki card
    /// in `bakedHtml`, and the bake keeps the `.lg-card-cost` slot
    /// (`+energy_cost`) exactly as the wiki rendered it. Re-reading that is
    /// the same parse the live importer now runs on a fresh rendered payload
    /// (WikiImporter.ParseRendered -> WikiCardHtmlBaker.TryParsePrintedEnergyCost),
    /// without a network round-trip or a wiki write.
    ///
    /// Writes only `energyCost` / `energyCostState`, and only where they
    /// change. A card whose cost does not parse is recorded as such and keeps
    /// energyCost 0 — consumers go through LedgeCard.EnergyCostOrNull, so
    /// that 0 can never act as a "small" card.
    ///
    /// Batch entry point:
    ///   Unity.exe -batchmode -quit -projectPath ... -executeMethod
    ///     Magi.LedgeTCG.Editor.WikiImport.LedgeEnergyCostBackfill.Run
    ///     [-ledgeBackfillReport &lt;file&gt;]
    public static class LedgeEnergyCostBackfill
    {
        public const string CardFolder = "Assets/_Project/Resources/Ledge/Cards";

        public static void Run()
        {
            int exitCode = 0;
            try
            {
                var report = Backfill(out int failures);
                var path = ArgValue("-ledgeBackfillReport");
                if (!string.IsNullOrEmpty(path))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".");
                    File.WriteAllText(path, report);
                }
                Debug.Log(report);
                if (failures > 0) exitCode = 2;
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                exitCode = 1;
            }
            if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        }

        /// Re-reads every card's cost from its stored bakedHtml. Returns a
        /// plain-text report; `failures` counts cards whose cost slot exists
        /// but could not be read (ParseFailed).
        public static string Backfill(out int failures)
        {
            failures = 0;
            var sb = new StringBuilder();
            sb.AppendLine("[LedgeEnergyCostBackfill] source: each LedgeCard asset's bakedHtml, "
                          + "slot .lg-card-cost / +energy_cost (legacy +basecost)");
            var guids = AssetDatabase.FindAssets("t:LedgeCard", new[] { CardFolder });
            Array.Sort(guids, StringComparer.Ordinal);
            int changed = 0, parsed = 0, absent = 0, unread = 0;
            var lines = new List<string>();

            foreach (var guid in guids)
            {
                var assetPath = AssetDatabase.GUIDToAssetPath(guid);
                var card = AssetDatabase.LoadAssetAtPath<LedgeCard>(assetPath);
                if (card == null) continue;

                WikiThresholdState state;
                long cost;
                if (string.IsNullOrEmpty(card.bakedHtml))
                {
                    state = WikiThresholdState.Unknown;
                    cost = 0;
                }
                else
                {
                    WikiCardHtmlBaker.TryParsePrintedEnergyCost(card.bakedHtml, out cost, out state);
                }

                switch (state)
                {
                    case WikiThresholdState.Parsed: parsed++; break;
                    case WikiThresholdState.SourceAbsent: absent++; break;
                    case WikiThresholdState.ParseFailed: failures++; break;
                    default: unread++; break;
                }

                if (card.energyCost != cost || card.energyCostState != state)
                {
                    card.energyCost = cost;
                    card.energyCostState = state;
                    EditorUtility.SetDirty(card);
                    changed++;
                }

                lines.Add($"{state,-12} cost={(state == WikiThresholdState.Parsed ? cost.ToString() : "-"),-8} "
                          + $"line={SlotLine(assetPath),-5} {card.displayName}  [{assetPath}]");
            }

            if (changed > 0) AssetDatabase.SaveAssets();

            sb.AppendLine($"cards={guids.Length} parsed={parsed} sourceAbsent={absent} "
                          + $"parseFailed={failures} unread={unread} assetsChanged={changed}");
            foreach (var l in lines) sb.AppendLine(l);
            return sb.ToString();
        }

        /// 1-based line of the `+energy_cost` slot inside the asset's
        /// serialized bakedHtml, for the provenance report ("-" when absent).
        private static string SlotLine(string assetPath)
        {
            try
            {
                var full = Path.GetFullPath(assetPath);
                var text = File.ReadAllLines(full);
                bool inBaked = false;
                for (int i = 0; i < text.Length; i++)
                {
                    if (text[i].StartsWith("  bakedHtml:", StringComparison.Ordinal)) inBaked = true;
                    else if (inBaked && text[i].StartsWith("  ", StringComparison.Ordinal)
                             && !text[i].StartsWith("    ", StringComparison.Ordinal)
                             && text[i].Contains(":") && !text[i].Contains("\\")) inBaked = false;
                    if (inBaked && text[i].Contains("RIGHT-energy_cost")) return (i + 1).ToString();
                }
            }
            catch (Exception)
            {
                // Provenance only; never fail the backfill over it.
            }
            return "-";
        }

        private static string ArgValue(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return null;
        }
    }
}
