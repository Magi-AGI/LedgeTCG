using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Magi.LedgeTCG.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Magi.LedgeTCG.EditorTools.Demo
{
    /// REAL-RUNTIME seat / geometry / reach audit. Evidence, not assertions.
    ///
    /// WHY THIS EXISTS. Lake reported that Ashward Sentinel reads as Bob's
    /// card while sitting on our board. "Which label is wrong" cannot be
    /// settled by reading source: the question is what the ENGINE thinks the
    /// controller is, versus which zone the card is actually seated in,
    /// versus where the RENDERER draws that zone. Those are three different
    /// layers and only a live scene has all three.
    ///
    /// So this opens the real Match scene, bootstraps the real demo through
    /// the same path the player build uses, and dumps, per card:
    ///   owner index + owner display name  (engine controller)
    ///   zone / space / column / row       (engine seating)
    ///   world position                    (renderer)
    /// plus, for the resolved attacker, the engine's own NeighborsOf list and
    /// the matcher's candidate list, and TryExplainRejection for every seated
    /// card's space that is NOT a candidate.
    ///
    /// It asserts nothing and fixes nothing — it prints. That is deliberate:
    /// a tool that both measures and judges can agree with itself and still
    /// be wrong about the board.
    ///
    /// Invoke:
    ///   Unity.exe -batchmode -nographics -projectPath &lt;proj&gt; \
    ///     -executeMethod Magi.LedgeTCG.EditorTools.Demo.LedgeSeatAudit.Run \
    ///     [-ledgeAuditOut &lt;file&gt;]
    ///
    /// Exit codes: 0 audit completed, 2 scene/controller missing, 3 exception.
    public static class LedgeSeatAudit
    {
        private const string Tag = "[LedgeSeatAudit]";
        private const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";
        private const string OutArg = "-ledgeAuditOut";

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
                var scene = EditorSceneManager.OpenScene(MatchScenePath, OpenSceneMode.Single);
                var controller = FindIn<LedgeMatchController>(scene.GetRootGameObjects());
                if (controller == null)
                {
                    Debug.LogError($"{Tag} FAILED no LedgeMatchController in {MatchScenePath}");
                    EditorApplication.Exit(2);
                    return;
                }

                var demo = controller.GetComponent<LedgeFightDemo>();
                if (demo != null) demo.EditorBootstrapForCapture();
                controller.Initialize();

                var state = controller.State;
                if (state == null)
                {
                    Debug.LogError($"{Tag} FAILED controller.State is null after Initialize");
                    EditorApplication.Exit(2);
                    return;
                }

                Line("==== PLAYERS ====");
                for (int i = 0; i < state.Players.Count; i++)
                {
                    var p = state.Players[i];
                    Line($"player[{i}] name='{p.DisplayName}' neutral={p.IsNeutral}");
                }

                Line("==== ZONES (engine) ====");
                for (int i = 0; i < state.Zones.Count; i++)
                {
                    var z = state.Zones[i];
                    Line($"zone[{z.Index}] ownerIndex={z.OwnerIndex} "
                         + $"grid={z.Grid.Width}x{z.Grid.Height} frontRow={z.Grid.Height - 1}");
                }

                Line("==== ZONE VIEWS (renderer) ====");
                for (int i = 0; i < state.Zones.Count; i++)
                {
                    var z = state.Zones[i];
                    if (!controller.TryGetZoneView(z.Index, out var view) || view == null)
                    {
                        Line($"zoneView[{z.Index}] MISSING");
                        continue;
                    }
                    var t = view.transform;
                    Line($"zoneView[{z.Index}] localPos={F(t.localPosition)} "
                         + $"localEuler={F(t.localEulerAngles)} localScale={F(t.localScale)} "
                         + $"hexSize={t.GetComponent<LedgeZoneView>().HexSize.ToString("F3", CultureInfo.InvariantCulture)}");

                    // Where does the renderer actually put this zone's own
                    // back row and front row? That is the only way to see
                    // whether the engine's front-row seam is the drawn seam.
                    int w = z.Grid.Width, h = z.Grid.Height;
                    int col = w / 2;
                    var backLocal = view.LocalPositionFor(
                        new LedgePosition(z.Index, z.Grid.SpaceId(col, 0)), 0, 0f);
                    var frontLocal = view.LocalPositionFor(
                        new LedgePosition(z.Index, z.Grid.SpaceId(col, h - 1)), 0, 0f);
                    Line($"zoneView[{z.Index}] centreColumn={col} "
                         + $"row0World={F(t.TransformPoint(backLocal))} "
                         + $"row{h - 1}World={F(t.TransformPoint(frontLocal))}");
                }

                Line("==== SEATED CARDS (engine owner vs engine zone vs renderer) ====");
                var seats = new List<LedgeCardState>();
                foreach (var kv in state.CardStates) seats.Add(kv.Value);
                seats.Sort((a, b) =>
                {
                    int c = a.Position.ZoneId.CompareTo(b.Position.ZoneId);
                    return c != 0 ? c : a.Position.SpaceId.CompareTo(b.Position.SpaceId);
                });

                int mismatches = 0;
                foreach (var cs in seats)
                {
                    string name = demo != null ? demo.DisplayNameOf(cs.Id) : $"Card#{cs.Id.Value}";
                    var owner = state.Players[cs.OwnerIndex];
                    var zone = state.Zones[cs.Position.ZoneId];
                    var space = state.GetSpaceAt(cs.Position);

                    string world = controller.TryGetSpaceWorldPosition(cs.Position, out var w3)
                        ? F(w3) : "(no view)";

                    bool consistent = owner.IsNeutral || zone.OwnerIndex == cs.OwnerIndex;
                    if (!consistent) mismatches++;

                    Line($"card '{name}' id={cs.Id.Value} "
                         + $"ownerIndex={cs.OwnerIndex} ownerName='{owner.DisplayName}' "
                         + $"seatedZone={cs.Position.ZoneId} zoneOwnerIndex={zone.OwnerIndex} "
                         + $"space={cs.Position.SpaceId} col={space.Column} row={space.Row} "
                         + $"light={cs.Light} orientation={cs.Orientation} "
                         + $"world={world} "
                         + $"OWNER_ZONE_CONSISTENT={consistent}");
                }
                Line($"SEAT_MISMATCH_COUNT={mismatches}");

                Line("==== ATTACKER REACH (engine adjacency) ====");
                if (demo == null || !demo.DemoReady)
                {
                    Line($"demo not ready: {(demo == null ? "no LedgeFightDemo" : demo.UnavailableReason)}");
                }
                else
                {
                    var attackerId = demo.AttackerId;
                    var attacker = state.GetCardState(attackerId);
                    Line($"attacker '{demo.DisplayNameOf(attackerId)}' "
                         + $"owner={attacker.OwnerIndex} at zone {attacker.Position.ZoneId} "
                         + $"space {attacker.Position.SpaceId}");

                    var neighbours = state.NeighborsOf(attacker.Position);
                    foreach (var n in neighbours)
                    {
                        var sp = state.GetSpaceAt(n);
                        string occupants = "empty";
                        if (sp.IsOccupied)
                        {
                            var names = new List<string>();
                            for (int i = 0; i < sp.Cards.Count; i++)
                            {
                                var id = sp.Cards[i];
                                string nm = demo.DisplayNameOf(id);
                                if (state.TryGetCardState(id, out var occ))
                                    nm += $"(owner {occ.OwnerIndex})";
                                names.Add(nm);
                            }
                            occupants = string.Join("+", names);
                        }
                        bool crossZone = n.ZoneId != attacker.Position.ZoneId;
                        Line($"neighbour zone {n.ZoneId} space {n.SpaceId} "
                             + $"col={sp.Column} row={sp.Row} crossZone={crossZone} "
                             + $"occupants={occupants}");
                    }

                    Line("---- matcher candidates (best first) ----");
                    var candidates = controller.GetFightTargets(attackerId);
                    if (candidates.Count == 0) Line("NO CANDIDATES");
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        var c = candidates[i];
                        Line($"candidate[{i}] zone {c.Position.ZoneId} space {c.Position.SpaceId} "
                             + $"best='{demo.DisplayNameOf(c.BestOccupant)}' "
                             + $"allegianceTier={c.AllegianceTier} colorRank={c.ColorRank}");
                    }

                    Line("---- rejection reason per seated card's space ----");
                    foreach (var cs in seats)
                    {
                        if (cs.Id.Equals(attackerId)) continue;
                        string nm = demo.DisplayNameOf(cs.Id);
                        bool rejected = LedgeFightMatcher.TryExplainRejection(
                            state, attackerId, cs.Position, out var reason);
                        Line($"target '{nm}' zone {cs.Position.ZoneId} space {cs.Position.SpaceId} "
                             + $"-> {(rejected ? $"REJECTED {reason}" : "LEGAL")}");
                    }
                }

                WriteOut(log.ToString());
                Debug.Log($"{Tag} AUDIT_OK mismatches={mismatches}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"{Tag} EXCEPTION {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                EditorApplication.Exit(3);
            }
        }

        private static string F(Vector3 v) =>
            string.Format(CultureInfo.InvariantCulture, "({0:F3},{1:F3},{2:F3})", v.x, v.y, v.z);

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

        private static T FindIn<T>(GameObject[] roots) where T : Component
        {
            foreach (var go in roots)
            {
                var hit = go.GetComponentInChildren<T>(true);
                if (hit != null) return hit;
            }
            return null;
        }
    }
}
