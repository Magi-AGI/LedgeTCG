using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Magi.LedgeTCG.EditorTools.Demo
{
    /// PURE GEOMETRY PROBE — what does the engine's front seam actually join?
    ///
    /// WHY THIS EXISTS. The preferred fix for Lake's report was "keep Bob in
    /// control and re-seat Ashward Sentinel on BOB's board at a legal
    /// front-row spot, so the attacker still has two reachable enemy
    /// choices." Whether that is possible is a question about
    /// LedgeGameState.NeighborsOf, not about the demo — and guessing it
    /// wrong would mean faking adjacency to make a playtest look good.
    ///
    /// So this builds a bare two-zone state with no cards and no demo, and
    /// prints, for every front-row space, exactly which spaces the engine
    /// says are adjacent and which of those are cross-zone. No scenario, no
    /// renderer, no matcher: just the reach graph.
    ///
    /// Also probes a THREE-zone state, because that is the only way to see
    /// whether a second reachable enemy board exists at all.
    ///
    /// Invoke:
    ///   Unity.exe -batchmode -nographics -projectPath &lt;proj&gt; \
    ///     -executeMethod Magi.LedgeTCG.EditorTools.Demo.LedgeSeamProbe.Run \
    ///     [-ledgeSeamOut &lt;file&gt;]
    public static class LedgeSeamProbe
    {
        private const string Tag = "[LedgeSeamProbe]";
        private const string OutArg = "-ledgeSeamOut";

        public static void Run()
        {
            var log = new StringBuilder();
            void Line(string s)
            {
                log.Append(s).Append('\n');
                Debug.Log($"{Tag} {s}");
            }

            try
            {
                Probe(Line, zoneCount: 2, width: 7, height: 7);
                Probe(Line, zoneCount: 3, width: 7, height: 7);
                // The PlayMode fight fixture uses the LedgeScenario defaults.
                Probe(Line, zoneCount: 2, width: 3, height: 3);
                Probe(Line, zoneCount: 3, width: 3, height: 3);

                WriteOut(log.ToString());
                Debug.Log($"{Tag} PROBE_OK");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"{Tag} EXCEPTION {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                EditorApplication.Exit(3);
            }
        }

        private static void Probe(Action<string> Line, int zoneCount, int width, int height)
        {
            Line($"==== {zoneCount} zones, grid {width}x{height} ====");
            var s = new LedgeGameState();
            for (int i = 0; i < zoneCount; i++)
            {
                s.AddPlayer(new LedgePlayer(i, $"P{i}"));
                s.AddZone(new LedgeZone(i, i, width, height));
            }

            int frontRow = height - 1;
            var zone0 = s.Zones[0];

            for (int col = 0; col < width; col++)
            {
                var from = new LedgePosition(0, zone0.Grid.SpaceId(col, frontRow));
                var neighbours = s.NeighborsOf(from);

                var local = new List<string>();
                var cross = new List<string>();
                foreach (var n in neighbours)
                {
                    var sp = s.GetSpaceAt(n);
                    string tag = $"z{n.ZoneId}s{n.SpaceId}(c{sp.Column}r{sp.Row})";
                    if (n.ZoneId == 0) local.Add(tag); else cross.Add(tag);
                }

                Line($"front-row col {col} (space {from.SpaceId}): "
                     + $"localCount={local.Count} crossCount={cross.Count} "
                     + $"local=[{string.Join(" ", local)}] cross=[{string.Join(" ", cross)}]");
            }

            // The decisive question, stated as a measurement rather than a belief.
            int centre = width / 2;
            var centrePos = new LedgePosition(0, zone0.Grid.SpaceId(centre, frontRow));
            int crossZoneSpaces = 0;
            var perZone = new Dictionary<int, int>();
            foreach (var n in s.NeighborsOf(centrePos))
            {
                if (n.ZoneId == 0) continue;
                crossZoneSpaces++;
                perZone.TryGetValue(n.ZoneId, out var c);
                perZone[n.ZoneId] = c + 1;
            }
            var parts = new List<string>();
            foreach (var kv in perZone) parts.Add($"zone{kv.Key}={kv.Value}");
            Line($"centre col {centre}: CROSS_ZONE_SPACES_TOTAL={crossZoneSpaces} "
                 + $"perZone[{string.Join(" ", parts)}] "
                 + $"=> a front-row attacker reaches {crossZoneSpaces} space(s) "
                 + $"on {perZone.Count} other board(s)");

            // Also: is the back row reachable across the seam at all?
            var backPos = new LedgePosition(0, zone0.Grid.SpaceId(centre, 0));
            int backCross = 0;
            foreach (var n in s.NeighborsOf(backPos)) if (n.ZoneId != 0) backCross++;
            Line($"back row col {centre}: crossZoneSpaces={backCross}");
            Line("");
        }

        private static void WriteOut(string text)
        {
            string path = null;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], OutArg, StringComparison.OrdinalIgnoreCase))
                    path = args[i + 1];
            if (string.IsNullOrWhiteSpace(path)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, text);
            Debug.Log($"{Tag} wrote {Path.GetFullPath(path)}");
        }
    }
}
