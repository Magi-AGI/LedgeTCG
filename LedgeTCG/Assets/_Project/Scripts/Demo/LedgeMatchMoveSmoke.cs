using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Magi.LedgeTCG.Demo
{
    /// Headless verification of the v9 slice (CP024) in the SHIPPED player:
    /// Lake's revised matching (the column does not limit targeting), the two
    /// reticule families, and real one-hex planar movement.
    ///
    /// Inert unless `-ledgeMoveSmoke` is on the command line (no GameObject,
    /// no log). Every input is a REAL queued Input System event at a
    /// game-screen coordinate, so production bindings and production picking
    /// choose every target. Nothing calls a handler directly and there is no
    /// direct-dispatch fallback: a degenerate viewport fails the run.
    ///
    /// In order:
    ///   1. SELECT ASHWARD SENTINEL: attack reticules on BOTH of Bob's
    ///      front-row cards (tied) and move reticules on its empty touching
    ///      hexes, drawn as brackets vs arrows, covering no card; a pure query.
    ///   2. WHY: hovering explains the tie and the move.
    ///   3. OFF-COLUMN FIGHT: right-click Cinderlink (another column) — the
    ///      engine executes it once; Fight pays Down, not the free move.
    ///   4. NEGATIVES with Ember Recruit: a non-touching hex, our own card and
    ///      the enemy's board change nothing.
    ///   5. MOVE: right-click an arrowed hex — the card steps there through the
    ///      engine; selection, reticules, tooltip and the vacated hex refresh.
    ///   6. LIMITS: a second move and a posture change are refused (one free
    ///      move per card per turn); the Sentinel, which only Fought, can
    ///      still step, and then cannot stand up.
    /// With a graphics device it writes 1280x720 PNGs of the production
    /// camera to `-ledgeMoveShotOut <dir>`.
    public static class LedgeMatchMoveSmoke
    {
        public const string Flag = "-ledgeMoveSmoke";
        public const string ShotOutArg = "-ledgeMoveShotOut";
        private const string Tag = "[LedgeMoveSmoke]";

        private const float WatchdogSeconds = 150f;
        private const int ReadyFrameBudget = 600;
        private const int ShotWidth = 1280;
        private const int ShotHeight = 720;

        public static bool FlagPresent()
        {
            try
            {
                foreach (var a in Environment.GetCommandLineArgs())
                    if (string.Equals(a, Flag, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch (Exception)
            {
                // no command line, no smoke run
            }
            return false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoAttach()
        {
            if (!FlagPresent()) return;
            var go = new GameObject("LedgeMoveSmokeDriver") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Driver>();
            Debug.Log($"{Tag} driver attached (flag {Flag} present)");
        }

        private sealed class Driver : MonoBehaviour
        {
            private const int W = LedgeFightDemo.ZoneWidth;
            private static readonly LedgePosition EmberPos = LedgeFightDemo.AttackerPosition;
            private static readonly LedgePosition AshwardPos = LedgeFightDemo.OwnAllyPosition;
            private static readonly LedgePosition CinderPos = LedgeFightDemo.SeamEnemyPosition;
            private static readonly LedgePosition AshfangPos = LedgeFightDemo.OffSeamEnemyPosition;
            private static LedgePosition Alice(int col, int row) => new(0, row * W + col);
            private static LedgePosition Bob(int col, int row) => new(1, row * W + col);

            private Mouse mouse;
            private Keyboard keyboard;
            private bool mouseAdded, keyboardAdded;
            private float startedAt;
            private string shotDir;
            private bool canCapture;
            private bool failed;
            private readonly List<string> shots = new();
            private int checks;

            private LedgeMouseDemo demo;
            private LedgeFightDemo fight;
            private LedgeBoardZoom zoom;
            private LedgeMatchController controller;
            private Camera cam;
            private LedgeGameState state;
            private LedgeCardId emberId, ashwardId;

            private IEnumerator Start()
            {
                startedAt = Time.realtimeSinceStartup;
                yield return Run();
            }

            private void Update()
            {
                if (Time.realtimeSinceStartup - startedAt < WatchdogSeconds) return;
                Debug.LogError($"{Tag} DONE ok=false reason=watchdog-timeout");
                Application.Quit(6);
                enabled = false;
            }

            /// Drives Body and every nested step INLINE, so an exception in a
            /// nested step is caught here and fails the run at once — Unity's
            /// own nested-coroutine runner would swallow it and leave the run
            /// to the watchdog.
            private IEnumerator Run()
            {
                var stack = new Stack<IEnumerator>();
                stack.Push(Body());
                while (stack.Count > 0)
                {
                    object current;
                    var top = stack.Peek();
                    try
                    {
                        if (!top.MoveNext()) { stack.Pop(); continue; }
                        current = top.Current;
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"{Tag} DONE ok=false reason=exception:{ex.GetType().Name}: "
                                       + $"{ex.Message}\n{ex.StackTrace}");
                        Cleanup();
                        Application.Quit(5);
                        yield break;
                    }
                    if (current is IEnumerator nested) { stack.Push(nested); continue; }
                    yield return current;
                }
                Cleanup();
                if (!failed) Application.Quit(0);
            }

            private void Cleanup()
            {
                if (mouseAdded && mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
                if (keyboardAdded && keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            }

            private IEnumerator Body()
            {
                // ---------------- scene ----------------
                for (int i = 0; i < ReadyFrameBudget && demo == null; i++)
                {
                    demo = UnityEngine.Object.FindAnyObjectByType<LedgeMouseDemo>();
                    if (demo == null) yield return null;
                }
                if (demo == null) { Fail("no LedgeMouseDemo in the loaded scene"); yield break; }
                fight = demo.GetComponent<LedgeFightDemo>();
                for (int i = 0; i < ReadyFrameBudget && (fight == null || !fight.DemoReady); i++)
                {
                    if (fight == null) fight = demo.GetComponent<LedgeFightDemo>();
                    yield return null;
                }
                if (fight == null || !fight.DemoReady) { Fail("LedgeFightDemo never became ready"); yield break; }
                yield return null;

                controller = demo.Controller;
                cam = demo.BoardCamera;
                zoom = demo.Zoom;
                state = controller != null ? controller.State : null;
                if (state == null || cam == null || zoom == null || demo.Overlay == null)
                { Fail("no state / camera / zoom / overlay"); yield break; }
                if (cam.pixelWidth <= 1 || cam.pixelHeight <= 1 || Screen.width <= 1 || Screen.height <= 1)
                { Fail("degenerate viewport; refusing a direct-dispatch fallback"); yield break; }

                SetUpDevices();
                SetUpCapture();
                emberId = TopAt(EmberPos);
                ashwardId = TopAt(AshwardPos);
                Debug.Log($"{Tag} board: Ember Recruit {Describe(EmberPos)}, Ashward Sentinel {Describe(AshwardPos)}, "
                          + $"Cinderlink {Describe(CinderPos)}, Ashfang Brute {Describe(AshfangPos)} "
                          + $"(Screen {Screen.width}x{Screen.height})");

                yield return MovePointer(new Vector2(20f, 20f));
                Shot("v9-01-overview");

                // ============ 1. select the Sentinel: both reticule kinds ============
                string beforeSelect = StateFingerprint();
                yield return Click(ScreenOf(AshwardPos), MouseButton.Left);
                if (!demo.HasSelection || demo.SelectedId != ashwardId)
                { Fail($"could not select Ashward Sentinel: {demo.StatusLine}"); yield break; }
                LogMarkers("1. Ashward Sentinel selected");
                if (StateFingerprint() != beforeSelect) { Fail("selecting changed game state"); yield break; }

                // v10: same colour, so predicted survival ranks them —
                // Cinderlink first (the Sentinel survives), the Brute second.
                foreach (var (pos, place, cue) in new[] { (CinderPos, 1, "you survive"), (AshfangPos, 2, "both destroyed") })
                {
                    var m = MarkerAt(pos);
                    if (!m.HasValue || !m.Value.IsAttack) { Fail($"no attack reticule on {Describe(pos)}"); yield break; }
                    if (m.Value.IsTied || m.Value.PreferencePlace != place || !m.Value.Label.Contains(cue))
                    { Fail($"{Describe(pos)} is not ranked {place} with cue '{cue}': '{m.Value.Label}'"); yield break; }
                    Check();
                }
                var moveHexes = new[] { Alice(5, 6), Alice(4, 5), Alice(3, 5) };
                foreach (var pos in moveHexes)
                {
                    var m = MarkerAt(pos);
                    if (!m.HasValue || m.Value.Kind != LedgeMarkerKind.Move || m.Value.Label != "MOVE HERE")
                    { Fail($"no MOVE reticule on {Describe(pos)}"); yield break; }
                    Check();
                }
                int brackets = demo.Overlay.VisibleBracketMarkers, arrows = demo.Overlay.VisibleArrowMarkers;
                Debug.Log($"{Tag}    overlay: bracketReticules={brackets} arrowReticules={arrows} "
                          + $"visible={demo.Overlay.VisibleMarkerCount} labels=[{string.Join(" | ", demo.Overlay.VisibleLabels)}]");
                if (brackets != 2 || arrows != 3) { Fail("the overlay is not drawing 2 target + 3 move reticules"); yield break; }
                if (demo.Overlay.HiddenLabelCount != 0) { Fail($"{demo.Overlay.HiddenLabelCount} reticule label(s) found no free spot"); yield break; }
                if (!NoOcclusion("Sentinel selected, overview")) yield break;

                // Frame the seam, the two front rows and the Sentinel's move hexes.
                var framed = new[] { CinderPos, AshfangPos, EmberPos, AshwardPos, Alice(5, 6), Alice(4, 5), Alice(3, 5) };
                yield return Frame(framed);
                if (!NoOcclusion($"Sentinel selected, {zoom.MagnificationLabel}")) yield break;
                yield return MovePointer(ParkPoint());
                Shot($"v9-02-sentinel-selected-target-and-move-reticules-{zoom.Magnification:0.00}x");

                // ============ 2. why, on hover ============
                yield return HoverExpect(CinderPos, LedgeReasonKind.FightLegalEnemy, true,
                    new[] { "Can Fight Cinderlink", "Ashward Sentinel survives" });
                if (failed) yield break;
                Shot($"v9-03-hover-ranked-target-{zoom.Magnification:0.00}x");
                yield return HoverExpect(Alice(5, 6), LedgeReasonKind.MoveLegal, true,
                    new[] { "Move here", "Ashward Sentinel", "free move" });
                if (failed) yield break;
                Shot($"v9-04-hover-move-hex-{zoom.Magnification:0.00}x");

                // ============ 3. off-column Fight ============
                int executed = demo.ExecutedActionCount;
                yield return Click(ScreenOf(CinderPos), MouseButton.Right);
                var sentinel = state.GetCardState(ashwardId);
                bool cinderGone = !state.GetSpaceAt(CinderPos).IsOccupied;
                Debug.Log($"{Tag} 3. OFF-COLUMN FIGHT Ashward Sentinel (column 4) -> Cinderlink (column 3): "
                          + $"executed+{demo.ExecutedActionCount - executed} menuOpen={demo.IsMenuOpen} "
                          + $"Cinderlink destroyed={cinderGone} Sentinel counters={sentinel.Energy.DarkCount} Sentinel {LedgeFightDemo.Word(sentinel.Orientation)} "
                          + $"freeMoveUsed={sentinel.HasUsedFreeMove} status='{demo.StatusLine}'");
                // v10: the Sentinel's 2 counters destroy Cinderlink; its 1-counter hit back stays on the Sentinel.
                if (demo.ExecutedActionCount != executed + 1 || demo.IsMenuOpen || !cinderGone || sentinel.Energy.DarkCount != 1
                    || !sentinel.Orientation.IsKneeling() || sentinel.HasUsedFreeMove || sentinel.Position != AshwardPos)
                { Fail("the off-column Fight did not execute exactly once as the rules require"); yield break; }
                Check();

                // Back to the overview: every hex the next steps click is on screen.
                yield return QueueKeyPress(Key.R);
                if (!zoom.IsAtOverview) { Fail("R did not return to the overview"); yield break; }

                // ============ 4. negatives with Ember Recruit ============
                yield return Click(ScreenOf(EmberPos), MouseButton.Left);
                if (demo.SelectedId != emberId) { Fail("could not select Ember Recruit"); yield break; }
                LogMarkers("4. Ember Recruit selected");
                if (!NoOcclusion("Ember selected")) yield break;
                yield return RefusalExpect(Alice(0, 6), LedgeReasonKind.MoveNotTouching, "not one step away");
                if (failed) yield break;
                yield return RefusalExpect(AshwardPos, LedgeReasonKind.AlliedSpace, "occupied by our own card (no stacking)");
                if (failed) yield break;
                yield return RefusalExpect(Bob(2, 6), LedgeReasonKind.MoveOffBoard, "on the enemy's board");
                if (failed) yield break;

                // ============ 5. move ============
                var dest = Alice(3, 5);
                if (MarkerAt(dest)?.Kind != LedgeMarkerKind.Move) { Fail($"{Describe(dest)} is not an arrowed hex"); yield break; }
                executed = demo.ExecutedActionCount;
                yield return Click(ScreenOf(dest), MouseButton.Right);
                var ember = state.GetCardState(emberId);
                bool vacated = state.GetSpaceAt(EmberPos).Cards.IsEmpty;
                Debug.Log($"{Tag} 5. MOVE Ember Recruit {Describe(EmberPos)} -> {Describe(dest)}: "
                          + $"executed+{demo.ExecutedActionCount - executed} now at {Describe(ember.Position)} "
                          + $"oldHexEmpty={vacated} freeMoveUsed={ember.HasUsedFreeMove} "
                          + $"orientation={LedgeFightDemo.Word(ember.Orientation)} selectionAt={Describe(demo.SelectedPosition)} "
                          + $"status='{demo.StatusLine}'");
                if (demo.ExecutedActionCount != executed + 1 || ember.Position != dest || !vacated
                    || !ember.HasUsedFreeMove || !ember.Orientation.IsStandingUp())
                { Fail("the move did not execute exactly once through the rules"); yield break; }
                if (demo.SelectedPosition != dest || MarkerAt(EmberPos).HasValue)
                { Fail("selection or reticules did not follow the move"); yield break; }
                foreach (var m in demo.Markers)
                    if (m.Kind == LedgeMarkerKind.Move || m.IsAttack)
                    { Fail($"stale reticule after the move: {m}"); yield break; }
                if (demo.Overlay.VisibleArrowMarkers != 0 || demo.Overlay.VisibleBracketMarkers != 0)
                { Fail("the overlay still draws move/target reticules after the move"); yield break; }
                LogMarkers("5. after the move");
                Check();

                float t0 = Time.realtimeSinceStartup;
                float drawnOff = float.MaxValue;
                if (controller.TryGetCardView(emberId, out var view) && controller.TryGetSpaceWorldPosition(dest, out var destWorld))
                {
                    while (Time.realtimeSinceStartup - t0 < 3f)
                    {
                        drawnOff = Vector2.Distance(new Vector2(view.transform.position.x, view.transform.position.z),
                            new Vector2(destWorld.x, destWorld.z));
                        if (drawnOff < 0.01f) break;
                        yield return null;
                    }
                }
                Debug.Log($"{Tag}    card view distance from its new hex = {drawnOff:F4}");
                if (drawnOff >= 0.01f) { Fail("the card view did not arrive on its new hex"); yield break; }
                yield return Frame(new[] { CinderPos, AshfangPos, EmberPos, AshwardPos, dest, Alice(2, 5) });
                yield return HoverExpect(dest, LedgeReasonKind.OwnSpaceNoActions, false, new[] { "already used its 1 free move" });
                if (failed) yield break;
                Shot($"v9-05-after-move-{zoom.Magnification:0.00}x");
                yield return QueueKeyPress(Key.R);

                // ============ 6. limits ============
                yield return RefusalExpect(Alice(2, 5), LedgeReasonKind.MoveAlreadyUsed, "second move this turn");
                if (failed) yield break;
                yield return RefusalExpect(dest, LedgeReasonKind.OwnSpaceNoActions, "posture change after the move");
                if (failed) yield break;

                // The Sentinel only Fought, so it still holds its free move...
                yield return Click(ScreenOf(AshwardPos), MouseButton.Left);
                if (demo.SelectedId != ashwardId) { Fail("could not re-select Ashward Sentinel"); yield break; }
                var sentinelDest = Alice(5, 6);
                executed = demo.ExecutedActionCount;
                yield return Click(ScreenOf(sentinelDest), MouseButton.Right);
                sentinel = state.GetCardState(ashwardId);
                Debug.Log($"{Tag} 6. Sentinel (Fought, free move unspent) steps to {Describe(sentinelDest)}: "
                          + $"executed+{demo.ExecutedActionCount - executed} at {Describe(sentinel.Position)} "
                          + $"orientation={LedgeFightDemo.Word(sentinel.Orientation)} freeMoveUsed={sentinel.HasUsedFreeMove}");
                if (demo.ExecutedActionCount != executed + 1 || sentinel.Position != sentinelDest
                    || !sentinel.Orientation.IsKneeling() || !sentinel.HasUsedFreeMove)
                { Fail("Fight wrongly consumed the free move, or the step paid a Down"); yield break; }
                Check();
                // ...and now cannot also stand up: one free move per card per turn.
                yield return RefusalExpect(sentinelDest, LedgeReasonKind.OwnSpaceNoActions, "stand up after the move");
                if (failed) yield break;

                yield return Click(ScreenOf(sentinelDest), MouseButton.Left);   // deselect
                yield return Frame(new[] { CinderPos, AshfangPos, dest, sentinelDest, Alice(3, 6) });
                yield return MovePointer(ParkPoint());
                Shot($"v9-06-end-{zoom.Magnification:0.00}x");

                Debug.Log($"{Tag} mouse HUD:\n{demo.HudText}");
                Debug.Log($"{Tag} shots: {(shots.Count == 0 ? "NONE (no graphics device)" : string.Join(", ", shots))}");
                Debug.Log($"{Tag} route=QUEUED-INPUT-EVENTS (pointer moves, left/right/middle buttons, wheel)");
                Debug.Log($"{Tag} DONE ok=true checks={checks} executed={demo.ExecutedActionCount}");
            }

            private void Check() => checks++;

            /// A player's framing: five wheel notches over the group, then
            /// (v11) W/A/S/D until the group sits at the board area's centre.
            private IEnumerator Frame(LedgePosition[] group)
            {
                if (!zoom.IsAtOverview) yield return QueueKeyPress(Key.R);
                var c = GroupCentre(group);
                for (int i = 0; i < 5; i++) yield return Scroll(c, +1f);
                c = GroupCentre(group);
                var goal = new Vector2(LedgeHudGutter.LeftEdgePixels(Screen.width, Screen.height) * 0.5f, Screen.height * 0.5f);
                yield return LedgeSmokeKeyPan.Toward(keyboard, zoom, () => GroupCentre(group), goal, 10f, 20f,
                    msg => Debug.Log($"{Tag}    {msg}"));
                Debug.Log($"{Tag}    framed at {zoom.MagnificationLabel}: group {c:F0} -> {GroupCentre(group):F0} (goal {goal:F0})");
            }

            private Vector2 GroupCentre(LedgePosition[] group)
            {
                var c = Vector2.zero;
                foreach (var p in group) c += ScreenOfAny(p);
                return c / group.Length;
            }

            /// Somewhere on the board with no card, so no tooltip shows.
            private Vector2 ParkPoint() =>
                new(LedgeHudGutter.LeftEdgePixels(Screen.width, Screen.height) * 0.5f, 6f);

            private IEnumerator QueueKeyPress(Key key)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
            }

            // ---------------- expectations ----------------

            private IEnumerator HoverExpect(LedgePosition pos, LedgeReasonKind kind, bool legal, string[] contains)
            {
                yield return MovePointer(ScreenOf(pos));
                yield return null;
                var r = demo.HoverReason;
                var tip = demo.HoverTip;
                bool shown = tip != null && tip.IsVisible && tip.Text == r.Text;
                var options = demo.OptionsFor(pos);
                Debug.Log($"{Tag}    hover {Describe(pos)}: kind={r.Kind} legal={r.Legal} engineOptions={options.Count} "
                          + $"tipShown={shown} text=\"{r.Text.Replace("\n", " / ")}\"");
                if (!demo.HasHover || demo.HoverPosition != pos) { Fail($"the hover did not land on {Describe(pos)}"); yield break; }
                if (r.Kind != kind) { Fail($"expected {kind} at {Describe(pos)}, got {r.Kind}"); yield break; }
                if (r.Legal != legal || r.Legal != (options.Count > 0)) { Fail("the reason disagrees with the engine's option list"); yield break; }
                if (!shown) { Fail("the tooltip is not showing the reason"); yield break; }
                foreach (var c in contains)
                    if (!r.Text.Contains(c)) { Fail($"reason text lacks \"{c}\": {r.Text}"); yield break; }
                Check();
            }

            private IEnumerator RefusalExpect(LedgePosition pos, LedgeReasonKind kind, string what)
            {
                string before = StateFingerprint();
                int executed = demo.ExecutedActionCount;
                int options = demo.OptionsFor(pos).Count;
                yield return Click(ScreenOf(pos), MouseButton.Right);
                bool unchanged = before == StateFingerprint() && executed == demo.ExecutedActionCount && !demo.IsMenuOpen;
                Debug.Log($"{Tag}    NEGATIVE right-click {Describe(pos)} ({what}): options={options} "
                          + $"nothingChanged={unchanged} refusal={demo.LastRefusal.Kind} status=\"{demo.StatusLine}\"");
                if (options != 0) { Fail($"{what}: the engine offered {options} action(s)"); yield break; }
                if (!unchanged) { Fail($"{what}: a refused right-click changed something"); yield break; }
                if (demo.LastRefusal.Kind != kind || !demo.StatusLine.Contains("No legal action"))
                { Fail($"{what}: the refusal did not explain itself as {kind}: {demo.StatusLine}"); yield break; }
                Check();
            }

            private bool NoOcclusion(string when)
            {
                bool occluded = demo.Overlay.TryFindOcclusion(controller, out var detail);
                Debug.Log($"{Tag}    non-occlusion @ {when}: {(occluded ? "FAILED " + detail : "clear")} "
                          + $"(labels {demo.Overlay.VisibleLabelRects.Count})");
                if (occluded) { Fail($"{when}: a reticule covers a card: {detail}"); return false; }
                Check();
                return true;
            }

            private void LogMarkers(string when)
            {
                var sb = new StringBuilder();
                foreach (var m in demo.Markers)
                    sb.Append($"\n{Tag}      {m.Kind,-18} {Describe(m.Position),-22} \"{m.Label}\""
                              + (m.IsAttack ? $" place={m.PreferencePlace} sharedBy={m.SharedBy}" : ""));
                Debug.Log($"{Tag} {when}: {demo.Markers.Count} markers{sb}");
            }

            private LedgeBoardMarker? MarkerAt(LedgePosition pos)
            {
                foreach (var m in demo.Markers)
                    if (m.Position == pos) return m;
                return null;
            }

            // ---------------- geometry ----------------

            private LedgeCardId TopAt(LedgePosition pos)
            {
                var s = state.GetSpaceAt(pos);
                return s.Cards.IsEmpty ? default : s.Cards.Top;
            }

            private string Describe(LedgePosition pos)
            {
                var s = state.GetSpaceAt(pos);
                string who = s.Cards.IsEmpty ? "empty" : fight.DisplayNameOf(s.Cards.Top);
                return $"zone {pos.ZoneId} col {s.Column} row {s.Row} ({who})";
            }

            private Vector2 ScreenOfAny(LedgePosition pos)
            {
                if (!controller.TryGetSpaceWorldPosition(pos, out var w))
                    throw new InvalidOperationException($"no world position for {pos}");
                var sp = cam.WorldToScreenPoint(w);
                return new Vector2(sp.x, sp.y);
            }

            /// Screen point of a space that must be clickable right now, and
            /// that production picking resolves back to that very space.
            private Vector2 ScreenOf(LedgePosition pos)
            {
                var p = ScreenOfAny(pos);
                bool inRegion = p.x >= 2f && p.y >= 2f && p.x <= Screen.width - 2f && p.y <= Screen.height - 2f
                                && !demo.IsPointerOverHud(p);
                if (!inRegion) throw new InvalidOperationException($"{pos} is not in the board region ({p})");
                if (!LedgeBoardPicker.TryPick(controller, cam, p, out var picked) || picked != pos)
                    throw new InvalidOperationException($"the point {p} picks {picked}, not {pos}");
                return p;
            }

            private string StateFingerprint()
            {
                var sb = new StringBuilder();
                sb.Append(state.TurnNumber).Append('|').Append(state.TurnStep).Append('|').Append(state.ActivePlayerIndex).Append('\n');
                var ids = new List<LedgeCardId>(state.CardStates.Keys);
                ids.Sort((a, b) => a.Value.CompareTo(b.Value));
                foreach (var id in ids)
                {
                    var cs = state.CardStates[id];
                    sb.Append(id.Value).Append('@').Append(cs.Position.ZoneId).Append('/').Append(cs.Position.SpaceId)
                      .Append(' ').Append(cs.Orientation).Append(cs.HasUsedFreeMove ? " moved" : "").Append('\n');
                }
                foreach (var zone in state.Zones)
                    foreach (var sp in zone.Grid.Spaces)
                        sb.Append(sp.Cards.Count).Append(':').Append(state.DarkCountAt(new LedgePosition(zone.Index, sp.Id))).Append(',')
                          .Append(state.LightCountAt(new LedgePosition(zone.Index, sp.Id))).Append(';');
                return sb.ToString();
            }

            // ---------------- input ----------------

            private void SetUpDevices()
            {
                mouse = Mouse.current;
                if (mouse == null) { mouse = InputSystem.AddDevice<Mouse>(); mouseAdded = true; }
                mouse.MakeCurrent();
                keyboard = Keyboard.current;
                if (keyboard == null) { keyboard = InputSystem.AddDevice<Keyboard>(); keyboardAdded = true; }
                keyboard.MakeCurrent();
            }

            private IEnumerator MovePointer(Vector2 p)
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = p });
                yield return null;
                yield return null;
            }

            private IEnumerator Click(Vector2 p, MouseButton button)
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = p }.WithButton(button, true));
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = p });
                yield return null;
            }

            private IEnumerator Scroll(Vector2 p, float notches)
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = p, scroll = new Vector2(0f, notches) });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = p });
                yield return null;
            }

            // ---------------- capture ----------------

            private void SetUpCapture()
            {
                shotDir = ResolveShotDir();
                canCapture = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
                if (!canCapture)
                {
                    Debug.LogWarning($"{Tag} CAPTURE SKIPPED: no graphics device (-nographics).");
                    return;
                }
                Directory.CreateDirectory(shotDir);
                Debug.Log($"{Tag} capture dir={shotDir} size={ShotWidth}x{ShotHeight} (Screen {Screen.width}x{Screen.height})");
            }

            /// The production camera, current pose, into a 1280x720 RT. Overlay
            /// canvases (both HUDs, the hover tip, an open menu) are switched to
            /// ScreenSpaceCamera for the shot only, then restored.
            private void Shot(string name)
            {
                if (!canCapture) return;
                var canvases = new List<(Canvas c, RenderMode m, Camera wc, float pd)>();
                void Add(Canvas c)
                {
                    if (c != null && c.isActiveAndEnabled) canvases.Add((c, c.renderMode, c.worldCamera, c.planeDistance));
                }
                if (fight.Hud != null) Add(fight.Hud.Canvas);
                if (demo.Hud != null) Add(demo.Hud.Canvas);
                if (demo.HoverTip != null) Add(demo.HoverTip.Canvas);
                if (demo.Menu != null && demo.IsMenuOpen) Add(demo.Menu.Canvas);

                var rt = new RenderTexture(ShotWidth, ShotHeight, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
                var tex = new Texture2D(ShotWidth, ShotHeight, TextureFormat.RGBA32, false);
                var prevTarget = cam.targetTexture;
                var prevActive = RenderTexture.active;
                try
                {
                    cam.targetTexture = rt;
                    foreach (var c in canvases)
                    {
                        c.c.renderMode = RenderMode.ScreenSpaceCamera;
                        c.c.worldCamera = cam;
                        c.c.planeDistance = Mathf.Max(cam.nearClipPlane + 0.05f, 0.4f);
                    }
                    Canvas.ForceUpdateCanvases();
                    cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, ShotWidth, ShotHeight), 0, 0);
                    tex.Apply();
                }
                finally
                {
                    foreach (var c in canvases)
                    {
                        c.c.renderMode = c.m;
                        c.c.worldCamera = c.wc;
                        c.c.planeDistance = c.pd;
                    }
                    cam.targetTexture = prevTarget;
                    RenderTexture.active = prevActive;
                }
                string path = Path.Combine(shotDir, name + ".png").Replace('\\', '/');
                File.WriteAllBytes(path, ImageConversion.EncodeToPNG(tex));
                shots.Add(path);
                Debug.Log($"{Tag} SHOT {path} zoom={zoom.MagnificationLabel} camPos={cam.transform.position:F3} "
                          + $"tip={(demo.HoverTip != null && demo.HoverTip.IsVisible ? demo.HoverTip.ScreenRect.ToString() : "hidden")}");
                Destroy(tex);
                rt.Release();
                Destroy(rt);
            }

            private static string ResolveShotDir()
            {
                try
                {
                    var args = Environment.GetCommandLineArgs();
                    for (int i = 0; i < args.Length - 1; i++)
                        if (string.Equals(args[i], ShotOutArg, StringComparison.OrdinalIgnoreCase)
                            && !string.IsNullOrWhiteSpace(args[i + 1]))
                            return Path.GetFullPath(args[i + 1].Trim().Trim('"'));
                }
                catch (Exception)
                {
                    // default below
                }
                return Path.Combine(Application.temporaryCachePath, "ledge-v9-shots");
            }

            private void Fail(string reason)
            {
                if (failed) return;
                failed = true;
                Debug.LogError($"{Tag} DONE ok=false reason={reason}");
                Cleanup();
                Application.Quit(4);
                enabled = false;
            }
        }
    }
}
