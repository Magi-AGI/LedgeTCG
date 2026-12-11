using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Magi.LedgeTCG.Demo
{
    /// Headless verification of the v3 MOUSE path in the SHIPPED player.
    ///
    /// Completely inert unless `-ledgeMouseSmoke` is on the command line, so
    /// Lake's interactive play is untouched — no GameObject, no log, no side
    /// effect. Same gating shape as LedgeFightDemoSmoke, and the two are
    /// independent: the v2 keyboard flag still drives the v2 flow.
    ///
    /// What it proves, in the real player rather than the editor:
    ///
    ///   1. A left-click SELECTS a specific card and raises highlights.
    ///   2. Right-clicking a space with ZERO legal actions mutates nothing
    ///      (v9: our own adjacent card — an empty touching hex is a move now).
    ///   3. Right-clicking a space with EXACTLY ONE legal action executes it
    ///      once — ExecutedActionCount goes up by exactly 1, no menu opens.
    ///   4. Right-clicking a space with TWO legal actions opens a menu and
    ///      mutates nothing until a row is clicked.
    ///   5. Clicking a row executes that one action.
    ///
    /// INPUT ROUTE. It prefers REAL queued Input System mouse events at
    /// computed screen coordinates, so production bindings and camera picking
    /// choose the target. A headless player can report a degenerate viewport
    /// (no backbuffer, so Screen/camera pixel rects are unusable), in which
    /// case queued coordinates are meaningless. That case is detected up
    /// front, logged loudly as DIRECT-DISPATCH, and the run falls back to
    /// calling the component's own click handlers with the board position
    /// resolved analytically. The log always says which route ran, because
    /// "we clicked the screen" and "we called the handler" are not the same
    /// claim.
    public static class LedgeMouseSmoke
    {
        public const string Flag = "-ledgeMouseSmoke";
        private const string Tag = "[LedgeMouseSmoke]";

        /// Hard ceiling on the whole run; it must never hang a CI step.
        private const float WatchdogSeconds = 90f;
        private const int ReadyFrameBudget = 600;

        public static bool FlagPresent()
        {
            try
            {
                var args = Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length; i++)
                    if (string.Equals(args[i], Flag, StringComparison.OrdinalIgnoreCase))
                        return true;
            }
            catch (Exception)
            {
                // A platform that refuses the command line is simply not
                // running the smoke test.
            }
            return false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoAttach()
        {
            if (!FlagPresent()) return;
            var go = new GameObject("LedgeMouseSmokeDriver")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Driver>();
            Debug.Log($"{Tag} driver attached (flag {Flag} present)");
        }

        private sealed class Driver : MonoBehaviour
        {
            private Mouse mouse;
            private bool mouseWasAdded;
            private bool directDispatch;
            private float startedAt;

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

            private IEnumerator Run()
            {
                LedgeMouseDemo demo = null;
                try
                {
                    // ---- find the component ----
                    for (int i = 0; i < ReadyFrameBudget && demo == null; i++)
                    {
                        demo = UnityEngine.Object.FindFirstObjectByType<LedgeMouseDemo>();
                        if (demo == null) yield return null;
                    }
                    if (demo == null)
                    {
                        Fail("no LedgeMouseDemo in the loaded scene");
                        yield break;
                    }
                    Debug.Log($"{Tag} found LedgeMouseDemo on '{demo.gameObject.name}' "
                              + $"EnableMouse={demo.EnableMouse} ShowOverlay={demo.ShowOverlay}");

                    var fight = demo.GetComponent<LedgeFightDemo>();
                    for (int i = 0; i < ReadyFrameBudget && (fight == null || !fight.DemoReady); i++)
                    {
                        if (fight == null) fight = demo.GetComponent<LedgeFightDemo>();
                        yield return null;
                    }
                    if (fight == null || !fight.DemoReady)
                    {
                        Fail("LedgeFightDemo never became ready: "
                             + (fight != null ? fight.UnavailableReason : "component missing"));
                        yield break;
                    }

                    var controller = demo.Controller;
                    var state = controller.State;
                    var cam = demo.BoardCamera;
                    if (state == null || cam == null)
                    {
                        Fail("no game state or no camera");
                        yield break;
                    }

                    // ---- pick an input route and SAY which one ----
                    SetUpInputRoute(cam);

                    var attackerPos = LedgeFightDemo.AttackerPosition;
                    // The seam enemy in the attacker's own column: a legal
                    // Fight target (since v9 tied with the other front-row
                    // enemy; either would do for the one-option arm).
                    var attackTarget = LedgeFightDemo.SeamEnemyPosition;

                    // v9: an empty touching hex is now a legal MOVE, so the
                    // zero-option arm uses our own adjacent card instead —
                    // not a Fight target (our side), not a move (occupied).
                    var emptyNeighbour = LedgeFightDemo.OwnAllyPosition;
                    if (demo.OptionsFor(emptyNeighbour).Count != 0 && demo.HasSelection)
                    {
                        Fail("our own adjacent card unexpectedly offers an action");
                        yield break;
                    }
                    Debug.Log($"{Tag} geometry: attacker={Describe(attackerPos)} "
                              + $"attackTarget={Describe(attackTarget)} "
                              + $"zeroOptionSpace={Describe(emptyNeighbour)} (our own card)");

                    // ================= 1. LEFT-CLICK SELECTS =================
                    yield return LeftClick(demo, attackerPos);
                    if (!demo.HasSelection)
                    {
                        Fail($"left-click on {Describe(attackerPos)} did not select anything "
                             + $"(status: {demo.StatusLine})");
                        yield break;
                    }
                    string attackerName = fight.DisplayNameOf(demo.SelectedId);
                    Debug.Log($"{Tag} 1. SELECT ok -> {attackerName} at "
                              + $"{Describe(demo.SelectedPosition)}, markers={demo.Markers.Count}");
                    LogMarkers(demo);

                    int overlayCount = demo.Overlay != null ? demo.Overlay.VisibleMarkerCount : -1;
                    Debug.Log($"{Tag}    overlay visible markers={overlayCount}");

                    // ============ 2. ZERO OPTIONS -> HARMLESS NO-OP ============
                    string before = Fingerprint(state);
                    int execBefore = demo.ExecutedActionCount;
                    yield return RightClick(demo, emptyNeighbour);
                    string afterNoop = Fingerprint(state);
                    bool noopClean = before == afterNoop
                                     && demo.ExecutedActionCount == execBefore
                                     && !demo.IsMenuOpen;
                    Debug.Log($"{Tag} 2. ZERO-OPTION right-click on {Describe(emptyNeighbour)}: "
                              + $"stateUnchanged={before == afterNoop} "
                              + $"executed={demo.ExecutedActionCount} menuOpen={demo.IsMenuOpen}");
                    Debug.Log($"{Tag}    status: {demo.StatusLine}");
                    if (!noopClean)
                    {
                        Fail("a zero-option right-click mutated something");
                        yield break;
                    }

                    // ========= 3. EXACTLY ONE OPTION -> AUTO-EXECUTE =========
                    var soleOptions = demo.OptionsFor(attackTarget);
                    Debug.Log($"{Tag} 3. options for {Describe(attackTarget)} = {soleOptions.Count}");
                    for (int i = 0; i < soleOptions.Count; i++)
                        Debug.Log($"{Tag}    option[{i}] {soleOptions[i].Kind}: {soleOptions[i].Label}");
                    if (soleOptions.Count != 1)
                    {
                        Fail($"expected exactly 1 legal action on the attack target, "
                             + $"got {soleOptions.Count}");
                        yield break;
                    }

                    var orientationBefore = state.GetCardState(demo.SelectedId).Orientation;
                    var defenderBefore = state.GetSpaceAt(attackTarget).Cards.Top;
                    execBefore = demo.ExecutedActionCount;

                    yield return RightClick(demo, attackTarget);

                    var orientationAfter = state.GetCardState(demo.SelectedId).Orientation;
                    var fought = state.LastFight;
                    int executedDelta = demo.ExecutedActionCount - execBefore;

                    Debug.Log($"{Tag}    ATTACK executed: delta={executedDelta} "
                              + $"menuOpen={demo.IsMenuOpen} "
                              + $"orientation {LedgeFightDemo.Word(orientationBefore)} -> "
                              + $"{LedgeFightDemo.Word(orientationAfter)} "
                              + $"exchange: {(fought != null ? LedgeTargetReasons.DescribeExchange(fought, id => NameFor(demo, id)) : "none")}");
                    Debug.Log($"{Tag}    status: {demo.StatusLine}");

                    if (executedDelta != 1)
                    {
                        Fail($"a sole-option right-click executed {executedDelta} times, not once");
                        yield break;
                    }
                    if (demo.IsMenuOpen)
                    {
                        Fail("a sole-option right-click opened a menu instead of acting");
                        yield break;
                    }
                    // v10: one two-way exchange against the right-clicked card.
                    if (orientationAfter == orientationBefore || fought == null || fought.DefenderId != defenderBefore)
                    {
                        Fail("the attack did not change the board as the rules require");
                        yield break;
                    }

                    // ====== 4. TWO OPTIONS -> MENU, NOTHING MUTATES YET ======
                    // The attacker is now Kneeling and still holds its one
                    // free movement, so its OWN space legitimately offers both
                    // Move Up and Move Down. A real two-option case from the
                    // shipped rules, not a contrivance.
                    var moveOptions = demo.OptionsFor(attackerPos);
                    Debug.Log($"{Tag} 4. options for own space {Describe(attackerPos)} "
                              + $"= {moveOptions.Count}");
                    for (int i = 0; i < moveOptions.Count; i++)
                        Debug.Log($"{Tag}    option[{i}] {moveOptions[i].Kind}: {moveOptions[i].Label}");
                    if (moveOptions.Count < 2)
                    {
                        Fail($"expected 2+ legal actions on the attacker's own space, "
                             + $"got {moveOptions.Count}");
                        yield break;
                    }

                    before = Fingerprint(state);
                    execBefore = demo.ExecutedActionCount;
                    yield return RightClick(demo, attackerPos);

                    bool menuOpened = demo.IsMenuOpen;
                    string afterOpen = Fingerprint(state);
                    Debug.Log($"{Tag}    MENU: open={menuOpened} "
                              + $"rows={(demo.Menu != null ? demo.Menu.Options.Count : -1)} "
                              + $"stateUnchanged={before == afterOpen} "
                              + $"executed={demo.ExecutedActionCount}");
                    if (demo.Menu != null)
                    {
                        var labels = demo.Menu.OptionLabels;
                        for (int i = 0; i < labels.Count; i++)
                            Debug.Log($"{Tag}    row[{i}] {labels[i]}");
                    }
                    Debug.Log($"{Tag}    status: {demo.StatusLine}");

                    if (!menuOpened)
                    {
                        Fail("a two-option right-click did not open the menu");
                        yield break;
                    }
                    if (before != afterOpen || demo.ExecutedActionCount != execBefore)
                    {
                        Fail("opening the menu mutated state — it must be a pure query");
                        yield break;
                    }

                    // ============ 5. CLICKING A ROW EXECUTES IT ============
                    int chosen = IndexOfKind(demo.Menu, LedgeActionKind.MoveUp);
                    if (chosen < 0) chosen = 0;
                    var chosenOption = demo.Menu.Options[chosen];
                    orientationBefore = state.GetCardState(demo.SelectedId).Orientation;
                    execBefore = demo.ExecutedActionCount;

                    yield return ClickMenuRow(demo, chosen);

                    orientationAfter = state.GetCardState(demo.SelectedId).Orientation;
                    executedDelta = demo.ExecutedActionCount - execBefore;
                    Debug.Log($"{Tag} 5. CHOSE row[{chosen}] {chosenOption.Kind}: "
                              + $"delta={executedDelta} menuOpen={demo.IsMenuOpen} "
                              + $"orientation {LedgeFightDemo.Word(orientationBefore)} -> "
                              + $"{LedgeFightDemo.Word(orientationAfter)}");
                    Debug.Log($"{Tag}    status: {demo.StatusLine}");

                    if (executedDelta != 1)
                    {
                        Fail($"choosing a menu row executed {executedDelta} times, not once");
                        yield break;
                    }
                    if (demo.IsMenuOpen)
                    {
                        Fail("the menu stayed open after a choice");
                        yield break;
                    }
                    if (orientationAfter == orientationBefore)
                    {
                        Fail("the chosen movement did not change the card's orientation");
                        yield break;
                    }

                    Debug.Log($"{Tag} mouse HUD:\n{demo.BuildStatusText()}");
                    Debug.Log($"{Tag} route={(directDispatch ? "DIRECT-DISPATCH" : "QUEUED-MOUSE-EVENTS")}");
                    Debug.Log($"{Tag} DONE ok=true arms=noop+sole+menu executed="
                              + demo.ExecutedActionCount);
                    Application.Quit(0);
                }
                finally
                {
                    if (mouseWasAdded && mouse != null && mouse.added)
                        InputSystem.RemoveDevice(mouse);
                }
            }

            // ---- input routing ----

            /// Decides between queued screen events and direct dispatch, and
            /// logs the viewport facts behind that decision.
            private void SetUpInputRoute(Camera cam)
            {
                Debug.Log($"{Tag} viewport: Screen={Screen.width}x{Screen.height} "
                          + $"camPixels={cam.pixelWidth}x{cam.pixelHeight} "
                          + $"gfx={SystemInfo.graphicsDeviceType}");

                bool viewportUsable = cam.pixelWidth > 1 && cam.pixelHeight > 1
                                      && Screen.width > 1 && Screen.height > 1;
                if (!viewportUsable)
                {
                    directDispatch = true;
                    Debug.LogWarning(
                        $"{Tag} ROUTE=DIRECT-DISPATCH — the headless player reports a degenerate "
                        + "viewport, so screen coordinates are meaningless. Clicks are delivered "
                        + "by calling the component's own handlers at analytically-resolved board "
                        + "positions. This exercises selection, dispatch and execution, but NOT "
                        + "screen-space picking or device-to-binding routing.");
                    return;
                }

                var existing = Mouse.current;
                if (existing != null)
                {
                    mouse = existing;
                    mouseWasAdded = false;
                }
                else
                {
                    mouse = InputSystem.AddDevice<Mouse>();
                    mouseWasAdded = true;
                }
                mouse.MakeCurrent();
                Debug.Log($"{Tag} ROUTE=QUEUED-MOUSE-EVENTS on device '{mouse.name}' "
                          + $"(added={mouseWasAdded})");
            }

            private IEnumerator LeftClick(LedgeMouseDemo demo, LedgePosition position)
            {
                if (!demo.TryGetScreenPointFor(position, out var screenPoint))
                {
                    Debug.LogWarning($"{Tag} no screen point for {Describe(position)}; "
                                     + "using direct dispatch for this click");
                    demo.HandleLeftClick(Vector2.zero);
                    yield return null;
                    yield break;
                }
                if (directDispatch)
                {
                    demo.HandleLeftClick(screenPoint);
                    yield return null;
                    yield break;
                }
                yield return QueueClick(screenPoint, left: true);
            }

            private IEnumerator RightClick(LedgeMouseDemo demo, LedgePosition position)
            {
                if (!demo.TryGetScreenPointFor(position, out var screenPoint))
                {
                    Debug.LogWarning($"{Tag} no screen point for {Describe(position)}; "
                                     + "using direct dispatch for this click");
                    demo.HandleRightClick(Vector2.zero);
                    yield return null;
                    yield break;
                }
                if (directDispatch)
                {
                    demo.HandleRightClick(screenPoint);
                    yield return null;
                    yield break;
                }
                yield return QueueClick(screenPoint, left: false);
            }

            private IEnumerator ClickMenuRow(LedgeMouseDemo demo, int index)
            {
                if (directDispatch
                    || demo.Menu == null
                    || !demo.Menu.TryGetOptionScreenPoint(index, out var screenPoint))
                {
                    demo.ChooseMenuOption(index);
                    yield return null;
                    yield break;
                }
                yield return QueueClick(screenPoint, left: true);
            }

            /// A real press+release through the Input System at a real screen
            /// point, with a frame on each side so Update sees
            /// wasPressedThisFrame exactly once.
            private IEnumerator QueueClick(Vector2 screenPoint, bool left)
            {
                var down = new MouseState { position = screenPoint };
                down = down.WithButton(
                    left ? MouseButton.Left : MouseButton.Right, true);
                InputSystem.QueueStateEvent(mouse, down);
                yield return null;

                var up = new MouseState { position = screenPoint };
                InputSystem.QueueStateEvent(mouse, up);
                yield return null;
            }

            // ---- helpers ----

            private static int IndexOfKind(LedgeContextMenu menu, LedgeActionKind kind)
            {
                if (menu == null) return -1;
                for (int i = 0; i < menu.Options.Count; i++)
                    if (menu.Options[i].Kind == kind) return i;
                return -1;
            }

            private static void LogMarkers(LedgeMouseDemo demo)
            {
                var markers = demo.Markers;
                for (int i = 0; i < markers.Count; i++)
                    Debug.Log($"{Tag}    marker[{i}] {markers[i].Kind} "
                              + $"{Describe(markers[i].Position)} options={markers[i].OptionCount} "
                              + $"label=\"{markers[i].Label}\"");
            }

            private static string NameFor(LedgeMouseDemo demo, LedgeCardId id) =>
                demo != null && demo.Controller != null && demo.Controller.TryGetCardData(id, out var d) && d != null
                    ? d.displayName : id.ToString();

            private static string Describe(LedgePosition pos) =>
                $"zone {pos.ZoneId} space {pos.SpaceId}";

            /// Whole-match fingerprint, so a "nothing changed" claim covers
            /// everything and not just the two fields we happened to watch.
            private static string Fingerprint(LedgeGameState state)
            {
                var sb = new StringBuilder();
                sb.Append("turn=").Append(state.TurnNumber)
                  .Append(" step=").Append(state.TurnStep)
                  .Append(" active=").Append(state.ActivePlayerIndex)
                  .Append(" over=").Append(state.IsGameOver).Append('|');
                foreach (var kv in state.CardStates)
                    sb.Append('c').Append(kv.Key.Value)
                      .Append('@').Append(kv.Value.Position.ZoneId)
                      .Append('/').Append(kv.Value.Position.SpaceId)
                      .Append(':').Append(kv.Value.Orientation)
                      .Append(':').Append(kv.Value.HasUsedFreeMove ? 1 : 0).Append('|');
                for (int z = 0; z < state.Zones.Count; z++)
                {
                    var zone = state.Zones[z];
                    for (int s = 0; s < zone.Grid.Spaces.Count; s++)
                    {
                        var space = zone.Grid.Spaces[s];
                        sb.Append('s').Append(zone.Index).Append('/').Append(s)
                          .Append(":d").Append(state.DarkCountAt(new LedgePosition(zone.Index, s)))
                          .Append(":l").Append(state.LightCountAt(new LedgePosition(zone.Index, s)))
                          .Append(":n").Append(space.Cards.Count).Append('|');
                    }
                }
                return sb.ToString();
            }

            private static void Fail(string reason)
            {
                Debug.LogError($"{Tag} DONE ok=false reason={reason}");
                Application.Quit(4);
            }
        }
    }
}
