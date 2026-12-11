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
    /// Headless verification of the v8 slice in the SHIPPED player:
    /// front-to-front board facing, grab-to-pan on the middle button, and the
    /// pre-commit "why" for every target.
    ///
    /// Inert unless `-ledgeSeamSmoke` is on the command line (no GameObject,
    /// no log). Every input is a REAL queued Input System event at a
    /// game-screen coordinate — pointer moves, left/right/middle buttons, keys
    /// — so production bindings and production picking choose every target.
    /// No handler is called directly and there is no direct-dispatch
    /// fallback: a degenerate viewport fails the run.
    ///
    /// What it proves, in order:
    ///   1. SEAM: the four seated cards are where the rules say (ids
    ///      unchanged), Bob's front row is drawn as Bob's row NEAREST the
    ///      seam, both front rows face each other, each same-column
    ///      cross-front pair shares one x, adjacency is unchanged, and every
    ///      card face still reads left-to-right from the camera.
    ///   2. HIT TESTS at the overview.
    ///   3. WHY, ON HOVER: with Ember Recruit selected, pointing at each card
    ///      shows the explanation the rules give (legal across the seam /
    ///      out of reach / own card / own space) in the tooltip.
    ///   4. WHY, ON REFUSAL: right-clicking an illegal target changes nothing
    ///      and says why.
    ///   5. PAN: a middle press-move-release while zoomed keeps the grabbed
    ///      board point under the cursor, changes nothing but the camera, and
    ///      a press over the HUD does not pan. The enemy back row is
    ///      reachable at max zoom.
    ///   6. HIT TESTS after zoom + pan, including a real click at max zoom on
    ///      a panned view.
    ///   7. THE MATRIX THROUGH THE ENGINE: the legal Fight executes; the
    ///      own-card right-click opens the posture menu; once Confused, the
    ///      own ally becomes a legal (explained) target and the engine
    ///      accepts it; once Unconscious, nothing can be fought and the tip
    ///      says why.
    /// With a graphics device it writes 1280x720 PNGs of the production
    /// camera (HUD + tooltip included) to `-ledgeSeamShotOut <dir>`.
    public static class LedgeSeamSmoke
    {
        public const string Flag = "-ledgeSeamSmoke";
        public const string ShotOutArg = "-ledgeSeamShotOut";
        private const string Tag = "[LedgeSeamSmoke]";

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
            var go = new GameObject("LedgeSeamSmokeDriver") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Driver>();
            Debug.Log($"{Tag} driver attached (flag {Flag} present)");
        }

        private sealed class Driver : MonoBehaviour
        {
            private Mouse mouse;
            private Keyboard keyboard;
            private bool mouseAdded, keyboardAdded;
            private float startedAt;
            private string shotDir;
            private bool canCapture;
            private bool failed;
            private readonly List<string> shots = new();

            private LedgeMouseDemo demo;
            private LedgeFightDemo fight;
            private LedgeBoardZoom zoom;
            private LedgeMatchController controller;
            private Camera cam;
            private LedgeGameState state;

            private LedgeCardId emberId, ashwardId, cinderId, ashfangId;
            private static readonly LedgePosition EmberPos = LedgeFightDemo.AttackerPosition;
            private static readonly LedgePosition AshwardPos = LedgeFightDemo.OwnAllyPosition;
            private static readonly LedgePosition CinderPos = LedgeFightDemo.SeamEnemyPosition;
            private static readonly LedgePosition AshfangPos = LedgeFightDemo.OffSeamEnemyPosition;

            /// v9: an empty hex on Alice's front row that does not touch Ember
            /// Recruit (column 0) — the "not one step" refusal case.
            private static readonly LedgePosition FarEmptyPos =
                new(0, (LedgeFightDemo.ZoneHeight - 1) * LedgeFightDemo.ZoneWidth);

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
                var body = Body();
                while (true)
                {
                    object current;
                    try
                    {
                        if (!body.MoveNext()) break;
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
                Cleanup();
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
                if (state == null || cam == null || zoom == null || !zoom.IsBound)
                { Fail("no state / camera / bound zoom"); yield break; }

                Debug.Log($"{Tag} viewport: Screen={Screen.width}x{Screen.height} "
                          + $"camPixels={cam.pixelWidth}x{cam.pixelHeight} gfx={SystemInfo.graphicsDeviceType} "
                          + $"batch={Application.isBatchMode} hint='{LedgeBoardZoom.ControlHint}'");
                if (cam.pixelWidth <= 1 || cam.pixelHeight <= 1 || Screen.width <= 1 || Screen.height <= 1)
                { Fail("degenerate viewport; refusing a direct-dispatch fallback"); yield break; }

                SetUpDevices();
                SetUpCapture();

                emberId = TopAt(EmberPos);
                ashwardId = TopAt(AshwardPos);
                cinderId = TopAt(CinderPos);
                ashfangId = TopAt(AshfangPos);

                // ================= 1. SEAM =================
                if (!CheckSeam()) yield break;
                yield return MovePointer(new Vector2(30f, 30f));
                Shot("seam-01-overview", null);

                // ================= 2. hit tests at the overview =================
                if (!CheckPicks("overview 1.0x")) yield break;

                // ================= 3. why, on hover =================
                yield return Click(ScreenOf(EmberPos), MouseButton.Left);
                if (!demo.HasSelection || demo.SelectedId != emberId)
                { Fail($"could not select Ember Recruit: {demo.StatusLine}"); yield break; }

                // v9 (CP024): the column no longer limits targeting, so BOTH
                // of Bob's front-row cards are legal. v10 (CP025): each says
                // what the exchange is predicted to do; survival ranks them.
                yield return HoverExpect(CinderPos, LedgeReasonKind.FightLegalEnemy, true,
                    new[] { "Can Fight Cinderlink", "in range", "Ember Recruit survives", "Suggested order" });
                if (failed) yield break;
                yield return HoverExpect(AshfangPos, LedgeReasonKind.FightLegalEnemy, true,
                    new[] { "Can Fight Ashfang Brute", "Ember Recruit is DESTROYED" });
                if (failed) yield break;
                yield return HoverExpect(AshwardPos, LedgeReasonKind.AlliedSpace, false,
                    new[] { "Ashward Sentinel is your own card" });
                if (failed) yield break;
                yield return HoverExpect(EmberPos, LedgeReasonKind.OwnSpaceActions, true,
                    new[] { "Right-click Ember Recruit itself", "free move", "can't Fight itself" });
                if (failed) yield break;

                // ================= 4. why, on refusal =================
                // An empty hex on our board that does not touch Ember Recruit:
                // not a Fight (empty) and not a move (one step only).
                yield return RefusalExpect(FarEmptyPos, LedgeReasonKind.MoveNotTouching, "one step");
                if (failed) yield break;
                yield return RefusalExpect(AshwardPos, LedgeReasonKind.AlliedSpace, "your own card");
                if (failed) yield break;

                // ================= zoom to the seam; the inspected frame =================
                var seamPoint = SeamScreenPoint();
                for (int i = 0; i < 8; i++) yield return Scroll(seamPoint, +1f);
                // Then (v11: W/A/S/D) pan the seam to just below the middle of
                // the board area, the way a player frames both front rows at a
                // close zoom: the far row as near the camera as the frame allows.
                var seamGoal = new Vector2(LedgeHudGutter.LeftEdgePixels(Screen.width, Screen.height) * 0.5f,
                    Screen.height * 0.55f);
                yield return LedgeSmokeKeyPan.Toward(keyboard, zoom, FourCardCentre, seamGoal, 6f, 20f,
                    msg => Debug.Log($"{Tag}    {msg}"));
                Debug.Log($"{Tag} zoomed to {zoom.MagnificationLabel} at the seam {seamPoint}, then panned it to "
                          + $"{SeamScreenPoint():F0} (key-pan frames so far {zoom.KeyPanFrames})");
                yield return HoverExpect(AshfangPos, LedgeReasonKind.FightLegalEnemy, true, new[] { "Ember Recruit is DESTROYED" });
                if (failed) yield break;
                if (!TipClearOfCards("ranked-target frame")) yield break;
                Shot($"seam-02-{zoom.Magnification:0.00}x-ranked-target", new[] { EmberPos, AshwardPos, CinderPos, AshfangPos });
                yield return HoverExpect(CinderPos, LedgeReasonKind.FightLegalEnemy, true, new[] { "Can Fight Cinderlink" });
                if (failed) yield break;
                if (!TipClearOfCards("legal frame")) yield break;
                Shot($"seam-03-{zoom.Magnification:0.00}x-legal-target", new[] { EmberPos, AshwardPos, CinderPos, AshfangPos });
                if (!CheckPicks($"seam zoom {zoom.MagnificationLabel}")) yield break;

                // ================= 5. camera controls (v11: WASD pan, middle-drag turn/tilt) =================
                yield return QueueKeyPress(Key.F);       // arm a keyboard target too, so the
                yield return QueueKeyPress(Key.Tab);     // fingerprint covers declared targets
                string before = Fingerprint();
                var camBefore = cam.transform.position;
                var rotBefore = cam.transform.rotation;

                // A middle-drag that starts over the HUD must not move or turn the board.
                var hudPoint = new Vector2(Screen.width - 40f, Screen.height * 0.5f);
                int blockedBefore = zoom.BlockedOrbitStarts;
                yield return MiddleDrag(hudPoint, hudPoint + new Vector2(-300f, -120f), 6);
                bool hudBlocked = zoom.BlockedOrbitStarts == blockedBefore + 1
                                  && (cam.transform.position - camBefore).sqrMagnitude < 1e-10f
                                  && Quaternion.Angle(rotBefore, cam.transform.rotation) < 1e-4f;
                Debug.Log($"{Tag} 5a. middle-drag starting over the HUD blocked={hudBlocked} note='{zoom.LastEvent}'");
                if (!hudBlocked) { Fail("a middle-drag starting over the HUD moved the board"); yield break; }

                // W/A/S/D: the whole view slides — the board under a FIXED
                // pixel moves by exactly the pan (v8's 1:1 property, on keys).
                var pixel = SeamScreenPoint();
                if (!LedgeBoardPicker.TryHitBoardPlane(controller, cam, pixel, out var underBefore))
                { Fail("no board under the seam"); yield break; }
                var centreBefore = zoom.Center;
                float magBefore = zoom.Magnification;
                int keyFramesBefore = zoom.KeyPanFrames;
                yield return LedgeSmokeKeyPan.Hold(keyboard, new[] { Key.A, Key.S }, 0.4f);
                LedgeBoardPicker.TryHitBoardPlane(controller, cam, pixel, out var underAfter);
                var pan = zoom.Center - centreBefore;
                float slip = Vector3.Distance(underAfter, underBefore + pan);
                string after = Fingerprint();
                Debug.Log($"{Tag} 5b. held A+S at {zoom.MagnificationLabel}: keyPanFrames+{zoom.KeyPanFrames - keyFramesBefore} "
                          + $"pan {pan:F3} viewSlip={slip:F4} stillPanning={zoom.IsKeyPanning} stateIdentical={before == after}");
                if (zoom.KeyPanFrames <= keyFramesBefore || pan.sqrMagnitude < 1e-4f) { Fail("A+S did not pan the view"); yield break; }
                if (slip > 0.02f) { Fail($"the view did not slide as a whole (slip {slip:F3})"); yield break; }
                if (Mathf.Abs(zoom.Magnification - magBefore) > 1e-5f) { Fail("panning changed the zoom"); yield break; }
                if (zoom.IsKeyPanning) { Fail("the pan did not stop when the keys were released"); yield break; }
                if (before != after) { Fail("panning changed game/selection/target state:\n" + after); yield break; }
                if (!CheckPicks($"key-panned at {zoom.MagnificationLabel}")) yield break;

                // Middle-drag: turn and tilt about the centre of the view (it
                // never pans), then drag back to the home heading.
                var pivot = zoom.Center;
                int orbitsBefore = zoom.OrbitStarts;
                var dragFrom = new Vector2(LedgeHudGutter.LeftEdgePixels(Screen.width, Screen.height) * 0.2f, Screen.height * 0.5f);
                var dragTo = dragFrom + new Vector2(150f, -40f);
                yield return MiddleDrag(dragFrom, dragTo, 8);
                bool pivotHeld = Vector3.Distance(pivot, zoom.Center) < 1e-4f;
                string afterTurn = Fingerprint();
                Debug.Log($"{Tag} 5c. middle-drag turn/tilt at {zoom.MagnificationLabel}: yaw={zoom.Yaw:F1} pitch={zoom.Pitch:F1} "
                          + $"pivotHeld={pivotHeld} starts+{zoom.OrbitStarts - orbitsBefore} stateIdentical={before == afterTurn}");
                if (zoom.OrbitStarts != orbitsBefore + 1 || zoom.IsOrbiting)
                { Fail("the middle press/release did not start and end exactly one drag"); yield break; }
                if (Mathf.Abs(zoom.Yaw) < 10f || Mathf.Abs(zoom.Pitch - zoom.HomePitch) < 5f)
                { Fail("the middle-drag did not turn and tilt the view"); yield break; }
                if (!pivotHeld) { Fail("turning moved the pivot (it panned)"); yield break; }
                if (before != afterTurn) { Fail("turning changed game/selection/target state:\n" + afterTurn); yield break; }
                if (!CheckPicks($"turned + tilted at {zoom.MagnificationLabel}")) yield break;
                yield return MiddleDrag(dragTo, dragFrom, 8);
                if (Mathf.Abs(Mathf.DeltaAngle(0f, zoom.Yaw)) > 0.01f || Mathf.Abs(zoom.Pitch - zoom.HomePitch) > 0.01f)
                { Fail($"the reverse drag did not bring the heading home (yaw {zoom.Yaw}, pitch {zoom.Pitch})"); yield break; }

                // The enemy BACK row must be reachable at max zoom: hold W.
                for (int i = 0; i < 12 && zoom.Magnification < LedgeBoardZoom.MaxMagnification - 1e-4f; i++)
                    yield return Scroll(SeamScreenPoint(), +1f);
                var backRow = new LedgePosition(1, LedgeFightDemo.ZoneWidth / 2);   // zone 1, row 0, centre column
                bool backReached = false;
                int still = 0;
                var lastCentre = zoom.Center;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
                float until = Time.realtimeSinceStartup + 30f;
                while (Time.realtimeSinceStartup < until && still < LedgeSmokeKeyPan.StillFramesToStop)
                {
                    yield return null;
                    var bp = ScreenOfAny(backRow);
                    backReached = InBoardRegion(bp) && bp.y < Screen.height * 0.6f;
                    if (backReached) break;
                    still = (zoom.Center - lastCentre).sqrMagnitude < 1e-12f ? still + 1 : 0;
                    lastCentre = zoom.Center;
                }
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                yield return null;
                backReached = InBoardRegion(ScreenOfAny(backRow));
                Debug.Log($"{Tag} 5d. at {zoom.MagnificationLabel} the enemy back row "
                          + $"(zone 1 space {backRow.SpaceId}) on screen after holding W={backReached} at {ScreenOfAny(backRow):F0}");
                if (!backReached) { Fail("the enemy back row was not reachable with W at max zoom"); yield break; }
                yield return MovePointer(new Vector2(30f, 30f));
                Shot($"seam-04-max-{zoom.Magnification:0.00}x-panned-to-enemy-back-row", null);
                if (Fingerprint() != before) { Fail("panning to the back row changed state"); yield break; }

                // ================= 6. hit tests after zoom + pan =================
                // Pan back toward the seam (W/A/S/D), then click Cinderlink for real.
                var cinderGoal = new Vector2(LedgeHudGutter.LeftEdgePixels(Screen.width, Screen.height) * 0.5f,
                    Screen.height * 0.5f);
                yield return LedgeSmokeKeyPan.Toward(keyboard, zoom, () => ScreenOfAny(CinderPos), cinderGoal, 10f, 30f,
                    msg => Debug.Log($"{Tag}    {msg}"));
                if (!CheckPicks($"max zoom {zoom.MagnificationLabel}, panned")) yield break;
                yield return Click(ScreenOf(CinderPos), MouseButton.Left);
                bool cinderSelected = demo.HasSelection && demo.SelectedId == cinderId;
                Debug.Log($"{Tag} 6. real click at {zoom.MagnificationLabel} (panned) on Cinderlink selected="
                          + $"{cinderSelected} status='{demo.StatusLine}'");
                if (!cinderSelected) { Fail("a click at max zoom on a panned view missed Cinderlink"); yield break; }
                yield return HoverExpect(CinderPos, LedgeReasonKind.NotYourCard, false,
                    new[] { "Cinderlink is Bob's card" });
                if (failed) yield break;

                // R is the only reset; it touches nothing else.
                string preR = Fingerprint();
                yield return QueueKeyPress(Key.R);
                bool home = zoom.IsAtOverview && (cam.transform.position - zoom.HomePosition).sqrMagnitude < 1e-10f
                            && Quaternion.Angle(zoom.HomeRotation, cam.transform.rotation) < 1e-4f;
                Debug.Log($"{Tag} R reset home={home} stateIdentical={preR == Fingerprint()}");
                if (!home || preR != Fingerprint()) { Fail("R did not cleanly reset"); yield break; }

                // ================= 7. the matrix through the engine =================
                yield return Click(ScreenOf(EmberPos), MouseButton.Left);
                if (demo.SelectedId != emberId) { Fail("could not re-select Ember Recruit"); yield break; }
                int executed = demo.ExecutedActionCount;
                yield return Click(ScreenOf(CinderPos), MouseButton.Right);
                var ember = state.GetCardState(emberId);
                Debug.Log($"{Tag} 7a. legal Fight on Cinderlink: executed+{demo.ExecutedActionCount - executed} "
                          + $"Ember Recruit now {LedgeFightDemo.Word(ember.Orientation)} status='{demo.StatusLine}'");
                if (demo.ExecutedActionCount != executed + 1 || !ember.Orientation.IsKneeling())
                { Fail("the legal Fight did not execute as explained"); yield break; }

                // Same-source right-click: the posture menu (two choices now).
                yield return HoverExpect(EmberPos, LedgeReasonKind.OwnSpaceActions, true,
                    new[] { "stand up (Kneeling -> Standing)", "drop a step (Kneeling -> Confused)", "a menu asks which" });
                if (failed) yield break;
                yield return Click(ScreenOf(EmberPos), MouseButton.Right);
                var rows = demo.Menu != null ? demo.Menu.OptionLabels : new List<string>();
                Debug.Log($"{Tag} 7b. own-card right-click: menuOpen={demo.IsMenuOpen} rows=[{string.Join(" | ", rows)}]");
                if (!demo.IsMenuOpen || demo.Menu.Options.Count != 2) { Fail("the own-card menu did not offer the two posture moves"); yield break; }
                int down = -1;
                for (int i = 0; i < demo.Menu.Options.Count; i++)
                    if (demo.Menu.Options[i].Kind == LedgeActionKind.MoveDown) down = i;
                if (down < 0 || !demo.Menu.TryGetOptionScreenPoint(down, out var rowPoint)) { Fail("no Move Down row"); yield break; }
                yield return Click(rowPoint, MouseButton.Left);
                ember = state.GetCardState(emberId);
                if (!ember.Orientation.IsConfused()) { Fail($"Move Down did not confuse Ember Recruit ({ember.Orientation})"); yield break; }

                // Confused: the own ally is a legal, explained target.
                yield return HoverExpect(AshwardPos, LedgeReasonKind.FightLegalConfusedAlly, true,
                    new[] { "Can Fight your own Ashward Sentinel", "Confused" });
                if (failed) yield break;
                yield return HoverExpect(EmberPos, LedgeReasonKind.OwnSpaceNoActions, false,
                    new[] { "already used its 1 free move" });
                if (failed) yield break;
                executed = demo.ExecutedActionCount;
                yield return Click(ScreenOf(AshwardPos), MouseButton.Right);
                // v10: a Fight is two-way. Equal cost, so both strike together
                // (provisional tie rule): Ember Recruit's 2 counters leave the
                // Sentinel alive (2K Dark vs Light 3K), and the Sentinel's 2
                // on top of Cinderlink's 1 destroy Ember Recruit (3K vs Light
                // 2K) — what the tip predicted above. (Before v10 the attacker
                // took no hit and ended Unconscious; that path now ends in its
                // destruction, so the Unconscious tip is covered by the
                // PlayMode refused-at-bottom fixture instead.)
                var last = state.LastFight;
                bool emberGone = !state.TryGetCardState(emberId, out _);
                bool sentinelHere = state.TryGetCardState(ashwardId, out var sentinel);
                int sentinelDark = state.DarkCountAt(AshwardPos);
                Debug.Log($"{Tag} 7c. confused Fight on own Ashward Sentinel: executed+{demo.ExecutedActionCount - executed} "
                          + $"emberDestroyed={emberGone} sentinelSurvives={sentinelHere} sentinelDark={sentinelDark} "
                          + $"selectionReleased={!demo.HasSelection} status='{demo.StatusLine}'");
                if (demo.ExecutedActionCount != executed + 1 || last == null || last.AttackerId != emberId)
                { Fail("the engine did not accept the explained confused-ally Fight"); yield break; }
                if (!emberGone || !last.AttackerDestroyed || !sentinelHere || last.DefenderDestroyed
                    || sentinelDark != 2 || sentinel.Position != AshwardPos)
                { Fail("the confused-ally Fight did not end as predicted (Ember Recruit destroyed, Sentinel alive with 2 counters)"); yield break; }
                if (demo.HasSelection || !demo.StatusLine.Contains("no longer on the grid")
                    || !demo.StatusLine.Contains("Ember Recruit is DESTROYED"))
                { Fail("the destroyed attacker's selection or result line is wrong"); yield break; }

                // Nothing is selected now: a hover only names the card.
                yield return HoverExpect(AshwardPos, LedgeReasonKind.IdentifyOnly, false,
                    new[] { "Ashward Sentinel" });
                if (failed) yield break;
                yield return MovePointer(ScreenOf(AshfangPos));
                Shot("seam-05-overview-after-matrix", null);

                Debug.Log($"{Tag} mouse HUD:\n{demo.HudText}");
                Debug.Log($"{Tag} shots: {(shots.Count == 0 ? "NONE (no graphics device)" : string.Join(", ", shots))}");
                Debug.Log($"{Tag} route=QUEUED-INPUT-EVENTS (pointer moves, left/right/middle, wheel, W/A/S/D, F/Tab/R)");
                Debug.Log($"{Tag} DONE ok=true keyPanFrames={zoom.KeyPanFrames} orbits={zoom.OrbitStarts} "
                          + $"blockedOrbits={zoom.BlockedOrbitStarts} executed={demo.ExecutedActionCount}");
                Cleanup();
                Application.Quit(0);
            }

            // ---------------- checks ----------------

            private bool CheckSeam()
            {
                var named = new (string name, LedgeCardId id, LedgePosition pos)[]
                {
                    ("Ember Recruit", emberId, EmberPos), ("Ashward Sentinel", ashwardId, AshwardPos),
                    ("Cinderlink", cinderId, CinderPos), ("Ashfang Brute", ashfangId, AshfangPos),
                };
                foreach (var (name, id, pos) in named)
                {
                    if (!state.TryGetCardState(id, out var cs)) { Fail($"{name} is not on the grid"); return false; }
                    var space = state.GetSpaceAt(pos);
                    string actual = fight.DisplayNameOf(id);
                    var world = WorldOf(pos);
                    var sp = ScreenOfAny(pos);
                    bool readable = FaceReadable(id);
                    Debug.Log($"{Tag} 1. {actual} owner={state.Players[cs.OwnerIndex].DisplayName} "
                              + $"zone {pos.ZoneId} space {pos.SpaceId} (col {space.Column}, row {space.Row}) "
                              + $"world={world:F3} screen={sp:F1} faceReadsLeftToRight={readable}");
                    if (actual != name) { Fail($"expected {name} at zone {pos.ZoneId} space {pos.SpaceId}, found {actual}"); return false; }
                    if (!readable) { Fail($"{name}'s face does not read left-to-right from the camera"); return false; }
                }

                // Same-column cross-front pairs share an x.
                float dx1 = Mathf.Abs(WorldOf(EmberPos).x - WorldOf(CinderPos).x);
                float dx2 = Mathf.Abs(WorldOf(AshwardPos).x - WorldOf(AshfangPos).x);
                // Front rows are each zone's row nearest the other zone.
                int h = state.Zones[1].Grid.Height, w = state.Zones[1].Grid.Width;
                float bobFrontZ = WorldOf(CinderPos).z, aliceFrontZ = WorldOf(EmberPos).z;
                bool bobFrontNearest = true, aliceFrontNearest = true;
                for (int row = 0; row < h - 1; row++)
                {
                    if (WorldOf(new LedgePosition(1, row * w + w / 2)).z <= bobFrontZ) bobFrontNearest = false;
                    if (WorldOf(new LedgePosition(0, row * w + w / 2)).z >= aliceFrontZ) aliceFrontNearest = false;
                }
                float gap = bobFrontZ - aliceFrontZ;
                var spE = ScreenOfAny(EmberPos);
                var spC = ScreenOfAny(CinderPos);
                var spB = ScreenOfAny(new LedgePosition(1, LedgeFightDemo.ZoneWidth / 2));
                bool adjacency = state.AreAdjacent(EmberPos, CinderPos) && !state.AreAdjacent(EmberPos, AshfangPos)
                                 && state.AreAdjacent(AshwardPos, AshfangPos);
                Debug.Log($"{Tag} 1. sameColumnDx Ember/Cinder={dx1:F5} Ashward/Ashfang={dx2:F5} "
                          + $"bobFrontIsNearestBobRow={bobFrontNearest} aliceFrontIsNearestAliceRow={aliceFrontNearest} "
                          + $"frontToFrontGap={gap:F3} (row pitch {1.5f * controller.HexSize:F3}) "
                          + $"screen: Ember {spE:F0} Cinderlink {spC:F0} (dy {spC.y - spE.y:F0}px) "
                          + $"Bob back row {spB:F0}; rulesAdjacencyUnchanged={adjacency}");
                if (dx1 > 1e-4f || dx2 > 1e-4f) { Fail("a same-column cross-front pair is not aligned"); return false; }
                if (!bobFrontNearest || !aliceFrontNearest) { Fail("the front rows do not face each other across the seam"); return false; }
                if (!(spC.y > spE.y && spC.y < spB.y)) { Fail("Cinderlink is not drawn between Alice's front row and Bob's back row"); return false; }
                if (!adjacency) { Fail("the rules' adjacency changed"); return false; }
                return true;
            }

            /// Every occupant whose screen point is in the board region picks
            /// back to its own space.
            private bool CheckPicks(string when)
            {
                var sb = new StringBuilder();
                int checkedCount = 0;
                foreach (var pos in new[] { EmberPos, AshwardPos, CinderPos, AshfangPos })
                {
                    var sp = ScreenOfAny(pos);
                    if (!InBoardRegion(sp)) { sb.Append($" [{pos.ZoneId}/{pos.SpaceId} off-view]"); continue; }
                    bool ok = LedgeBoardPicker.TryPick(controller, cam, sp, out var picked) && picked == pos;
                    sb.Append($" [{pos.ZoneId}/{pos.SpaceId}@{sp.x:F0},{sp.y:F0} -> {(ok ? "ok" : $"{picked.ZoneId}/{picked.SpaceId}")}]");
                    checkedCount++;
                    if (!ok) { Fail($"{when}: the pick at {sp} resolved to {picked}, not {pos}"); return false; }
                }
                Debug.Log($"{Tag} picks @ {when}: checked={checkedCount}{sb}");
                if (checkedCount == 0) { Fail($"{when}: no occupant was on screen to pick"); return false; }
                return true;
            }

            private IEnumerator HoverExpect(LedgePosition pos, LedgeReasonKind kind, bool legal, string[] contains)
            {
                yield return MovePointer(ScreenOf(pos));
                yield return null;
                var r = demo.HoverReason;
                var tip = demo.HoverTip;
                bool shown = tip != null && tip.IsVisible && tip.Text == r.Text;
                bool tipClear = tip == null || !tip.IsVisible
                                || tip.ScreenRect.xMax <= LedgeHudGutter.LeftEdgePixels(Screen.width, Screen.height) + 0.5f;
                // The engine's own verdict: the production option list a
                // right-click would execute (posture moves on the selected
                // card's own space, Fight anywhere else).
                var options = demo.OptionsFor(pos);
                bool engineLegal = options.Count > 0;
                Debug.Log($"{Tag}    hover {fight.DisplayNameOf(TopAt(pos))} @ zone {pos.ZoneId} space {pos.SpaceId}: "
                          + $"kind={r.Kind} legal={r.Legal} engineOptions={options.Count} tipShown={shown} "
                          + $"tipClearOfHud={tipClear} text=\"{r.Text.Replace("\n", " / ")}\"");
                if (!demo.HasHover || demo.HoverPosition != pos) { Fail($"the hover did not land on zone {pos.ZoneId} space {pos.SpaceId}"); yield break; }
                if (r.Kind != kind) { Fail($"expected {kind} for zone {pos.ZoneId} space {pos.SpaceId}, got {r.Kind}"); yield break; }
                if (r.Legal != legal) { Fail($"the reason's verdict ({r.Legal}) is not the expected {legal}"); yield break; }
                if (demo.HasSelection && r.Legal != engineLegal) { Fail("the reason disagrees with the engine's option list"); yield break; }
                if (!shown) { Fail("the tooltip is not showing the reason"); yield break; }
                if (!tipClear) { Fail("the tooltip runs into the HUD gutter"); yield break; }
                if (contains != null)
                    foreach (var c in contains)
                        if (!r.Text.Contains(c)) { Fail($"reason text lacks \"{c}\": {r.Text}"); yield break; }
            }

            /// The tip must not hide any seated card in an inspected frame.
            private bool TipClearOfCards(string when)
            {
                var tip = demo.HoverTip;
                if (tip == null || !tip.IsVisible) { Fail($"{when}: no tooltip to check"); return false; }
                var r = tip.ScreenRect;
                float covered = 0f;
                foreach (var c in demo.CardScreenRects)
                {
                    float w = Mathf.Min(r.xMax, c.xMax) - Mathf.Max(r.xMin, c.xMin);
                    float h = Mathf.Min(r.yMax, c.yMax) - Mathf.Max(r.yMin, c.yMin);
                    if (w > 0f && h > 0f) covered += w * h;
                }
                Debug.Log($"{Tag}    {when}: tip {r} covers {covered:F0}px^2 of {demo.CardScreenRects.Count} card footprints");
                if (covered > 0.5f) { Fail($"{when}: the tooltip covers part of a card"); return false; }
                return true;
            }

            private IEnumerator RefusalExpect(LedgePosition pos, LedgeReasonKind kind, string contains)
            {
                string before = Fingerprint();
                int executed = demo.ExecutedActionCount;
                yield return Click(ScreenOf(pos), MouseButton.Right);
                var r = demo.LastRefusal;
                bool unchanged = before == Fingerprint() && executed == demo.ExecutedActionCount && !demo.IsMenuOpen;
                Debug.Log($"{Tag} 4. right-click {fight.DisplayNameOf(TopAt(pos))}: nothingChanged={unchanged} "
                          + $"refusal={r.Kind} status=\"{demo.StatusLine}\"");
                if (!unchanged) { Fail("an illegal right-click changed something"); yield break; }
                if (r.Kind != kind || !demo.StatusLine.Contains("No legal action") || !demo.StatusLine.Contains(contains))
                    Fail($"the refusal did not explain itself as {kind}: {demo.StatusLine}");
            }

            // ---------------- geometry helpers ----------------

            private LedgeCardId TopAt(LedgePosition pos)
            {
                var s = state.GetSpaceAt(pos);
                return s.Cards.IsEmpty ? default : s.Cards.Top;
            }

            private Vector3 WorldOf(LedgePosition pos)
            {
                if (!controller.TryGetSpaceWorldPosition(pos, out var w))
                    throw new InvalidOperationException($"no world position for {pos}");
                return w;
            }

            private Vector2 ScreenOfAny(LedgePosition pos)
            {
                var sp = cam.WorldToScreenPoint(WorldOf(pos));
                return new Vector2(sp.x, sp.y);
            }

            /// Screen point of a space that must be in the clickable board
            /// region right now.
            private Vector2 ScreenOf(LedgePosition pos)
            {
                var p = ScreenOfAny(pos);
                if (!InBoardRegion(p)) throw new InvalidOperationException($"{pos} is not in the board region ({p})");
                return p;
            }

            private Vector2 SeamScreenPoint() => Vector2.Lerp(ScreenOfAny(EmberPos), ScreenOfAny(CinderPos), 0.5f);

            /// The screen centre of the four seated cards (the seam frame).
            private Vector2 FourCardCentre() =>
                (ScreenOfAny(EmberPos) + ScreenOfAny(AshwardPos) + ScreenOfAny(CinderPos) + ScreenOfAny(AshfangPos)) * 0.25f;

            private bool InBoardRegion(Vector2 p) =>
                p.x >= 2f && p.y >= 2f && p.x <= Screen.width - 2f && p.y <= Screen.height - 2f
                && !demo.IsPointerOverHud(p);

            private bool FaceReadable(LedgeCardId id)
            {
                if (!controller.TryGetCardView(id, out var view) || view == null) return false;
                var face = view.transform.Find("FaceCanvas");
                var t = face != null ? face : (view.NameLabel != null ? view.NameLabel.transform : null);
                return t != null && LedgeWorldTextOrientation.ReadsCorrectlyFrom(t, cam);
            }

            private string Fingerprint()
            {
                var sb = new StringBuilder();
                sb.Append("turn=").Append(state.TurnNumber).Append(" step=").Append(state.TurnStep)
                  .Append(" active=").Append(state.ActivePlayerIndex).Append(" over=").Append(state.IsGameOver).Append('\n');
                var ids = new List<LedgeCardId>(state.CardStates.Keys);
                ids.Sort((a, b) => a.Value.CompareTo(b.Value));
                foreach (var id in ids)
                {
                    var cs = state.CardStates[id];
                    sb.Append(id.Value).Append('@').Append(cs.Position.ZoneId).Append('/').Append(cs.Position.SpaceId)
                      .Append(' ').Append(cs.Orientation).Append(cs.HasUsedFreeMove ? " moved" : "").Append('\n');
                }
                foreach (var zone in state.Zones)
                    for (int s = 0; s < zone.Grid.Spaces.Count; s++)
                    {
                        var sp = zone.Grid.Spaces[s];
                        sb.Append(state.DarkCountAt(new LedgePosition(zone.Index, s))).Append(',').Append(state.LightCountAt(new LedgePosition(zone.Index, s))).Append(',')
                          .Append(sp.Cards.Count).Append(';');
                    }
                sb.Append("\nselected=").Append(demo.HasSelection);
                if (demo.HasSelection) sb.Append(' ').Append(demo.SelectedId.Value);
                sb.Append(" menu=").Append(demo.IsMenuOpen).Append(" executed=").Append(demo.ExecutedActionCount)
                  .Append(" markers=");
                foreach (var m in demo.Markers) sb.Append(m.ToString()).Append(' ');
                sb.Append("\nkeyboard open=").Append(fight.IsSelectionOpen).Append(" highlight=").Append(fight.HighlightedIndex);
                if (fight.TryGetHighlightedTarget(out var armed)) sb.Append(" armed=").Append(armed.ZoneId).Append('/').Append(armed.SpaceId);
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
                Debug.Log($"{Tag} devices: mouse added={mouseAdded} keyboard added={keyboardAdded} "
                          + $"scroll={InputSystem.settings.scrollDeltaBehavior}");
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

            /// A real middle press, a series of held moves, and a release.
            private IEnumerator MiddleDrag(Vector2 from, Vector2 to, int steps)
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = from }.WithButton(MouseButton.Middle, true));
                yield return null;
                for (int i = 1; i <= steps; i++)
                {
                    var p = Vector2.Lerp(from, to, i / (float)steps);
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = p }.WithButton(MouseButton.Middle, true));
                    yield return null;
                }
                InputSystem.QueueStateEvent(mouse, new MouseState { position = to });
                yield return null;
            }

            private IEnumerator QueueKeyPress(Key key)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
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
            private void Shot(string name, LedgePosition[] faces)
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
                return Path.Combine(Application.temporaryCachePath, "ledge-v8-shots");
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
