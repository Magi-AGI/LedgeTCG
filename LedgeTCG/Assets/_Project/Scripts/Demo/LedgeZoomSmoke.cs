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
    /// Headless verification of the v5 ZOOM + BLACK TEXT slice in the SHIPPED
    /// player.
    ///
    /// Completely inert unless `-ledgeZoomSmoke` is on the command line — no
    /// GameObject, no log, no side effect — so Lake's interactive play is
    /// untouched. Independent of the v2 keyboard and v3 mouse smoke flags.
    ///
    /// EVERY INPUT IS A REAL QUEUED INPUT SYSTEM EVENT at a game-screen
    /// coordinate: wheel notches, clicks, the R key and middle clicks. The
    /// zoom handler is private and is never called; production bindings read
    /// the device and production camera picking chooses every target. There
    /// is deliberately NO direct-dispatch fallback: a degenerate viewport is
    /// a failed run, not a weaker pass.
    ///
    /// What it proves:
    ///   A. Card-name text on the light faces resolves to BLACK in both zones.
    ///   B. A wheel notch over the HUD gutter does not zoom the board.
    ///   C. A zoom-in + zoom-out cycle changes NOTHING but the camera: turn,
    ///      selection, the armed Fight target and every counter are
    ///      fingerprinted before and after, and the camera returns to the
    ///      exact overview pose.
    ///   D. Zoom in on an actual card, SELECT it and TARGET a Fight at that
    ///      zoom level (and the names stay black while selected).
    ///   E. The magnification clamps at LedgeBoardZoom.MaxMagnification.
    ///   F. R returns to the exact overview without touching state, and a
    ///      further legal action still works at the overview.
    ///   G. (v8) A plain middle click — press and release, no drag — neither
    ///      resets nor changes anything: the middle button now pans, and R is
    ///      the only reset. (v5-v7 asserted wheel-click reset here.)
    ///
    /// With a real graphics device (run WITHOUT -nographics) it also writes
    /// 1280x720 PNGs of the production camera into `-ledgeZoomShotOut <dir>`
    /// and counts dark text pixels on the card faces in those frames. Under
    /// -nographics the capture is skipped and SAYS so; colour and legibility
    /// are then unproven by pixels.
    public static class LedgeZoomSmoke
    {
        public const string Flag = "-ledgeZoomSmoke";
        public const string ShotOutArg = "-ledgeZoomShotOut";
        private const string Tag = "[LedgeZoomSmoke]";

        private const float WatchdogSeconds = 120f;
        private const int ReadyFrameBudget = 600;
        private const int ShotWidth = 1280;
        private const int ShotHeight = 720;

        /// Wheel notches used for the "normal play" close-up: 1.25^5 = 3.05x.
        private const int PlayZoomNotches = 5;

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
                // No command line means no smoke run.
            }
            return false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoAttach()
        {
            if (!FlagPresent()) return;
            var go = new GameObject("LedgeZoomSmokeDriver") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Driver>();
            Debug.Log($"{Tag} driver attached (flag {Flag} present)");
        }

        private sealed class Driver : MonoBehaviour
        {
            private Mouse mouse;
            private Keyboard keyboard;
            private bool mouseAdded;
            private bool keyboardAdded;
            private float startedAt;
            private string shotDir;
            private bool canCapture;
            private readonly List<string> shots = new();

            private LedgeMouseDemo demo;
            private LedgeFightDemo fight;
            private LedgeBoardZoom zoom;
            private LedgeMatchController controller;
            private Camera cam;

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
                bool finished = false;
                IEnumerator body = Body();
                while (true)
                {
                    object current;
                    try
                    {
                        if (!body.MoveNext()) { finished = true; break; }
                        current = body.Current;
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"{Tag} DONE ok=false reason=exception:{ex.GetType().Name}: "
                                       + $"{ex.Message}\n{ex.StackTrace}");
                        Cleanup();
                        Application.Quit(5);
                        yield break;
                    }
                    yield return current;
                }
                if (finished) Cleanup();
            }

            private void Cleanup()
            {
                if (mouseAdded && mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
                if (keyboardAdded && keyboard != null && keyboard.added)
                    InputSystem.RemoveDevice(keyboard);
            }

            private IEnumerator Body()
            {
                // ---------------- find the scene ----------------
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
                if (fight == null || !fight.DemoReady)
                {
                    Fail("LedgeFightDemo never became ready: "
                         + (fight != null ? fight.UnavailableReason : "component missing"));
                    yield break;
                }
                yield return null; // let every Start run

                controller = demo.Controller;
                cam = demo.BoardCamera;
                zoom = demo.Zoom;
                var state = controller != null ? controller.State : null;
                if (state == null || cam == null) { Fail("no game state or no camera"); yield break; }
                if (zoom == null || !zoom.IsBound) { Fail("LedgeBoardZoom is missing or unbound"); yield break; }

                Debug.Log($"{Tag} viewport: Screen={Screen.width}x{Screen.height} "
                          + $"camPixels={cam.pixelWidth}x{cam.pixelHeight} "
                          + $"gfx={SystemInfo.graphicsDeviceType} focused={Application.isFocused} "
                          + $"batch={Application.isBatchMode}");
                Debug.Log($"{Tag} zoom: home pos={zoom.HomePosition:F3} "
                          + $"euler={zoom.HomeRotation.eulerAngles:F1} fov={cam.fieldOfView:F1} "
                          + $"bounds=[{LedgeBoardZoom.MinMagnification}x..{LedgeBoardZoom.MaxMagnification}x] "
                          + $"step={LedgeBoardZoom.StepFactor} "
                          + $"gutterLeft={LedgeHudGutter.LeftEdgePixels(Screen.width, Screen.height):F1}px");

                if (cam.pixelWidth <= 1 || cam.pixelHeight <= 1 || Screen.width <= 1 || Screen.height <= 1)
                {
                    Fail("degenerate viewport — queued screen input would be meaningless and this "
                         + "smoke refuses to fall back to direct dispatch");
                    yield break;
                }

                SetUpDevices();
                SetUpCapture();

                var attackerPos = LedgeFightDemo.AttackerPosition;
                // v6: the ONE legal Fight target is the same-column seam
                // seat across the join. The adjacent same-zone card is ours
                // and the enemy's second card is off-seam, so both are only
                // ever looked at here, never fought.
                var seamPos = LedgeFightDemo.SeamEnemyPosition;
                var ownAllyPos = LedgeFightDemo.OwnAllyPosition;
                var offSeamPos = LedgeFightDemo.OffSeamEnemyPosition;
                var attackerId = state.GetSpaceAt(attackerPos).Cards.Top;

                // Park the pointer somewhere neutral on the board first.
                yield return MovePointer(ScreenPointOf(attackerPos));

                // ====== A. BLACK TEXT on light faces, both zones ======
                if (!CheckCardLabels(state, "A. overview/unselected")) yield break;
                yield return null;
                Shot("v6-01-overview-1.0x", new[] { attackerPos, ownAllyPos, seamPos, offSeamPos });

                // ====== B. a wheel notch over the HUD does not zoom ======
                var hudPoint = new Vector2(Screen.width - 60f, Screen.height * 0.5f);
                int blockedBefore = zoom.BlockedScrolls;
                yield return QueueScroll(hudPoint, +1f);
                bool hudIgnored = !zoom.IsZoomed && PoseIsHome() && zoom.BlockedScrolls == blockedBefore + 1;
                Debug.Log($"{Tag} B. scroll over HUD at {hudPoint}: magnification={zoom.MagnificationLabel} "
                          + $"poseIsHome={PoseIsHome()} blocked={zoom.BlockedScrolls - blockedBefore} "
                          + $"note='{zoom.LastEvent}'");
                if (!hudIgnored) { Fail("a wheel notch over the HUD zoomed the board"); yield break; }

                // ====== C. a zoom cycle changes nothing but the camera ======
                yield return QueueClick(ScreenPointOf(attackerPos), MouseButton.Left);
                if (!demo.HasSelection || !demo.SelectedId.Equals(attackerId))
                {
                    Fail($"overview left-click did not select the attacker (status: {demo.StatusLine})");
                    yield break;
                }
                yield return QueueKey(Key.F);
                yield return QueueKey(Key.Tab);
                if (!fight.IsSelectionOpen) { Fail("F did not open the keyboard target list"); yield break; }

                string before = Fingerprint(state);
                Debug.Log($"{Tag} C. fingerprint BEFORE zoom cycle:\n{before}");

                var anchor = ScreenPointOf(attackerPos);
                for (int i = 1; i <= 4; i++)
                {
                    yield return QueueScroll(anchor, +1f);
                    float expected = Mathf.Pow(LedgeBoardZoom.StepFactor, i);
                    bool stillUnderCursor = LedgeBoardPicker.TryPick(controller, cam, anchor, out var picked)
                                            && picked == attackerPos;
                    Debug.Log($"{Tag}    notch +{i}: magnification={zoom.Magnification:F4} "
                              + $"(expected {expected:F4}) camPos={cam.transform.position:F3} "
                              + $"attackerStillUnderCursor={stillUnderCursor}");
                    if (Mathf.Abs(zoom.Magnification - expected) > 1e-3f)
                    {
                        Fail($"notch {i} produced {zoom.Magnification} not {expected}");
                        yield break;
                    }
                    if (!stillUnderCursor)
                    {
                        Fail("zooming in moved the card out from under the cursor");
                        yield break;
                    }
                    if (Quaternion.Angle(cam.transform.rotation, zoom.HomeRotation) > 1e-3f)
                    {
                        Fail("zoom rotated the camera");
                        yield break;
                    }
                }
                for (int guard = 0; guard < 20 && zoom.IsZoomed; guard++)
                    yield return QueueScroll(anchor, -1f);

                string after = Fingerprint(state);
                bool sameState = before == after;
                Debug.Log($"{Tag} C. zoom cycle: in={zoom.ZoomInSteps} out={zoom.ZoomOutSteps} "
                          + $"back at {zoom.MagnificationLabel} poseIsHome={PoseIsHome()} "
                          + $"stateIdentical={sameState}");
                if (!PoseIsHome()) { Fail("zooming back out did not return to the exact overview pose"); yield break; }
                if (!sameState)
                {
                    Fail("a zoom-in + zoom-out cycle changed game/selection/target state:\n" + after);
                    yield break;
                }

                // ====== D. zoom in on a card, select + target AT that zoom ======
                yield return QueueClick(ScreenPointOf(attackerPos), MouseButton.Left); // re-click deselects
                if (demo.HasSelection) { Fail("re-clicking the selected attacker did not deselect"); yield break; }

                anchor = ScreenPointOf(attackerPos);
                for (int i = 0; i < PlayZoomNotches; i++) yield return QueueScroll(anchor, +1f);
                float playZoom = zoom.Magnification;
                Debug.Log($"{Tag} D. zoomed to {zoom.MagnificationLabel} at the attacker "
                          + $"({PlayZoomNotches} wheel notches)");
                if (playZoom < 2.5f) { Fail($"play zoom only reached {playZoom}"); yield break; }

                var attackerPoint = ScreenPointOf(attackerPos);
                var targetPoint = ScreenPointOf(seamPos);
                Debug.Log($"{Tag}    at {zoom.MagnificationLabel}: attacker@{attackerPoint} target@{targetPoint} "
                          + $"cardPx={CardPixelHeight(attackerPos):F0}");
                if (!InBoardRegion(attackerPoint) || !InBoardRegion(targetPoint))
                {
                    Fail("at the play zoom the attacker or its target is off-screen or under the HUD");
                    yield break;
                }

                yield return QueueClick(attackerPoint, MouseButton.Left);
                if (!demo.HasSelection || !demo.SelectedId.Equals(attackerId))
                {
                    Fail($"left-click at {zoom.MagnificationLabel} did not select the attacker "
                         + $"(status: {demo.StatusLine})");
                    yield break;
                }
                Debug.Log($"{Tag}    SELECTED at {zoom.MagnificationLabel}: {fight.DisplayNameOf(demo.SelectedId)} "
                          + $"markers={demo.Markers.Count} status='{demo.StatusLine}'");
                if (!CheckCardLabels(state, $"D. selected at {zoom.MagnificationLabel}")) yield break;
                yield return null;
                Shot($"v6-02-zoom-{zoom.Magnification:0.00}x-selected", new[] { attackerPos, seamPos });

                var orientBefore = state.GetCardState(attackerId).Orientation;
                var seamCard = state.GetSpaceAt(seamPos).Cards.Top;
                int execBefore = demo.ExecutedActionCount;
                float zoomBeforeClick = zoom.Magnification;
                yield return QueueClick(targetPoint, MouseButton.Right);
                int executed = demo.ExecutedActionCount - execBefore;
                var orientAfter = state.GetCardState(attackerId).Orientation;
                var exchange = state.LastFight;
                Debug.Log($"{Tag}    TARGETED at {zoom.MagnificationLabel}: executed={executed} "
                          + $"{LedgeFightDemo.Word(orientBefore)} -> {LedgeFightDemo.Word(orientAfter)} "
                          + $"defenderDestroyed={exchange?.DefenderDestroyed} attackerCounters={state.GetCardState(attackerId).Energy.DarkCount} "
                          + $"status='{demo.StatusLine}'");
                // v10: one two-way exchange: Ember's 2 counters destroy Cinderlink,
                // whose 1-counter hit back lands on Ember.
                if (executed != 1 || orientAfter == orientBefore || exchange == null
                    || !exchange.DefenderId.Equals(seamCard) || !exchange.AttackerId.Equals(attackerId))
                {
                    Fail("a right-click Fight at the zoomed level did not execute exactly once");
                    yield break;
                }
                if (Mathf.Abs(zoom.Magnification - zoomBeforeClick) > 1e-5f)
                {
                    Fail("a board click changed the zoom");
                    yield break;
                }
                yield return null; // let the views settle (energy glyph, tween)
                yield return WaitSeconds(0.4f);
                if (!CheckCardLabels(state, $"D. after Fight at {zoom.MagnificationLabel}")) yield break;
                // v10: Cinderlink was destroyed (its counters went with it); the
                // hit back sits on Ember Recruit as real board-game counter discs.
                if (!CheckEnergyGlyph(seamPos)) yield break;
                if (!CheckEnergyGlyph(attackerPos)) yield break;
                Shot($"v6-03-zoom-{zoom.Magnification:0.00}x-after-fight", new[] { attackerPos, seamPos });

                // ====== E. the magnification clamps at the max ======
                // The cross-zone card sits on the TOP edge of the overview.
                // Zoom-to-cursor keeps the hovered point fixed, so a player
                // reading an edge card hovers its upper part and the card
                // grows down into view; the pointer then stays put, exactly
                // as a hand resting on the wheel would.
                yield return QueueKey(Key.R);
                // v10: the seam card was destroyed above, so the far-card steps
                // use the surviving enemy, Ashfang Brute.
                var farPos = LedgeFightDemo.OffSeamEnemyPosition;
                var farPoint = ScreenPointOfOffset(farPos, LedgeCardView.HeightUnits * 0.30f);
                for (int guard = 0; guard < 20 && zoom.Magnification < LedgeBoardZoom.MaxMagnification - 1e-4f; guard++)
                    yield return QueueScroll(farPoint, +1f);
                float atMax = zoom.Magnification;
                yield return QueueScroll(farPoint, +1f);
                Debug.Log($"{Tag} E. zoom at far card: {atMax:F4} then one more notch -> {zoom.Magnification:F4} "
                          + $"(max {LedgeBoardZoom.MaxMagnification}) note='{zoom.LastEvent}' "
                          + $"cardPx={CardPixelHeight(farPos):F0}");
                if (Mathf.Abs(atMax - LedgeBoardZoom.MaxMagnification) > 1e-4f
                    || Mathf.Abs(zoom.Magnification - LedgeBoardZoom.MaxMagnification) > 1e-4f)
                {
                    Fail("the zoom did not clamp at MaxMagnification");
                    yield break;
                }
                if (!CheckCardLabels(state, "E. max zoom")) yield break;
                Shot($"v6-04-zoom-{zoom.Magnification:0.00}x-max-far-card", new[] { farPos });

                // Picking at the close-up end: a real click on the far card
                // selects exactly that card (selecting is a pure query, so
                // selecting Bob's card is allowed and acts on nothing).
                var crossId = state.GetSpaceAt(farPos).Cards.Top;
                yield return QueueClick(farPoint, MouseButton.Left);
                Debug.Log($"{Tag}    click at {zoom.MagnificationLabel} on {farPoint}: selected="
                          + $"{(demo.HasSelection ? fight.DisplayNameOf(demo.SelectedId) : "none")} "
                          + $"status='{demo.StatusLine}'");
                if (!demo.HasSelection || !demo.SelectedId.Equals(crossId))
                {
                    Fail("a click at max zoom did not select the card under the cursor");
                    yield break;
                }

                // ====== F. R returns home; a further legal action still works ======
                string preReset = Fingerprint(state);
                int resetsBefore = zoom.ResetCount;
                yield return QueueKey(Key.R);
                string postReset = Fingerprint(state);
                Debug.Log($"{Tag} F. R: magnification={zoom.MagnificationLabel} poseIsHome={PoseIsHome()} "
                          + $"resets={zoom.ResetCount - resetsBefore} stateIdentical={preReset == postReset}");
                if (!PoseIsHome() || zoom.ResetCount != resetsBefore + 1)
                {
                    Fail("R did not return to the exact overview pose");
                    yield break;
                }
                if (preReset != postReset) { Fail("R changed game/selection/target state"); yield break; }
                if (!demo.HasSelection || !demo.SelectedId.Equals(crossId))
                {
                    Fail("the selection did not survive the zoom reset");
                    yield break;
                }

                // Re-select the attacker at the overview for the next action.
                yield return QueueClick(ScreenPointOf(attackerPos), MouseButton.Left);
                if (!demo.HasSelection || !demo.SelectedId.Equals(attackerId))
                {
                    Fail("could not re-select the attacker at the overview");
                    yield break;
                }
                // v10: the seam card is gone, so the further action is Ember
                // Recruit's free-move step into the hex behind it — and its
                // counter must travel with it (energy belongs to the card).
                var behind = new LedgePosition(attackerPos.ZoneId, attackerPos.SpaceId - LedgeFightDemo.ZoneWidth);
                int countersBefore = state.GetCardState(attackerId).Energy.DarkCount;
                execBefore = demo.ExecutedActionCount;
                yield return QueueClick(ScreenPointOf(behind), MouseButton.Right);
                executed = demo.ExecutedActionCount - execBefore;
                var movedTo = state.GetCardState(attackerId).Position;
                int countersAfter = state.GetCardState(attackerId).Energy.DarkCount;
                Debug.Log($"{Tag}    FURTHER ACTION at overview: executed={executed} stepped to "
                          + $"zone {movedTo.ZoneId} space {movedTo.SpaceId} countersOnCard {countersBefore} -> {countersAfter} "
                          + $"oldHex={state.DarkCountAt(attackerPos)} newHex={state.DarkCountAt(behind)} "
                          + $"status='{demo.StatusLine}'");
                if (executed != 1 || movedTo != behind || countersAfter != countersBefore
                    || state.DarkCountAt(behind) != countersBefore || state.DarkCountAt(attackerPos) != 0)
                {
                    Fail("a further legal action at the overview did not execute, or the counter did not travel");
                    yield break;
                }
                yield return WaitSeconds(0.4f);
                if (!CheckEnergyGlyph(behind)) yield break;
                attackerPos = behind;

                // ====== G. (v8) a middle click no longer resets; R does ======
                anchor = ScreenPointOf(attackerPos);
                yield return QueueScroll(anchor, +1f);
                yield return QueueScroll(anchor, +1f);
                float beforeMiddle = zoom.Magnification;
                var camBefore = cam.transform.position;
                string preMiddle = Fingerprint(state);
                yield return QueueClick(hudPoint, MouseButton.Middle);
                yield return QueueClick(ScreenPointOf(attackerPos), MouseButton.Middle);
                bool middleInert = Mathf.Abs(zoom.Magnification - beforeMiddle) < 1e-5f && zoom.IsZoomed
                                   && (cam.transform.position - camBefore).sqrMagnitude < 1e-10f
                                   && Fingerprint(state) == preMiddle;
                yield return QueueKey(Key.R);
                bool rReset = PoseIsHome() && !zoom.IsZoomed;
                Debug.Log($"{Tag} G. middle clicks (HUD + board) left the view and state alone={middleInert} "
                          + $"(stayed {beforeMiddle:F3}x); R reset={rReset}");
                if (!middleInert) { Fail("a plain middle click changed the view or the state"); yield break; }
                if (!rReset) { Fail("R did not reset the view"); yield break; }

                // ====== HUD hint present, compact ======
                yield return null;
                string mouseHud = demo.HudText;
                bool hintShown = mouseHud.Contains(LedgeBoardZoom.ControlHint) && mouseHud.Contains("ZOOM 1.0x");
                Debug.Log($"{Tag} mouse HUD:\n{mouseHud}");
                Debug.Log($"{Tag} keyboard HUD:\n{fight.HudText}");
                if (!hintShown) { Fail("the compact zoom hint is missing from the mouse HUD"); yield break; }

                Debug.Log($"{Tag} shots: {(shots.Count == 0 ? "NONE (no graphics device)" : string.Join(", ", shots))}");
                Debug.Log($"{Tag} route=QUEUED-INPUT-EVENTS (scroll, left/right/middle click, R/F/Tab keys)");
                Debug.Log($"{Tag} DONE ok=true zoomIn={zoom.ZoomInSteps} zoomOut={zoom.ZoomOutSteps} "
                          + $"resets={zoom.ResetCount} blocked={zoom.BlockedScrolls} "
                          + $"executed={demo.ExecutedActionCount}");
                Cleanup();
                Application.Quit(0);
            }

            // ---------------- checks ----------------

            /// Every seated card's name label must be black on its light face.
            /// Reads the RESOLVED colour off the live TextMeshPro in the
            /// running player.
            private bool CheckCardLabels(LedgeGameState state, string when)
            {
                bool ok = true;
                foreach (var kv in state.CardStates)
                {
                    var id = kv.Key;
                    var cs = kv.Value;
                    if (!controller.TryGetCardView(id, out var view) || view == null)
                    {
                        Fail($"{when}: card {id.Value} has no view");
                        return false;
                    }
                    var label = view.NameLabel;
                    if (label == null)
                    {
                        // Since v6/v7 a card with an Archive face renders that
                        // face (LedgeCardFaceRenderer) and has no fallback TMP
                        // name label, so the v5 black-label contract does not
                        // apply; the face's own text colours are the Archive
                        // design's. What must still hold is that a face exists
                        // and reads left-to-right from the camera.
                        // Posture matters: a Kneeling card is turned 90 degrees and a
                        // Confused one 180 (the orientation ladder), so only a
                        // Standing card must read upright; every face-up card must
                        // at least face the camera, never mirrored.
                        var face = view.transform.Find("FaceCanvas");
                        bool faceUp = cs.Orientation.IsFaceUp();
                        bool facesCamera = face != null && Vector3.Dot(face.forward, cam.transform.forward) > 0f;
                        bool upright = cs.Orientation == LedgeOrientation.FaceUpUpright;
                        bool readable = !faceUp
                                        || (facesCamera && (!upright || LedgeWorldTextOrientation.ReadsCorrectlyFrom(face, cam)));
                        Debug.Log($"{Tag} {when}: card {id.Value} zone {cs.Position.ZoneId} space "
                                  + $"{cs.Position.SpaceId} renders its Archive face (no fallback label); "
                                  + $"posture={LedgeFightDemo.Word(cs.Orientation)} facesCamera={facesCamera} "
                                  + $"readsAsPostureExpects={readable}");
                        if (!readable)
                        {
                            Fail($"{when}: card {id.Value} has neither a fallback label nor a readable face");
                            return false;
                        }
                        continue;
                    }
                    Color32 c = label.color;
                    float lum = LedgeCardView.RelativeLuminance(view.FaceColor);
                    bool lightFace = lum > LedgeCardView.BlackTextLuminanceThreshold;
                    bool black = label.color == Color.black;
                    Debug.Log($"{Tag} {when}: '{label.text}' zone {cs.Position.ZoneId} space "
                              + $"{cs.Position.SpaceId} owner={cs.OwnerIndex} face=#{ColorUtility.ToHtmlStringRGB(view.FaceColor)} "
                              + $"(L={lum:F3}) label.color=rgba({c.r},{c.g},{c.b},{c.a}) "
                              + $"fontSize={label.fontSize:F2} black={black}");
                    if (lightFace && !black) ok = false;
                }
                if (!ok) Fail($"{when}: a light-faced card's name is not black");
                return ok;
            }

            /// v10: energy is drawn as the Ledge board game's own counter discs
            /// ON THE CARD (LedgeCardCounterView), not as a text glyph. Checks
            /// that the card at `pos` shows them with the real sprites.
            private bool CheckEnergyGlyph(LedgePosition pos)
            {
                var state = controller.State;
                if (!state.TryGetTopCard(pos, out var card))
                {
                    Debug.Log($"{Tag}    no card left on zone {pos.ZoneId} space {pos.SpaceId} "
                              + "(destroyed by the Fight) — its counters left with it");
                    return true;
                }
                if (!controller.TryGetCardView(card.Id, out var view) || view == null || view.Counters == null)
                {
                    Fail($"no counter view on the card at zone {pos.ZoneId} space {pos.SpaceId}");
                    return false;
                }
                var counters = view.Counters;
                int expected = card.Energy.DarkCount + card.Energy.LightCount;
                int drawn = counters.DarkDiscs + counters.LightDiscs;
                bool realSprites = true;
                foreach (var disc in counters.ActiveDiscs)
                    if (disc.sprite != Magi.LedgeBoardGame.Board.LedgeSpriteFactory.Counter) realSprites = false;
                Debug.Log($"{Tag}    counters on zone {pos.ZoneId} space {pos.SpaceId}: dark={counters.DarkCount} "
                          + $"light={counters.LightCount} discs={drawn} showing={counters.IsShowing} "
                          + $"boardGameSprites={realSprites}");
                if (expected > 0 && (!counters.IsShowing || drawn != System.Math.Min(expected, LedgeCardCounterView.MaxDiscs)))
                { Fail("the card's counters are not drawn as discs"); return false; }
                if (!realSprites) { Fail("a counter disc is not the board game's Counter sprite"); return false; }
                return true;
            }

            private bool PoseIsHome() =>
                (cam.transform.position - zoom.HomePosition).sqrMagnitude < 1e-10f
                && Quaternion.Angle(cam.transform.rotation, zoom.HomeRotation) < 1e-4f
                && !zoom.IsZoomed;

            private bool InBoardRegion(Vector2 p) =>
                p.x >= 0f && p.y >= 0f && p.x <= Screen.width && p.y <= Screen.height
                && !demo.IsPointerOverHud(p);

            private Vector2 ScreenPointOf(LedgePosition pos)
            {
                if (!demo.TryGetScreenPointFor(pos, out var p))
                    throw new InvalidOperationException($"no screen point for zone {pos.ZoneId} space {pos.SpaceId}");
                return p;
            }

            /// Screen point of a spot `dz` world units up-board (screen-up)
            /// from a space's centre.
            private Vector2 ScreenPointOfOffset(LedgePosition pos, float dz)
            {
                if (!controller.TryGetSpaceWorldPosition(pos, out var world))
                    throw new InvalidOperationException($"no world position for zone {pos.ZoneId} space {pos.SpaceId}");
                var sp = cam.WorldToScreenPoint(world + new Vector3(0f, 0f, dz));
                return new Vector2(sp.x, sp.y);
            }

            private float CardPixelHeight(LedgePosition pos)
            {
                if (!controller.TryGetSpaceWorldPosition(pos, out var world)) return 0f;
                var top = cam.WorldToScreenPoint(world + new Vector3(0f, 0f, LedgeCardView.HeightUnits * 0.5f));
                var bottom = cam.WorldToScreenPoint(world - new Vector3(0f, 0f, LedgeCardView.HeightUnits * 0.5f));
                return Mathf.Abs(top.y - bottom.y);
            }

            /// Whole-match + UI-selection fingerprint: turn, every card,
            /// every space's counters, the mouse selection and markers, the
            /// keyboard path's open list and armed target, and the executed
            /// action count. The camera is deliberately NOT in it.
            private string Fingerprint(LedgeGameState state)
            {
                var sb = new StringBuilder();
                sb.Append("turn=").Append(state.TurnNumber).Append(" step=").Append(state.TurnStep)
                  .Append(" active=").Append(state.ActivePlayerIndex).Append(" over=").Append(state.IsGameOver)
                  .Append('\n');
                var ids = new List<LedgeCardId>(state.CardStates.Keys);
                ids.Sort((a, b) => a.Value.CompareTo(b.Value));
                foreach (var id in ids)
                {
                    var cs = state.CardStates[id];
                    sb.Append("card ").Append(id.Value).Append(" @").Append(cs.Position.ZoneId).Append('/')
                      .Append(cs.Position.SpaceId).Append(' ').Append(cs.Orientation)
                      .Append(" moved=").Append(cs.HasUsedFreeMove).Append('\n');
                }
                int nonEmpty = 0;
                foreach (var zone in state.Zones)
                    for (int s = 0; s < zone.Grid.Spaces.Count; s++)
                    {
                        var sp = zone.Grid.Spaces[s];
                        var spPos = new LedgePosition(zone.Index, s);
                        int spDark = state.DarkCountAt(spPos), spLight = state.LightCountAt(spPos);
                        sb.Append(spDark).Append(',').Append(spLight).Append(',')
                          .Append(sp.Cards.Count).Append(';');
                        if (spDark + spLight > 0) nonEmpty++;
                    }
                sb.Append("\nspacesWithEnergy=").Append(nonEmpty).Append('\n');
                sb.Append("mouse: selected=").Append(demo.HasSelection);
                if (demo.HasSelection)
                    sb.Append(" id=").Append(demo.SelectedId.Value).Append(" @")
                      .Append(demo.SelectedPosition.ZoneId).Append('/').Append(demo.SelectedPosition.SpaceId);
                sb.Append(" menu=").Append(demo.IsMenuOpen).Append(" executed=").Append(demo.ExecutedActionCount)
                  .Append(" markers=");
                foreach (var m in demo.Markers) sb.Append(m.ToString()).Append(' ');
                sb.Append('\n');
                sb.Append("keyboard: open=").Append(fight.IsSelectionOpen)
                  .Append(" highlight=").Append(fight.HighlightedIndex);
                if (fight.TryGetHighlightedTarget(out var armed))
                    sb.Append(" armed=").Append(armed.ZoneId).Append('/').Append(armed.SpaceId);
                sb.Append(" candidates=");
                foreach (var c in fight.Candidates) sb.Append(c.Position.ZoneId).Append('/').Append(c.Position.SpaceId).Append(' ');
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
                var settings = InputSystem.settings;
                Debug.Log($"{Tag} devices: mouse='{mouse.name}' (added={mouseAdded}) "
                          + $"keyboard='{keyboard.name}' (added={keyboardAdded}) "
                          + $"scrollDeltaBehavior={settings.scrollDeltaBehavior} "
                          + $"backgroundBehavior={settings.backgroundBehavior}");
            }

            private IEnumerator MovePointer(Vector2 p)
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = p });
                yield return null;
            }

            /// One wheel notch through the device, at a game-screen point.
            /// The scroll delta resets on the next input update by itself; the
            /// second event only keeps the pointer parked.
            private IEnumerator QueueScroll(Vector2 p, float notches)
            {
                InputSystem.QueueStateEvent(mouse,
                    new MouseState { position = p, scroll = new Vector2(0f, notches) });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = p });
                yield return null;
            }

            private IEnumerator QueueClick(Vector2 p, MouseButton button)
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = p }.WithButton(button, true));
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = p });
                yield return null;
            }

            private IEnumerator QueueKey(Key key)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
            }

            private static IEnumerator WaitSeconds(float seconds)
            {
                float until = Time.realtimeSinceStartup + seconds;
                while (Time.realtimeSinceStartup < until) yield return null;
            }

            // ---------------- capture ----------------

            private void SetUpCapture()
            {
                shotDir = ResolveShotDir();
                canCapture = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
                if (!canCapture)
                {
                    Debug.LogWarning($"{Tag} CAPTURE SKIPPED: no graphics device (-nographics). "
                                     + "Colour and legibility are NOT pixel-verified in this run.");
                    return;
                }
                Directory.CreateDirectory(shotDir);
                Debug.Log($"{Tag} capture dir={shotDir} size={ShotWidth}x{ShotHeight} "
                          + $"(Screen {Screen.width}x{Screen.height})");
                if (Screen.width != ShotWidth || Screen.height != ShotHeight)
                    Debug.LogWarning($"{Tag} CAPTURE NOTE: Screen is {Screen.width}x{Screen.height}, "
                                     + $"not {ShotWidth}x{ShotHeight}; the framing in the PNGs will differ "
                                     + "from what this run's input saw.");
            }

            /// Renders the PRODUCTION camera, in its current zoom pose, into a
            /// 1280x720 RenderTexture and writes a PNG. The HUD canvases are
            /// ScreenSpaceOverlay in play, which an offscreen camera render
            /// cannot see, so for the shot only they are switched to
            /// ScreenSpaceCamera on this camera and restored straight after
            /// (the same documented caveat as LedgeFightDemoV4Shots). No flip.
            private void Shot(string name, LedgePosition[] faces)
            {
                if (!canCapture) return;
                var canvases = new List<(Canvas canvas, RenderMode mode, Camera worldCamera, float plane)>();
                void Add(Canvas c)
                {
                    if (c != null && c.isActiveAndEnabled)
                        canvases.Add((c, c.renderMode, c.worldCamera, c.planeDistance));
                }
                if (fight.Hud != null) Add(fight.Hud.Canvas);
                if (demo.Hud != null) Add(demo.Hud.Canvas);
                if (demo.Menu != null && demo.IsMenuOpen) Add(demo.Menu.Canvas);

                var rt = new RenderTexture(ShotWidth, ShotHeight, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
                var tex = new Texture2D(ShotWidth, ShotHeight, TextureFormat.RGBA32, false);
                var prevTarget = cam.targetTexture;
                var prevActive = RenderTexture.active;
                var faceStats = new StringBuilder();
                try
                {
                    cam.targetTexture = rt;
                    foreach (var c in canvases)
                    {
                        c.canvas.renderMode = RenderMode.ScreenSpaceCamera;
                        c.canvas.worldCamera = cam;
                        c.canvas.planeDistance = 1f;
                    }
                    Canvas.ForceUpdateCanvases();
                    cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, ShotWidth, ShotHeight), 0, 0);
                    tex.Apply();

                    // Dark-text pixels on each named card face, measured in
                    // the frame itself while the camera still maps to the RT.
                    var pixels = tex.GetPixels32();
                    foreach (var pos in faces)
                        faceStats.Append(' ').Append(FaceInk(pixels, pos));
                }
                finally
                {
                    foreach (var c in canvases)
                    {
                        c.canvas.renderMode = c.mode;
                        c.canvas.worldCamera = c.worldCamera;
                        c.canvas.planeDistance = c.plane;
                    }
                    cam.targetTexture = prevTarget;
                    RenderTexture.active = prevActive;
                }

                string path = Path.Combine(shotDir, name + ".png").Replace('\\', '/');
                File.WriteAllBytes(path, ImageConversion.EncodeToPNG(tex));
                shots.Add(path);
                Debug.Log($"{Tag} SHOT {path} zoom={zoom.MagnificationLabel} camPos={cam.transform.position:F3}"
                          + faceStats);

                Destroy(tex);
                rt.Release();
                Destroy(rt);
            }

            /// Counts near-black pixels inside the central 80% of a card's
            /// projected face. The face is cream and the table, outlines and
            /// marker glyphs are all far lighter than the threshold, so these
            /// pixels are the black text itself.
            private string FaceInk(Color32[] pixels, LedgePosition pos)
            {
                if (!controller.TryGetSpaceWorldPosition(pos, out var world)) return $"[{pos.ZoneId}/{pos.SpaceId} n/a]";
                float hw = LedgeCardView.WidthUnits * 0.4f, hh = LedgeCardView.HeightUnits * 0.4f;
                var corners = new[]
                {
                    world + new Vector3(-hw, 0f, -hh), world + new Vector3(hw, 0f, -hh),
                    world + new Vector3(-hw, 0f, hh), world + new Vector3(hw, 0f, hh),
                };
                float xMin = float.MaxValue, xMax = float.MinValue, yMin = float.MaxValue, yMax = float.MinValue;
                foreach (var c in corners)
                {
                    var sp = cam.WorldToScreenPoint(c);
                    xMin = Mathf.Min(xMin, sp.x); xMax = Mathf.Max(xMax, sp.x);
                    yMin = Mathf.Min(yMin, sp.y); yMax = Mathf.Max(yMax, sp.y);
                }
                int x0 = Mathf.Clamp(Mathf.FloorToInt(xMin), 0, ShotWidth - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt(xMax), 0, ShotWidth - 1);
                int y0 = Mathf.Clamp(Mathf.FloorToInt(yMin), 0, ShotHeight - 1);
                int y1 = Mathf.Clamp(Mathf.CeilToInt(yMax), 0, ShotHeight - 1);
                int total = 0, ink = 0, light = 0;
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        var p = pixels[y * ShotWidth + x];
                        float luma = 0.2126f * p.r + 0.7152f * p.g + 0.0722f * p.b;
                        total++;
                        if (luma < 60f) ink++;
                        else if (luma > 200f) light++;
                    }
                return $"[{pos.ZoneId}/{pos.SpaceId} box={x0},{y0}-{x1},{y1} px={total} darkInk={ink} "
                       + $"({(total > 0 ? 100f * ink / total : 0f):F1}%) light={light}]";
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
                    // fall through to the default
                }
                return Path.Combine(Application.temporaryCachePath, "ledge-v5-shots");
            }

            private void Fail(string reason)
            {
                Debug.LogError($"{Tag} DONE ok=false reason={reason}");
                Cleanup();
                Application.Quit(4);
                enabled = false;
            }
        }
    }
}
