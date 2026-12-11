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
    /// Headless verification of the v11 camera controls in the SHIPPED
    /// player, driven only by queued input events (pointer, buttons, wheel,
    /// keys) at game screen coordinates — the production bindings, picking
    /// and UI decide what each event does:
    ///
    ///   * W/A/S/D pan relative to the camera heading, at home and turned;
    ///   * middle-drag turns (yaw) and tilts (pitch) about a fixed board
    ///     pivot, and both tilt clamps hold;
    ///   * the wheel still zooms about the cursor after a turn and tilt;
    ///   * none of that changes the game, the selection or the targets;
    ///   * a left-click selects and a legal right-click Fights at an oblique
    ///     pose, with the same outcome the rules give at the home pose;
    ///   * R restores position, zoom, centre and orientation in one press;
    ///   * the middle button never selects, and a HUD-origin drag is refused.
    ///
    /// Inert unless `-ledgeCameraSmoke` is on the command line. Optional
    /// `-ledgeCameraShotOut <dir>` captures PNGs from the production camera.
    public static class LedgeCameraSmoke
    {
        public const string Flag = "-ledgeCameraSmoke";
        public const string ShotOutArg = "-ledgeCameraShotOut";
        private const string Tag = "[LedgeCameraSmoke]";

        private const float WatchdogSeconds = 240f;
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
            var go = new GameObject("LedgeCameraSmokeDriver") { hideFlags = HideFlags.HideAndDontSave };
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
            private int checks;

            private LedgeMouseDemo demo;
            private LedgeFightDemo fight;
            private LedgeBoardZoom zoom;
            private LedgeMatchController controller;
            private Camera cam;
            private LedgeGameState state;

            private static readonly LedgePosition Ember = LedgeFightDemo.AttackerPosition;
            private static readonly LedgePosition Ashward = LedgeFightDemo.OwnAllyPosition;
            private static readonly LedgePosition Cinder = LedgeFightDemo.SeamEnemyPosition;
            private static readonly LedgePosition Ashfang = LedgeFightDemo.OffSeamEnemyPosition;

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

            /// Nested steps run inline from a stack inside the try/catch, so a
            /// throw ends the run at once with its message (v9 lesson).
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
                if (state == null || cam == null || zoom == null || !zoom.IsBound)
                { Fail("no state / camera / bound camera controls"); yield break; }
                if (cam.pixelWidth <= 1 || cam.pixelHeight <= 1) { Fail("degenerate viewport"); yield break; }
                SetUpDevices();
                SetUpCapture();
                Debug.Log($"{Tag} controls: tilt {LedgeBoardZoom.MinPitch}-{LedgeBoardZoom.MaxPitch} deg (home "
                          + $"{zoom.HomePitch:F1}), {LedgeBoardZoom.OrbitDegreesPerPixel} deg/px, WASD "
                          + $"{LedgeBoardZoom.KeyPanSpeedAtOverview} units/s at 1x (/ zoom); controller dev keys "
                          + $"{(controller.EnableInput ? "LIVE" : "off")}; Screen {Screen.width}x{Screen.height}");
                if (controller.EnableInput) { Fail("the controller's own keys are live, so WASD would stand down"); yield break; }
                string hint = demo.HudText;
                if (!hint.Contains(LedgeBoardZoom.ControlHint)) { Fail("the HUD does not carry the v11 control hint"); yield break; }
                Check();
                yield return MovePointer(ParkPoint());
                Shot("v11-01-overview");

                // ===== 1. W/A/S/D at the home heading =====
                string untouched = Fingerprint();
                for (int i = 0; i < 4; i++) yield return Scroll(SeamPoint(), +1f);
                yield return ExpectKey(Key.W, false, +1f, "home heading");
                yield return ExpectKey(Key.D, true, +1f, "home heading");
                yield return ExpectKey(Key.S, false, -1f, "home heading");
                yield return ExpectKey(Key.A, true, -1f, "home heading");
                if (failed) yield break;

                // ===== 2. middle-drag turn: a quarter turn about a fixed pivot =====
                var pivot = zoom.Center;
                float dist = Vector3.Distance(cam.transform.position, pivot);
                var dragFrom = new Vector2(BoardRight() * 0.1f, Screen.height * 0.5f);
                float quarter = 90f / LedgeBoardZoom.OrbitDegreesPerPixel;
                yield return MiddleDrag(dragFrom, dragFrom + new Vector2(quarter, 0f), 12);
                Debug.Log($"{Tag} 2. quarter-turn drag of {quarter:F0} px: yaw={zoom.Yaw:F2} pitch={zoom.Pitch:F2} "
                          + $"pivotShift={Vector3.Distance(pivot, zoom.Center):F6} dist={Vector3.Distance(cam.transform.position, pivot):F4}/{dist:F4}");
                if (Mathf.Abs(Mathf.DeltaAngle(90f, zoom.Yaw)) > 0.5f) { Fail($"a {quarter:F0} px drag turned the view to {zoom.Yaw}, not 90"); yield break; }
                if (!ExpectPivot(pivot, dist, "after the quarter turn")) yield break;

                // ===== 3. W/A/S/D at the turned heading =====
                yield return ExpectKey(Key.W, false, +1f, "turned 90 degrees");
                yield return ExpectKey(Key.D, true, +1f, "turned 90 degrees");
                yield return ExpectKey(Key.S, false, -1f, "turned 90 degrees");
                if (failed) yield break;

                // ===== 4. middle-drag tilt, both clamps =====
                pivot = zoom.Center;
                yield return MiddleDrag(dragFrom, dragFrom + new Vector2(0f, 400f), 8);
                Debug.Log($"{Tag} 4a. drag up 400 px: pitch={zoom.Pitch:F2} camHeight={Height():F3} note='{zoom.LastEvent}'");
                if (Mathf.Abs(zoom.Pitch - LedgeBoardZoom.MinPitch) > 1e-3f) { Fail($"the low clamp did not hold ({zoom.Pitch})"); yield break; }
                if (!ExpectAboveBoard("at the lowest tilt") || !ExpectPivot(pivot, dist, "at the lowest tilt")) yield break;
                Shot($"v11-02-lowest-tilt-{LedgeBoardZoom.MinPitch:0}deg-{zoom.Magnification:0.00}x");
                yield return MiddleDrag(dragFrom, dragFrom + new Vector2(0f, -500f), 8);
                Debug.Log($"{Tag} 4b. drag down 500 px: pitch={zoom.Pitch:F2} camHeight={Height():F3}");
                if (Mathf.Abs(zoom.Pitch - LedgeBoardZoom.MaxPitch) > 1e-3f) { Fail($"the high clamp did not hold ({zoom.Pitch})"); yield break; }
                if (!ExpectAboveBoard("at the highest tilt") || !ExpectPivot(pivot, dist, "at the highest tilt")) yield break;
                // Settle on a playable oblique angle: a little round, lower than home.
                yield return MiddleDrag(dragFrom, dragFrom + new Vector2(-180f, 120f), 8);
                Debug.Log($"{Tag} 4c. oblique pose: yaw={zoom.Yaw:F2} pitch={zoom.Pitch:F2}");
                if (Mathf.Abs(zoom.Yaw) < 15f || zoom.Pitch > zoom.HomePitch - 5f || !ExpectAboveBoard("oblique")) { Fail("could not reach an oblique pose"); yield break; }

                // ===== 5. the wheel after a turn and tilt =====
                var goal = new Vector2(BoardRight() * 0.5f, Screen.height * 0.5f);
                yield return LedgeSmokeKeyPan.Toward(keyboard, zoom, () => Mid(Ember, Cinder), goal, 10f, 20f, msg => Debug.Log($"{Tag}    {msg}"));
                var p = AimAt(Ember);
                if (!LedgeBoardPicker.TryHitBoardPlane(controller, cam, p, out var anchor)) { Fail("no board under Ember Recruit"); yield break; }
                var rot = cam.transform.rotation;
                float mag = zoom.Magnification;
                yield return Scroll(p, +1f);
                LedgeBoardPicker.TryHitBoardPlane(controller, cam, p, out var anchorAfter);
                bool samePick = LedgeBoardPicker.TryPick(controller, cam, p, out var pick) && pick == Ember;
                Debug.Log($"{Tag} 5. wheel at Ember Recruit {p:F0} after turn+tilt: {mag:F2}x -> {zoom.Magnification:F2}x "
                          + $"anchorSlip={Vector3.Distance(anchor, anchorAfter):F5} stillOnEmber={samePick} "
                          + $"turned={Quaternion.Angle(rot, cam.transform.rotation):F5}deg");
                if (zoom.Magnification <= mag + 1e-4f || Vector3.Distance(anchor, anchorAfter) > 0.01f || !samePick
                    || Quaternion.Angle(rot, cam.transform.rotation) > 1e-3f)
                { Fail("the wheel did not zoom about the cursor at the turned+tilted pose"); yield break; }
                Check();

                // ===== 6. camera input changed nothing in the game =====
                string afterCamera = Fingerprint();
                Debug.Log($"{Tag} 6. state after W/A/S/D, turn, tilt and wheel identical={afterCamera == untouched} "
                          + $"(keyPanFrames={zoom.KeyPanFrames} orbitMoves={zoom.OrbitMoves})");
                if (afterCamera != untouched) { Fail("camera input changed the game:\n" + afterCamera); yield break; }
                Check();

                // ===== 7. the middle button never selects; a HUD-origin drag is refused =====
                yield return Click(AimAt(Ember), MouseButton.Middle);
                if (demo.HasSelection || demo.IsMenuOpen) { Fail("a middle click selected or opened a menu"); yield break; }
                int blocked = zoom.BlockedOrbitStarts;
                var pose = (cam.transform.position, cam.transform.rotation);
                var hud = new Vector2(Screen.width - 30f, Screen.height * 0.5f);
                yield return MiddleDrag(hud, hud + new Vector2(-250f, 80f), 6);
                bool refused = zoom.BlockedOrbitStarts == blocked + 1 && pose == (cam.transform.position, cam.transform.rotation);
                Debug.Log($"{Tag} 7. middle click selected nothing; HUD-origin drag refused={refused} note='{zoom.LastEvent}'");
                if (!refused) { Fail("a middle-drag starting over the HUD moved the view"); yield break; }
                Check();

                // ===== 8. select and Fight at the oblique pose =====
                yield return Click(AimAt(Ember), MouseButton.Left);
                var emberId = state.GetSpaceAt(Ember).Cards.Top;
                if (!demo.HasSelection || demo.SelectedId != emberId) { Fail("a left click at the oblique pose did not select Ember Recruit"); yield break; }
                Check();
                yield return MovePointer(ParkPoint());
                Shot($"v11-03-oblique-yaw{zoom.Yaw:0}-tilt{zoom.Pitch:0}-{zoom.Magnification:0.00}x-selected-band-brackets");
                yield return Click(AimAt(Cinder), MouseButton.Right);
                var o = state.LastFight;
                string outcome = o == null ? "none"
                    : $"order={o.Order} reason={o.OrderReason} attackerDestroyed={o.AttackerDestroyed} defenderDestroyed={o.DefenderDestroyed} "
                      + $"emberDark={state.DarkCountAt(Ember)} cinderOccupied={state.GetSpaceAt(Cinder).IsOccupied}";
                Debug.Log($"{Tag} 8. right-click Cinderlink at the oblique pose: {outcome} status='{demo.StatusLine}'");
                if (o == null || o.Order != LedgeStrikeOrder.Simultaneous || o.OrderReason != LedgeStrikeOrderReason.EqualCostProvisional
                    || o.AttackerDestroyed || !o.DefenderDestroyed || state.DarkCountAt(Ember) != 1 || state.GetSpaceAt(Cinder).IsOccupied)
                { Fail("the oblique-pose Fight did not resolve as the rules give at home (Cinderlink destroyed, Ember 1 counter)"); yield break; }
                Check();
                yield return WaitSeconds(0.5f);   // let the kneel turn land before the shot
                yield return MovePointer(ParkPoint());
                Shot($"v11-04-oblique-after-fight-{zoom.Magnification:0.00}x");

                // ===== 9. R: everything home in one press =====
                string preR = Fingerprint();
                yield return QueueKeyPress(Key.R);
                bool home = zoom.IsAtOverview && (cam.transform.position - zoom.HomePosition).sqrMagnitude < 1e-10f
                            && Quaternion.Angle(zoom.HomeRotation, cam.transform.rotation) < 1e-4f
                            && Mathf.Abs(zoom.Yaw) < 1e-6f && Mathf.Abs(zoom.Pitch - zoom.HomePitch) < 1e-6f;
                Debug.Log($"{Tag} 9. R: atOverview={zoom.IsAtOverview} yaw={zoom.Yaw} pitch={zoom.Pitch:F3} "
                          + $"camPos={cam.transform.position:F3} stateIdentical={preR == Fingerprint()}");
                if (!home || preR != Fingerprint()) { Fail("R did not restore the full home pose cleanly"); yield break; }
                Check();
                yield return Click(AimAt(Ashward), MouseButton.Left);
                if (!demo.HasSelection || demo.SelectedId != state.GetSpaceAt(Ashward).Cards.Top)
                { Fail("after R a left click did not select Ashward Sentinel"); yield break; }
                Check();
                yield return MovePointer(ParkPoint());
                Shot("v11-05-after-R-overview");

                Debug.Log($"{Tag} shots: {(shots.Count == 0 ? "NONE (no graphics device)" : string.Join(", ", shots))}");
                Debug.Log($"{Tag} route=QUEUED-INPUT-EVENTS (pointer, left/right/middle buttons, wheel, W/A/S/D, R)");
                Debug.Log($"{Tag} DONE ok=true checks={checks} keyPanFrames={zoom.KeyPanFrames} orbits={zoom.OrbitStarts} "
                          + $"orbitMoves={zoom.OrbitMoves} blockedOrbits={zoom.BlockedOrbitStarts} executed={demo.ExecutedActionCount}");
                Cleanup();
                Application.Quit(0);
            }

            // ---------------- checks ----------------

            private void Check() => checks++;

            /// Holds `key` and checks the view moved along the camera heading
            /// (or its right) projected on the board, with no zoom or turn.
            private IEnumerator ExpectKey(Key key, bool sideways, float sign, string when)
            {
                if (failed) yield break;
                var up = zoom.BoardUp;
                var heading = LedgeBoardZoom.BoardHeading(cam.transform.rotation, up);
                var expect = (sideways ? Vector3.Cross(up, heading).normalized : heading) * sign;
                var c0 = zoom.Center;
                float h0 = Height();
                var r0 = cam.transform.rotation;
                yield return LedgeSmokeKeyPan.Hold(keyboard, new[] { key }, 0.25f);
                var moved = zoom.Center - c0;
                float along = moved.sqrMagnitude > 1e-12f ? Vector3.Dot(moved.normalized, expect) : 0f;
                Debug.Log($"{Tag}    {key} @ {when} (yaw {zoom.Yaw:F1}, {zoom.MagnificationLabel}): moved {moved.magnitude:F3} "
                          + $"along-expected={along:F4} heightChange={Height() - h0:F6} turn={Quaternion.Angle(r0, cam.transform.rotation):F5}");
                if (moved.magnitude < 1e-3f || along < 0.99f || Mathf.Abs(Height() - h0) > 1e-4f
                    || Quaternion.Angle(r0, cam.transform.rotation) > 1e-3f)
                { Fail($"{key} @ {when} did not pan the view {(sideways ? "sideways" : "along the heading")} relative to the camera"); yield break; }
                Check();
            }

            private bool ExpectPivot(Vector3 pivot, float dist, string when)
            {
                bool hit = LedgeBoardPicker.TryHitBoardPlane(controller, cam, cam.pixelRect.center, out var centre);
                bool ok = Vector3.Distance(pivot, zoom.Center) < 1e-4f && hit && Vector3.Distance(centre, pivot) < 2e-3f
                          && Mathf.Abs(Vector3.Distance(cam.transform.position, pivot) - dist) < 2e-3f;
                if (!ok) { Fail($"{when}: the turn/tilt pivot drifted"); return false; }
                Check();
                return true;
            }

            private bool ExpectAboveBoard(string when)
            {
                var t = cam.transform;
                var board = controller.transform;
                bool ok = zoom.Pitch >= LedgeBoardZoom.MinPitch - 1e-4f && zoom.Pitch <= LedgeBoardZoom.MaxPitch + 1e-4f
                          && Height() > 0.5f && Vector3.Dot(t.up, board.up) > 0f && Vector3.Dot(t.forward, board.up) < 0f;
                if (!ok) { Fail($"{when}: the camera is not safely above and looking down at the board"); return false; }
                Check();
                return true;
            }

            private float Height() => Vector3.Dot(cam.transform.position - controller.transform.position, controller.transform.up);

            /// Turn, cards (position, posture, move, counters), the mouse
            /// selection/menu/markers and the keyboard path's list and target.
            private string Fingerprint()
            {
                var sb = new StringBuilder();
                sb.Append("turn=").Append(state.TurnNumber).Append(" step=").Append(state.TurnStep)
                  .Append(" active=").Append(state.ActivePlayerIndex).Append('\n');
                var ids = new List<LedgeCardId>(state.CardStates.Keys);
                ids.Sort((a, b) => a.Value.CompareTo(b.Value));
                foreach (var id in ids)
                {
                    var cs = state.CardStates[id];
                    sb.Append(id.Value).Append('@').Append(cs.Position.ZoneId).Append('/').Append(cs.Position.SpaceId)
                      .Append(' ').Append(cs.Orientation).Append(" moved=").Append(cs.HasUsedFreeMove)
                      .Append(" d").Append(cs.Energy.DarkCount).Append(" l").Append(cs.Energy.LightCount).Append('\n');
                }
                sb.Append("sel=").Append(demo.HasSelection);
                if (demo.HasSelection) sb.Append(':').Append(demo.SelectedId.Value);
                sb.Append(" menu=").Append(demo.IsMenuOpen).Append(" executed=").Append(demo.ExecutedActionCount)
                  .Append(" markers=").Append(demo.Markers.Count)
                  .Append(" kbOpen=").Append(fight.IsSelectionOpen).Append(" kbHighlight=").Append(fight.HighlightedIndex)
                  .Append(" layout=").Append(fight.Layout);
                return sb.ToString();
            }

            // ---------------- geometry ----------------

            private float BoardRight() => LedgeHudGutter.LeftEdgePixels(Screen.width, Screen.height);

            /// A space's DISPLAYED position (its world position through the
            /// live camera) — never the picker's answer.
            private Vector2 ScreenOfAny(LedgePosition pos)
            {
                if (!controller.TryGetSpaceWorldPosition(pos, out var w))
                    throw new InvalidOperationException($"no world position for {pos}");
                var sp = cam.WorldToScreenPoint(w);
                return new Vector2(sp.x, sp.y);
            }

            /// An aim point for a click: the displayed position, required to be
            /// in the board region; the picker is then CHECKED against it.
            private Vector2 AimAt(LedgePosition pos)
            {
                var p = ScreenOfAny(pos);
                bool inRegion = p.x >= 2f && p.y >= 2f && p.x <= Screen.width - 2f && p.y <= Screen.height - 2f
                                && !demo.IsPointerOverHud(p);
                if (!inRegion) throw new InvalidOperationException($"{pos} is not in the board region ({p})");
                if (!LedgeBoardPicker.TryPick(controller, cam, p, out var picked) || picked != pos)
                    throw new InvalidOperationException($"the displayed point {p} picks {picked}, not {pos}");
                return p;
            }

            private Vector2 Mid(LedgePosition a, LedgePosition b) => Vector2.Lerp(ScreenOfAny(a), ScreenOfAny(b), 0.5f);

            private Vector2 SeamPoint() => Mid(Ember, Cinder);

            /// Over the HUD panel: the hover tip is suppressed there, so no
            /// tooltip lands in a shot.
            private Vector2 ParkPoint() => new(Screen.width - 12f, Screen.height * 0.5f);

            private IEnumerator WaitSeconds(float seconds)
            {
                float until = Time.realtimeSinceStartup + seconds;
                while (Time.realtimeSinceStartup < until) yield return null;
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

            private IEnumerator QueueKeyPress(Key key)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                yield return null;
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

            private IEnumerator MiddleDrag(Vector2 from, Vector2 to, int steps)
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = from }.WithButton(MouseButton.Middle, true));
                yield return null;
                for (int i = 1; i <= steps; i++)
                {
                    var q = Vector2.Lerp(from, to, i / (float)steps);
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = q }.WithButton(MouseButton.Middle, true));
                    yield return null;
                }
                InputSystem.QueueStateEvent(mouse, new MouseState { position = to });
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
                Debug.Log($"{Tag} capture dir={shotDir} size={ShotWidth}x{ShotHeight} (Screen {Screen.width}x{Screen.height}) "
                          + $"device={SystemInfo.graphicsDeviceType}");
            }

            /// Renders the production camera into an offscreen texture. The HUD
            /// canvases are switched to camera space for the shot only (an
            /// overlay canvas is not part of an offscreen camera render).
            /// Logs provenance, the pose and two blank-frame guards (distinct
            /// colours, luma standard deviation).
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

                var px = tex.GetPixels32();
                var colours = new HashSet<int>();
                double sum = 0, sumSq = 0;
                for (int i = 0; i < px.Length; i++)
                {
                    var c = px[i];
                    colours.Add((c.r << 16) | (c.g << 8) | c.b);
                    double luma = 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b;
                    sum += luma;
                    sumSq += luma * luma;
                }
                double mean = sum / px.Length;
                double std = Math.Sqrt(Math.Max(0.0, sumSq / px.Length - mean * mean));

                string path = Path.Combine(shotDir, name + ".png").Replace('\\', '/');
                File.WriteAllBytes(path, ImageConversion.EncodeToPNG(tex));
                shots.Add(path);
                Debug.Log($"{Tag} SHOT {path} provenance=real in-game (offscreen render of the shipped player's production camera) "
                          + $"res={ShotWidth}x{ShotHeight} zoom={zoom.MagnificationLabel} yaw={zoom.Yaw:F1} pitch={zoom.Pitch:F1} "
                          + $"camPos={cam.transform.position:F3} centre={zoom.Center:F3} selected={demo.HasSelection} "
                          + $"distinctColours={colours.Count} lumaStd={std:F2}");
                if (colours.Count < 64 || std < 4.0) Fail($"shot {name} looks blank (colours {colours.Count}, luma std {std:F2})");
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
                return Path.Combine(Application.temporaryCachePath, "ledge-v11-shots");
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
