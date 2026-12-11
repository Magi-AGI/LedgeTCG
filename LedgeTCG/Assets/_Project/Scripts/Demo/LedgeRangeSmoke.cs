using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Magi.LedgeBoardGame.Board;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Magi.LedgeTCG.Demo
{
    /// Headless verification of the v10 slice (CP025) in the SHIPPED player,
    /// driven only by queued input events (pointer, buttons, wheel, keys):
    ///
    ///   * range counted in rows from each side's RELATIVE front — the faint
    ///     threat band, the brackets and the refusals, for the normal board,
    ///     the equal retreat (key 1), the screened Brute (key 2), range 2
    ///     (key 3), a depth-1 attacker, and the reset (key 0);
    ///   * the two-way exchange and the preferred-outcome cue;
    ///   * energy as board-game counter discs on the card, travelling with it.
    ///
    /// Inert unless `-ledgeRangeSmoke` is on the command line. Optional
    /// `-ledgeRangeShotOut <dir>` captures PNGs from the production camera.
    public static class LedgeRangeSmoke
    {
        public const string Flag = "-ledgeRangeSmoke";
        public const string ShotOutArg = "-ledgeRangeShotOut";
        private const string Tag = "[LedgeRangeSmoke]";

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
            var go = new GameObject("LedgeRangeSmokeDriver") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Driver>();
            Debug.Log($"{Tag} driver attached (flag {Flag} present)");
        }

        private sealed class Driver : MonoBehaviour
        {
            private const int W = LedgeFightDemo.ZoneWidth;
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
                if (state == null || cam == null || zoom == null || demo.Overlay == null)
                { Fail("no state / camera / zoom / overlay"); yield break; }
                if (cam.pixelWidth <= 1 || cam.pixelHeight <= 1)
                { Fail("degenerate viewport"); yield break; }
                SetUpDevices();
                SetUpCapture();

                var ember = LedgeFightDemo.AttackerPosition;
                var sentinel = LedgeFightDemo.OwnAllyPosition;
                var cinder = LedgeFightDemo.SeamEnemyPosition;
                var brute = LedgeFightDemo.OffSeamEnemyPosition;
                LogCosts();
                yield return MovePointer(new Vector2(20f, 20f));
                Shot("v10-01-overview");

                // ===== 1. normal board: Sentinel's band, brackets, outcome cue =====
                yield return Click(ScreenOf(sentinel), MouseButton.Left);
                var sentinelId = TopAt(sentinel);
                if (!demo.HasSelection || demo.SelectedId != sentinelId) { Fail("could not select Ashward Sentinel"); yield break; }
                LogMarkers("1. normal board, Ashward Sentinel selected");
                if (!ExpectTargets(new[] { cinder, brute }, "normal board")) yield break;
                if (!ExpectCue(cinder, 1, "you survive, it's destroyed")) yield break;
                if (!ExpectCue(brute, 2, "both destroyed")) yield break;
                if (!ExpectBand(W, 6, "normal board: Bob's front line")) yield break;
                if (!NoOcclusion("normal, overview")) yield break;
                yield return HoverExpect(cinder, LedgeReasonKind.FightLegalEnemy,
                    new[] { "in range", "Ashward Sentinel survives", "both strike together", "provisional" });
                if (failed) yield break;
                yield return HoverExpect(brute, LedgeReasonKind.FightLegalEnemy,
                    new[] { "Ashward Sentinel is DESTROYED", "Ashfang Brute is DESTROYED" });
                if (failed) yield break;
                yield return Frame(new[] { ember, sentinel, cinder, brute }, 5);
                if (!NoOcclusion($"normal, {zoom.MagnificationLabel}")) yield break;
                yield return MovePointer(ParkPoint());
                Shot($"v10-02-normal-band-brackets-cue-{zoom.Magnification:0.00}x");
                yield return QueueKeyPress(Key.R);

                // ===== 2. the Fight: two-way, counters on the card =====
                int executed = demo.ExecutedActionCount;
                yield return Click(ScreenOf(cinder), MouseButton.Right);
                var fought = state.LastFight;
                var sentinelState = state.GetCardState(sentinelId);
                Debug.Log($"{Tag} 2. FIGHT Sentinel -> Cinderlink: executed+{demo.ExecutedActionCount - executed} "
                          + $"cinderGone={!state.GetSpaceAt(cinder).IsOccupied} sentinelCounters={sentinelState.Energy.DarkCount} "
                          + $"order={fought?.Order} reason={fought?.OrderReason} status=\"{demo.StatusLine}\"");
                if (demo.ExecutedActionCount != executed + 1 || fought == null || state.GetSpaceAt(cinder).IsOccupied
                    || sentinelState.Energy.DarkCount != 1 || fought.Order != LedgeStrikeOrder.Simultaneous)
                { Fail("the Sentinel's Fight with Cinderlink did not resolve as the rules require"); yield break; }
                Check();
                if (!ExpectDiscs(sentinelId, 1, "after the Fight")) yield break;
                // Let the kneel rotation land first: batchmode frames outrun
                // the card tween, and a mid-turn card can carry its counter
                // strip out of the frame.
                yield return WaitSeconds(0.5f);
                yield return Frame(new[] { sentinel, brute }, 8);
                if (!NoOcclusion($"after Fight, {zoom.MagnificationLabel}")) yield break;
                yield return MovePointer(ParkPoint());
                Shot($"v10-03-band-bracket-cue-and-counter-{zoom.Magnification:0.00}x");
                yield return QueueKeyPress(Key.R);

                // ===== 3. a step carries the counter =====
                var stepTo = Alice(5, 6);
                yield return Click(ScreenOf(stepTo), MouseButton.Right);
                yield return WaitSeconds(0.5f);
                Debug.Log($"{Tag} 3. STEP Sentinel -> {Describe(stepTo)}: at={Describe(state.GetCardState(sentinelId).Position)} "
                          + $"newHex={state.DarkCountAt(stepTo)} oldHex={state.DarkCountAt(sentinel)} status=\"{demo.StatusLine}\"");
                if (state.GetCardState(sentinelId).Position != stepTo || state.DarkCountAt(stepTo) != 1
                    || state.DarkCountAt(sentinel) != 0)
                { Fail("the counter did not travel with the stepping card"); yield break; }
                Check();
                if (!ExpectDiscs(sentinelId, 1, "after the step")) yield break;
                if (!ExpectViewAt(sentinelId, stepTo)) yield break;
                yield return Frame(new[] { sentinel, stepTo, brute }, 8);
                yield return MovePointer(ParkPoint());
                Shot($"v10-04-counter-travelled-{zoom.Magnification:0.00}x");
                yield return QueueKeyPress(Key.R);

                // ===== 4. key 1: equal retreat =====
                yield return Key1(Key.Digit1, LedgeDemoLayout.EqualRetreat);
                if (failed) yield break;
                yield return Click(ScreenOf(Alice(4, 5)), MouseButton.Left);
                LogMarkers("4. equal retreat, Sentinel selected");
                if (!ExpectTargets(new[] { Bob(3, 5), Bob(4, 5) }, "equal retreat")) yield break;
                if (!ExpectBand(2 * W, 5, "equal retreat: Bob's front (row 5) and the empty row ahead")) yield break;
                yield return Frame(new[] { Alice(3, 5), Alice(4, 5), Bob(3, 5), Bob(4, 5) }, 5);
                yield return MovePointer(ParkPoint());
                Shot($"v10-05-equal-retreat-{zoom.Magnification:0.00}x");
                yield return QueueKeyPress(Key.R);

                // ===== 5. key 2: screened Brute; key 3: range 2 =====
                yield return Key1(Key.Digit2, LedgeDemoLayout.ScreenedBrute);
                if (failed) yield break;
                var screenedCinder = Bob(3, 5);
                yield return Click(ScreenOf(sentinel), MouseButton.Left);
                LogMarkers("5. screened Brute, Sentinel range 1");
                if (!ExpectTargets(new[] { brute }, "screened, range 1")) yield break;
                if (!ExpectBand(W, 6, "screened, range 1")) yield break;
                yield return HoverExpect(screenedCinder, LedgeReasonKind.OutOfRange,
                    new[] { "behind Bob's front line", "Ashfang Brute in front of it", "need range 2" });
                if (failed) yield break;
                yield return Frame(new[] { sentinel, brute, screenedCinder }, 5);
                yield return MovePointer(ParkPoint());
                Shot($"v10-06-screened-range1-{zoom.Magnification:0.00}x");
                yield return QueueKeyPress(Key.R);

                yield return QueueKeyPress(Key.Digit3);
                Debug.Log($"{Tag}    key 3: range={state.GetCardState(TopAt(sentinel)).Range} status=\"{demo.StatusLine}\"");
                if (state.GetCardState(TopAt(sentinel)).Range != 2) { Fail("key 3 did not give the Sentinel range 2"); yield break; }
                LogMarkers("5b. screened Brute, Sentinel range 2");
                if (!ExpectTargets(new[] { brute, screenedCinder }, "screened, range 2")) yield break;
                if (!ExpectBand(2 * W, 5, "screened, range 2: one row deeper")) yield break;
                yield return Frame(new[] { sentinel, brute, screenedCinder }, 5);
                yield return MovePointer(ParkPoint());
                Shot($"v10-07-screened-range2-{zoom.Magnification:0.00}x");
                yield return QueueKeyPress(Key.R);

                // ===== 6. key 0, then Lake's headline rule: depth 1, range 1 =====
                yield return Key1(Key.Digit0, LedgeDemoLayout.Normal);
                if (failed) yield break;
                if (state.CardStates.Count != 4 || state.LastFight != null)
                { Fail("key 0 did not restore a fresh normal board"); yield break; }
                foreach (var cs in state.CardStates.Values)
                    if (!cs.Energy.IsEmpty || cs.Orientation != LedgeOrientation.FaceUpUpright || cs.Range != 1)
                    { Fail("key 0 left a card damaged, posed or ranged"); yield break; }
                Check();
                yield return Click(ScreenOf(ember), MouseButton.Left);
                var emberId = TopAt(ember);
                var behind = Alice(3, 5);
                yield return Click(ScreenOf(behind), MouseButton.Right);   // Ember steps back behind its front line
                if (state.GetCardState(emberId).Position != behind) { Fail("Ember did not step back"); yield break; }
                Check();
                yield return WaitSeconds(0.5f);   // let the card's move tween land before any shot
                if (!ExpectViewAt(emberId, behind)) yield break;
                LogMarkers("6. Ember one row behind its front line, range 1");
                if (!ExpectTargets(Array.Empty<LedgePosition>(), "depth 1, range 1")) yield break;
                if (!ExpectBand(0, -1, "depth 1, range 1: nothing across")) yield break;
                yield return HoverExpect(cinder, LedgeReasonKind.OutOfRange,
                    new[] { "behind your front line", "range 1 is used up", "whatever the other side does" });
                if (failed) yield break;
                yield return QueueKeyPress(Key.Digit3);
                LogMarkers("6b. Ember range 2");
                if (!ExpectTargets(new[] { cinder, brute }, "depth 1, range 2")) yield break;
                if (!ExpectBand(W, 6, "depth 1, range 2: Bob's front line again")) yield break;
                yield return Frame(new[] { behind, sentinel, cinder, brute }, 5);
                yield return MovePointer(ParkPoint());
                Shot($"v10-08-depth1-range2-{zoom.Magnification:0.00}x");
                yield return QueueKeyPress(Key.R);

                // ===== 7. a mutual destruction; the HUD survives =====
                yield return Key1(Key.Digit0, LedgeDemoLayout.Normal);
                if (failed) yield break;
                yield return Click(ScreenOf(ember), MouseButton.Left);
                emberId = TopAt(ember);
                yield return Click(ScreenOf(brute), MouseButton.Right);
                yield return null;
                Debug.Log($"{Tag} 7. FIGHT Ember -> Ashfang Brute: emberGone={!state.CardStates.ContainsKey(emberId)} "
                          + $"bruteGone={!state.GetSpaceAt(brute).IsOccupied} status=\"{demo.StatusLine}\"");
                if (state.CardStates.ContainsKey(emberId) || state.GetSpaceAt(brute).IsOccupied
                    || !fight.HudText.Contains("DESTROYED"))
                { Fail("the mutual destruction did not resolve, or the HUD did not report it"); yield break; }
                Check();
                yield return MovePointer(ParkPoint());
                Shot("v10-09-mutual-destruction");

                Debug.Log($"{Tag} keyboard HUD:\n{fight.HudText}");
                Debug.Log($"{Tag} mouse HUD:\n{demo.HudText}");
                Debug.Log($"{Tag} shots: {(shots.Count == 0 ? "NONE (no graphics device)" : string.Join(", ", shots))}");
                Debug.Log($"{Tag} route=QUEUED-INPUT-EVENTS (pointer, left/right/middle buttons, wheel, keys 0-3, R)");
                Debug.Log($"{Tag} DONE ok=true checks={checks} executed={demo.ExecutedActionCount}");
            }

            // ---------------- expectations ----------------

            private void Check() => checks++;

            private void LogCosts()
            {
                foreach (var cs in state.CardStates.Values)
                    Debug.Log($"{Tag} card {fight.DisplayNameOf(cs.Id)}: cost={LedgeFightResolution.CostWords(cs.EnergyCost)} "
                              + $"light={cs.Light} dark={cs.Dark} range={cs.Range} at {Describe(cs.Position)}");
            }

            private IEnumerator Key1(Key key, LedgeDemoLayout expected)
            {
                int version = controller.BoardVersion;
                yield return QueueKeyPress(key);
                state = controller.State;
                Debug.Log($"{Tag} key {key}: layout={fight.Layout} boardVersion {version} -> {controller.BoardVersion}");
                LogCosts();
                if (fight.Layout != expected || controller.BoardVersion <= version || !fight.DemoReady)
                    Fail($"key {key} did not rebuild the board as {expected}");
                else Check();
            }

            private bool ExpectTargets(LedgePosition[] expected, string when)
            {
                var got = new List<LedgePosition>();
                foreach (var c in controller.GetFightTargets(demo.SelectedId)) got.Add(c.Position);
                int brackets = 0;
                foreach (var m in demo.Markers) if (m.IsAttack) brackets++;
                bool ok = got.Count == expected.Length && brackets == expected.Length;
                foreach (var e in expected) if (!got.Contains(e)) ok = false;
                Debug.Log($"{Tag}    targets @ {when}: [{string.Join(", ", got.ConvertAll(Describe))}] brackets={brackets}");
                if (!ok) { Fail($"{when}: expected {expected.Length} bracketed target(s)"); return false; }
                Check();
                return true;
            }

            private bool ExpectCue(LedgePosition pos, int place, string cue)
            {
                LedgeBoardMarker? found = null;
                foreach (var m in demo.Markers) if (m.Position == pos) found = m;
                if (!found.HasValue || !found.Value.IsAttack || found.Value.PreferencePlace != place
                    || !found.Value.Label.Contains(cue))
                { Fail($"{Describe(pos)}: expected place {place} with cue '{cue}', got '{found?.Label}'"); return false; }
                Check();
                return true;
            }

            /// Expect `count` band hexes, all on the other board, all at rows
            /// >= `minRow` (the band runs from that board's front line forward).
            private bool ExpectBand(int count, int minRow, string when)
            {
                var band = demo.Overlay.BandPositions;
                bool ok = demo.Overlay.VisibleBandCount == count;
                foreach (var p in band)
                    if (p.ZoneId != 1 || state.GetSpaceAt(p).Row < minRow) ok = false;
                Debug.Log($"{Tag}    band @ {when}: {demo.Overlay.VisibleBandCount} hexes (expected {count})");
                if (!ok) { Fail($"band @ {when}: {demo.Overlay.VisibleBandCount} hexes, expected {count} at rows >= {minRow}"); return false; }
                Check();
                return true;
            }

            private bool ExpectDiscs(LedgeCardId id, int dark, string when)
            {
                if (!controller.TryGetCardView(id, out var view) || view == null || view.Counters == null)
                { Fail($"{when}: no counter view"); return false; }
                var c = view.Counters;
                bool sprites = true;
                foreach (var d in c.ActiveDiscs)
                    if (d.sprite != LedgeSpriteFactory.Counter || d.color != LedgePalette.CounterDark) sprites = false;
                Debug.Log($"{Tag}    counters @ {when}: showing={c.IsShowing} darkDiscs={c.DarkDiscs} lightDiscs={c.LightDiscs} "
                          + $"boardGameCounterSprite+palette={sprites}");
                if (!c.IsShowing || c.DarkDiscs != dark || c.LightDiscs != 0 || !sprites)
                { Fail($"{when}: the card does not draw {dark} board-game counter disc(s)"); return false; }
                Check();
                return true;
            }

            private bool ExpectViewAt(LedgeCardId id, LedgePosition pos)
            {
                if (!controller.TryGetCardView(id, out var view) || !controller.TryGetSpaceWorldPosition(pos, out var w))
                { Fail("no view or hex position"); return false; }
                float d = Vector2.Distance(new Vector2(view.transform.position.x, view.transform.position.z), new Vector2(w.x, w.z));
                Debug.Log($"{Tag}    card view at the new hex: distance={d:F3}");
                if (d > 0.02f) { Fail("the card view did not arrive at its new hex"); return false; }
                Check();
                return true;
            }

            private IEnumerator HoverExpect(LedgePosition pos, LedgeReasonKind kind, string[] contains)
            {
                yield return MovePointer(ScreenOf(pos));
                yield return null;
                var r = demo.HoverReason;
                Debug.Log($"{Tag}    hover {Describe(pos)}: kind={r.Kind} legal={r.Legal} text=\"{r.Text.Replace("\n", " / ")}\"");
                if (r.Kind != kind) { Fail($"expected {kind} at {Describe(pos)}, got {r.Kind}"); yield break; }
                if (r.Legal != (demo.OptionsFor(pos).Count > 0)) { Fail("the reason disagrees with the engine"); yield break; }
                foreach (var c in contains)
                    if (!r.Text.Contains(c)) { Fail($"reason text lacks \"{c}\": {r.Text}"); yield break; }
                Check();
            }

            private bool NoOcclusion(string when)
            {
                bool occluded = demo.Overlay.TryFindOcclusion(controller, out var detail);
                Debug.Log($"{Tag}    non-occlusion @ {when}: {(occluded ? "FAILED " + detail : "clear")}");
                if (occluded) { Fail($"{when}: a reticule covers a card: {detail}"); return false; }
                Check();
                return true;
            }

            private void LogMarkers(string when)
            {
                var sb = new StringBuilder();
                foreach (var m in demo.Markers)
                    sb.Append($"\n{Tag}      {m.Kind,-18} {Describe(m.Position),-36} \"{m.Label.Replace("\n", " / ")}\""
                              + (m.IsAttack ? $" place={m.PreferencePlace} sharedBy={m.SharedBy}" : ""));
                Debug.Log($"{Tag} {when}: {demo.Markers.Count} markers, band {demo.Overlay.VisibleBandCount}{sb}");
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

            /// A player's framing: wheel notches over the group, then (v11)
            /// W/A/S/D until the group sits at the board area's centre.
            private IEnumerator Frame(LedgePosition[] group, int notches)
            {
                if (!zoom.IsAtOverview) yield return QueueKeyPress(Key.R);
                var c = GroupCentre(group);
                for (int i = 0; i < notches; i++) yield return Scroll(c, +1f);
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

            /// Over the HUD panel: the hover tip is suppressed there, so no
            /// tooltip lands in a shot.
            private Vector2 ParkPoint() =>
                new(Screen.width - 12f, Screen.height * 0.5f);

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

            /// Renders the production camera into an offscreen texture. The HUD
            /// canvases are switched to camera space for the shot only (an
            /// overlay canvas is not part of an offscreen camera render).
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
                Debug.Log($"{Tag} SHOT {path} zoom={zoom.MagnificationLabel} camPos={cam.transform.position:F3}");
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
                return Path.Combine(Application.temporaryCachePath, "ledge-v10-shots");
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
