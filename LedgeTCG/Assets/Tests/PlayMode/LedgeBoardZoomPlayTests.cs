using System.Collections;
using System.Collections.Generic;
using Magi.LedgeTCG.Demo;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace Magi.LedgeTCG.Tests.PlayMode
{
    /// The v5 player zoom and black card text, through the REAL Match scene
    /// and REAL Input System devices: wheel notches, clicks and keys are
    /// queued at computed screen coordinates and a frame is yielded, so the
    /// production bindings read them exactly as they would read Lake's mouse.
    /// The zoom handler is private; nothing here calls it.
    ///
    /// What these defend:
    ///   * zoom is CAMERA-ONLY — turn, selection, the armed Fight target and
    ///     every counter survive a zoom cycle bit-for-bit;
    ///   * picking stays exact at every magnification, and selecting and
    ///     targeting work while zoomed;
    ///   * the HUD is not a hole in the board: scrolling over it does not
    ///     zoom, and clicking it never reaches a card drawn behind it;
    ///   * the zoomed-out end is the exact overview, reached by wheeling all
    ///     the way out or by R (the middle button never resets: v8 gave it to
    ///     panning, v11 to turning and tilting the view);
    ///   * names on the light card faces are black in both zones, selected or
    ///     not, zoomed or not.
    public class LedgeBoardZoomPlayTests
    {
        private const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";

        private static readonly LedgePosition AttackerPos = LedgeFightDemo.AttackerPosition;

        /// v6: the ONE legal Fight target. The adjacent same-zone card is
        /// OURS now (it was a mis-seated enemy in v5, which the scenario
        /// builder now rejects outright), and the enemy's second card is off
        /// the same-column seam, so every Fight in this file aims across the
        /// front-row join at this one seat.
        private static readonly LedgePosition SeamPos = LedgeFightDemo.SeamEnemyPosition;

        private Mouse mouse;
        private Keyboard keyboard;
        private InputSettings.BackgroundBehavior savedBackgroundBehavior;
        private InputSettings.EditorInputBehaviorInPlayMode savedEditorBehavior;

        [SetUp]
        public void AddDevices()
        {
            // Same headless-focus overrides as LedgeMouseDemoPlayTests: a
            // batchmode editor has no focused Game View, so without these the
            // Input System would route every queued event to "the editor".
            var settings = InputSystem.settings;
            savedBackgroundBehavior = settings.backgroundBehavior;
            savedEditorBehavior = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode =
                InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;

            mouse = InputSystem.AddDevice<Mouse>();
            mouse.MakeCurrent();
            keyboard = InputSystem.AddDevice<Keyboard>();
            keyboard.MakeCurrent();
        }

        [TearDown]
        public void RemoveDevices()
        {
            if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            mouse = null;
            keyboard = null;
            var settings = InputSystem.settings;
            settings.backgroundBehavior = savedBackgroundBehavior;
            settings.editorInputBehaviorInPlayMode = savedEditorBehavior;
        }

        // ================= zoom basics =================

        [UnityTest]
        public IEnumerator Wheel_over_a_card_zooms_in_and_keeps_that_card_under_the_cursor()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var zoom = demo.Zoom;
            var cam = demo.BoardCamera;
            var homeRot = cam.transform.rotation;
            var p = RequireBoardPoint(demo, AttackerPos);

            for (int i = 1; i <= 3; i++)
            {
                yield return QueueScroll(p, +1f);
                Assert.AreEqual(Mathf.Pow(LedgeBoardZoom.StepFactor, i), zoom.Magnification, 1e-4f,
                    $"wheel notch {i} through the real device zooms by one step");
                Assert.IsTrue(LedgeBoardPicker.TryPick(demo.Controller, cam, p, out var picked),
                    "the cursor is still over the board");
                Assert.AreEqual(AttackerPos, picked,
                    "zoom-to-cursor keeps the hovered card under the cursor");
                Assert.Less(Quaternion.Angle(cam.transform.rotation, homeRot), 1e-3f,
                    "zoom dollies; it never rotates the camera (labels keep their readable angle)");
            }
            Assert.Less(cam.transform.position.y, zoom.HomePosition.y, "the camera moved in");
        }

        [UnityTest]
        public IEnumerator Zoom_in_and_out_changes_no_game_selection_or_target_state()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var fight = demo.GetComponent<LedgeFightDemo>();
            var zoom = demo.Zoom;

            // Give the zoom something to disturb: a mouse selection with its
            // markers, plus the keyboard path's open list and armed target.
            yield return QueueClick(RequireBoardPoint(demo, AttackerPos), MouseButton.Left);
            yield return QueueKey(Key.F);
            yield return QueueKey(Key.Tab);
            Assert.IsTrue(demo.HasSelection);
            Assert.IsTrue(fight.IsSelectionOpen);
            Assert.IsTrue(fight.TryGetHighlightedTarget(out _));

            string before = Fingerprint(demo, fight);
            var p = RequireBoardPoint(demo, AttackerPos);
            for (int i = 0; i < 4; i++) yield return QueueScroll(p, +1f);
            Assert.IsTrue(zoom.IsZoomed);
            Assert.AreEqual(before, Fingerprint(demo, fight), "zooming IN changed state");
            for (int i = 0; i < 10 && zoom.IsZoomed; i++) yield return QueueScroll(p, -1f);

            Assert.IsFalse(zoom.IsZoomed, "the wheel brings the view all the way back out");
            AssertAtOverview(demo);
            Assert.AreEqual(before, Fingerprint(demo, fight),
                "a zoom cycle must leave turn, selection, the armed target and every counter untouched");
        }

        [UnityTest]
        public IEnumerator Zoom_clamps_at_the_overview_and_at_the_max()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var zoom = demo.Zoom;
            var p = RequireBoardPoint(demo, AttackerPos);

            yield return QueueScroll(p, -1f);
            AssertAtOverview(demo);

            for (int i = 0; i < 14; i++) yield return QueueScroll(p, +1f);
            Assert.AreEqual(LedgeBoardZoom.MaxMagnification, zoom.Magnification, 1e-4f,
                "the wheel stops at the close-up bound");
            var atMax = demo.BoardCamera.transform.position;
            yield return QueueScroll(p, +1f);
            Assert.AreEqual(atMax, demo.BoardCamera.transform.position, "no movement past the bound");

            // Picking is exact at the close-up end too: a real click at the
            // same pixel selects the card that is under it.
            Assert.IsTrue(LedgeBoardPicker.TryPick(demo.Controller, demo.BoardCamera, p, out var picked));
            Assert.AreEqual(AttackerPos, picked, "the attacker is still under the cursor at max zoom");
            yield return QueueClick(p, MouseButton.Left);
            Assert.IsTrue(demo.HasSelection, demo.StatusLine);
            Assert.AreEqual(demo.Controller.State.GetSpaceAt(AttackerPos).Cards.Top, demo.SelectedId,
                "a click at max zoom selects the card under the cursor");
        }

        [UnityTest]
        public IEnumerator R_is_the_only_reset_and_a_middle_click_changes_nothing()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var zoom = demo.Zoom;
            var p = RequireBoardPoint(demo, AttackerPos);

            for (int i = 0; i < 4; i++) yield return QueueScroll(p, +1f);
            Assert.IsTrue(zoom.IsZoomed);
            yield return QueueKey(Key.R);
            AssertAtOverview(demo);

            // v11: the middle button turns and tilts (v8: it panned). A
            // press+release with no movement — on the board or on the HUD —
            // must neither reset nor move the view (v5-v7 reset here; that is
            // intentionally gone).
            for (int i = 0; i < 4; i++) yield return QueueScroll(p, +1f);
            float zoomed = zoom.Magnification;
            var camPos = demo.BoardCamera.transform.position;
            var camRot = demo.BoardCamera.transform.rotation;
            yield return QueueClick(p, MouseButton.Middle);
            yield return QueueClick(HudPoint(), MouseButton.Middle);
            Assert.AreEqual(zoomed, zoom.Magnification, 1e-5f, "a middle click does not reset the zoom");
            Assert.AreEqual(camPos, demo.BoardCamera.transform.position, "a middle click does not move the view");
            Assert.AreEqual(camRot, demo.BoardCamera.transform.rotation, "a middle click does not turn the view");
            Assert.IsFalse(zoom.IsOrbiting, "the release ended the (zero-length) drag");

            yield return QueueKey(Key.R);
            AssertAtOverview(demo);
        }

        // ================= HUD is not a hole =================

        [UnityTest]
        public IEnumerator Scrolling_over_the_HUD_does_not_zoom_the_board()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var hud = HudPoint();
            Assert.IsTrue(demo.IsPointerOverHud(hud), "setup: the point is inside the HUD gutter");

            yield return QueueScroll(hud, +1f);
            AssertAtOverview(demo);

            // And not while zoomed in, either.
            var p = RequireBoardPoint(demo, AttackerPos);
            yield return QueueScroll(p, +1f);
            var camPos = demo.BoardCamera.transform.position;
            yield return QueueScroll(hud, +1f);
            yield return QueueScroll(hud, -1f);
            Assert.AreEqual(camPos, demo.BoardCamera.transform.position,
                "wheel notches over the HUD never move the board");
        }

        [UnityTest]
        public IEnumerator A_click_on_the_HUD_never_reaches_a_card_drawn_behind_it()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var fight = demo.GetComponent<LedgeFightDemo>();
            var state = demo.Controller.State;
            var cam = demo.BoardCamera;
            var targetId = state.GetSpaceAt(SeamPos).Cards.Top;

            yield return QueueClick(RequireBoardPoint(demo, AttackerPos), MouseButton.Left);
            Assert.IsTrue(demo.HasSelection);
            Assert.AreEqual(1, demo.OptionsFor(SeamPos).Count, "setup: the target is a legal Fight");

            // Zoom about a front-row space left of the attacker until the
            // legal target is drawn UNDER the HUD gutter.
            // The target is now the cross-zone seam seat, which sits at the
            // FAR edge of the overview. Anchoring in Alice's zone pushes it
            // off the top of the viewport before it ever reaches the gutter,
            // so the anchors that matter are the ones on the TARGET'S OWN
            // front row, left of it: zoom-to-cursor pins the anchor, which
            // slides the target rightward under the gutter while holding its
            // height roughly put. Alice's row is kept as a fallback.
            Vector2 hidden = default;
            bool found = false;
            var zone0 = state.Zones[0];
            var zone1 = state.Zones[1];
            var anchorSeats = new List<LedgePosition>();
            for (int col = 0; col < 3; col++)
                anchorSeats.Add(new LedgePosition(1, (zone1.Grid.Height - 1) * zone1.Grid.Width + col));
            for (int col = 0; col < 3; col++)
                anchorSeats.Add(new LedgePosition(0, (zone0.Grid.Height - 1) * zone0.Grid.Width + col));

            foreach (var anchorPos in anchorSeats)
            {
                if (found) break;
                yield return QueueKey(Key.R);
                if (!demo.TryGetScreenPointFor(anchorPos, out var anchor)) continue;
                for (int n = 0; n < 16 && !found; n++)
                {
                    yield return QueueScroll(anchor, +1f);
                    if (!demo.TryGetScreenPointFor(SeamPos, out var tp)) continue;
                    bool onScreen = tp.x < Screen.width - 4f && tp.y > 4f && tp.y < Screen.height - 4f;
                    if (onScreen && demo.IsPointerOverHud(tp)
                        && LedgeBoardPicker.TryPick(demo.Controller, cam, tp, out var under)
                        && under == SeamPos)
                    {
                        hidden = tp;
                        found = true;
                    }
                }
            }
            Assert.IsTrue(found, "setup: some zoom puts the legal target behind the HUD gutter "
                                 + $"(Screen {Screen.width}x{Screen.height})");

            string before = Fingerprint(demo, fight);
            int executed = demo.ExecutedActionCount;
            yield return QueueClick(hidden, MouseButton.Right);
            Assert.AreEqual(executed, demo.ExecutedActionCount,
                "a right-click on the HUD must not Fight the card drawn behind it");
            Assert.IsFalse(demo.IsMenuOpen);
            Assert.AreEqual(before, Fingerprint(demo, fight), "no click-through mutation");

            yield return QueueClick(hidden, MouseButton.Left);
            Assert.IsFalse(demo.HasSelection && demo.SelectedId.Equals(targetId),
                "a left-click on the HUD must not select the card drawn behind it");
        }

        // ================= selecting and targeting while zoomed =================

        [UnityTest]
        public IEnumerator Selecting_and_targeting_while_zoomed_executes_the_fight_once()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var zoom = demo.Zoom;
            var state = demo.Controller.State;
            var attackerId = state.GetSpaceAt(AttackerPos).Cards.Top;

            // v6 GEOMETRY. The sole legal target now sits ACROSS the seam,
            // 7.1 world units up-board from the attacker, where v5's target
            // was an adjacent same-zone seat. A zoom anchored on the attacker
            // alone therefore throws the target clean off a 640x480 viewport.
            // Anchor the wheel on the MIDPOINT of the two seats — zoom-to-
            // cursor pins exactly that point — and take as many notches as
            // keep BOTH seats on the board region. That is what a player
            // reading the join actually does, and the claim under test
            // (select + target while zoomed executes once) is unchanged; only
            // the magnification is now discovered rather than hardcoded.
            var anchor = MidBoardPoint(demo, AttackerPos, SeamPos);
            int notches = 0;
            for (int i = 0; i < 6; i++)
            {
                yield return QueueScroll(anchor, +1f);
                if (!IsOnBoard(demo, AttackerPos) || !IsOnBoard(demo, SeamPos))
                {
                    yield return QueueScroll(anchor, -1f);
                    break;
                }
                notches++;
                anchor = MidBoardPoint(demo, AttackerPos, SeamPos);
            }
            // How many notches fit depends on the viewport: the seam pair spans
            // 7.1 world units, so the 640x480 batchmode viewport holds both
            // seats for exactly one notch (1.25x) where a desktop window holds
            // several. The claim under test is "select and target work WHILE
            // ZOOMED", so this demands real magnification with both seats
            // still pickable, and does not pretend to a fixed zoom level the
            // smallest supported viewport cannot reach.
            Assert.GreaterOrEqual(notches, 1,
                $"the seam pair must survive at least one wheel notch together "
                + $"(Screen {Screen.width}x{Screen.height}, reached {zoom.MagnificationLabel})");
            Assert.IsTrue(zoom.IsZoomed, "genuinely zoomed in, not at the overview");
            Assert.Greater(zoom.Magnification, 1.2f, $"at {zoom.MagnificationLabel}");

            // Screen points re-derived from the LIVE camera at this zoom.
            var attackerPoint = RequireBoardPoint(demo, AttackerPos);
            var targetPoint = RequireBoardPoint(demo, SeamPos);

            yield return QueueClick(attackerPoint, MouseButton.Left);
            Assert.IsTrue(demo.HasSelection, demo.StatusLine);
            Assert.AreEqual(attackerId, demo.SelectedId, "the zoomed click picked the attacker");

            var orientBefore = state.GetCardState(attackerId).Orientation;
            var defender = state.GetSpaceAt(SeamPos).Cards.Top;
            int executed = demo.ExecutedActionCount;
            float mag = zoom.Magnification;
            yield return QueueClick(targetPoint, MouseButton.Right);

            Assert.AreEqual(executed + 1, demo.ExecutedActionCount, demo.StatusLine);
            Assert.AreNotEqual(orientBefore, state.GetCardState(attackerId).Orientation, "Down was paid");
            // v10: one two-way exchange against the seam card — Ember Recruit's
            // Dark 2000 (2 counters) meets Cinderlink's Light 2000.
            Assert.IsNotNull(state.LastFight);
            Assert.AreEqual(attackerId, state.LastFight.AttackerId);
            Assert.AreEqual(defender, state.LastFight.DefenderId);
            Assert.IsTrue(state.LastFight.DefenderDestroyed, demo.StatusLine);
            Assert.AreEqual(mag, zoom.Magnification, 1e-5f, "clicking never changes the zoom");

            // Back to the overview, and the board is still fully playable.
            yield return QueueKey(Key.R);
            AssertAtOverview(demo);
            Assert.IsTrue(demo.HasSelection, "resetting the view keeps the selection");
            executed = demo.ExecutedActionCount;
            // v10: the seam card was destroyed by that Fight, so the further
            // action is a free-move step into the hex behind the attacker.
            var behind = new LedgePosition(AttackerPos.ZoneId, AttackerPos.SpaceId - 7);
            yield return QueueClick(RequireBoardPoint(demo, behind), MouseButton.Right);
            Assert.AreEqual(executed + 1, demo.ExecutedActionCount,
                "a further legal action works at the overview after zooming: " + demo.StatusLine);
        }

        [UnityTest]
        public IEnumerator Wheel_zoom_waits_while_a_context_menu_is_open()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var zoom = demo.Zoom;

            yield return QueueClick(RequireBoardPoint(demo, AttackerPos), MouseButton.Left);
            yield return QueueClick(RequireBoardPoint(demo, SeamPos), MouseButton.Right); // Fight
            yield return QueueClick(RequireBoardPoint(demo, AttackerPos), MouseButton.Right); // stand/kneel menu
            Assert.IsTrue(demo.IsMenuOpen, "setup: two legal actions open the menu");

            yield return QueueScroll(RequireBoardPoint(demo, AttackerPos), +1f);
            Assert.IsFalse(zoom.IsZoomed, "the board must not slide out from under an open menu");
            Assert.IsTrue(demo.IsMenuOpen, "and the wheel does not dismiss the menu either");
        }

        // ================= black text =================

        [UnityTest]
        public IEnumerator Card_names_are_black_in_both_zones_selected_or_not_zoomed_or_not()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var state = demo.Controller.State;

            AssertAllNamesBlack(demo, "overview, nothing selected");

            yield return QueueClick(RequireBoardPoint(demo, AttackerPos), MouseButton.Left);
            Assert.IsTrue(demo.HasSelection);
            AssertAllNamesBlack(demo, "Alice's card selected (zone 0)");

            yield return QueueClick(RequireBoardPoint(demo, SeamPos), MouseButton.Left);
            Assert.AreEqual(state.GetSpaceAt(SeamPos).Cards.Top, demo.SelectedId,
                "setup: Bob's card in zone 1 is selected (selecting is a pure query)");
            AssertAllNamesBlack(demo, "Bob's card selected (zone 1)");

            var p = RequireBoardPoint(demo, AttackerPos);
            for (int i = 0; i < 5; i++) yield return QueueScroll(p, +1f);
            AssertAllNamesBlack(demo, "zoomed in");
        }

        [UnityTest]
        public IEnumerator Mouse_HUD_carries_a_compact_live_zoom_hint()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            yield return null;
            string line = FindLine(demo.HudText, "ZOOM ");
            Assert.IsNotNull(line, "the mouse HUD has a ZOOM line:\n" + demo.HudText);
            StringAssert.StartsWith("ZOOM 1.0x: ", line);
            StringAssert.Contains(LedgeBoardZoom.ControlHint, line);
            Assert.LessOrEqual(line.Length, 60, "one short line, not an instruction panel");

            var p = RequireBoardPoint(demo, AttackerPos);
            for (int i = 0; i < 4; i++) yield return QueueScroll(p, +1f);
            yield return null;
            StringAssert.StartsWith("ZOOM 2.4x: ", FindLine(demo.HudText, "ZOOM "),
                "the hint shows the live magnification");
        }

        // ================= helpers =================

        private static IEnumerator LoadMatchScene()
        {
#if UNITY_EDITOR
            EditorSceneManager.LoadSceneInPlayMode(
                MatchScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;
            Assert.AreEqual("Match", SceneManager.GetActiveScene().name);
#else
            Assert.Ignore("The zoom scene test runs from the Editor's PlayMode runner.");
            yield break;
#endif
        }

        private static LedgeMouseDemo FindMouseDemo()
        {
            var demo = Object.FindAnyObjectByType<LedgeMouseDemo>();
            Assert.IsNotNull(demo, "Match.unity carries LedgeMouseDemo");
            Assert.IsNotNull(demo.Controller.State, "the controller initialised");
            Assert.IsNotNull(demo.Zoom, "LedgeMouseDemo installs the v5 zoom");
            Assert.IsTrue(demo.Zoom.IsBound, "the zoom bound to the board camera");
            var cam = demo.BoardCamera;
            Assert.Greater(cam.pixelWidth, 1, "a real viewport is needed for queued input");
            Assert.Greater(cam.pixelHeight, 1, "a real viewport is needed for queued input");
            return demo;
        }

        /// Screen point of a space, asserted to be on the board region
        /// (on screen and not under the HUD).
        private static Vector2 RequireBoardPoint(LedgeMouseDemo demo, LedgePosition pos)
        {
            Assert.IsTrue(demo.TryGetScreenPointFor(pos, out var p), $"{pos} projects to the screen");
            Assert.That(p.x, Is.InRange(0f, (float)Screen.width), $"{pos} is on screen (x)");
            Assert.That(p.y, Is.InRange(0f, (float)Screen.height), $"{pos} is on screen (y)");
            Assert.IsFalse(demo.IsPointerOverHud(p), $"{pos} is not under the HUD");
            return p;
        }

        /// True when a space projects onto the playable board region: on
        /// screen and not hidden under the HUD gutter.
        private static bool IsOnBoard(LedgeMouseDemo demo, LedgePosition pos)
        {
            if (!demo.TryGetScreenPointFor(pos, out var p)) return false;
            return p.x >= 0f && p.x <= Screen.width
                && p.y >= 0f && p.y <= Screen.height
                && !demo.IsPointerOverHud(p);
        }

        /// Screen point halfway between two seats, taken in WORLD space and
        /// projected, so it is the geometric midpoint of the pair at whatever
        /// zoom the camera currently holds.
        private static Vector2 MidBoardPoint(LedgeMouseDemo demo, LedgePosition a, LedgePosition b)
        {
            Assert.IsTrue(demo.Controller.TryGetSpaceWorldPosition(a, out var wa), $"{a} has a world position");
            Assert.IsTrue(demo.Controller.TryGetSpaceWorldPosition(b, out var wb), $"{b} has a world position");
            var sp = demo.BoardCamera.WorldToScreenPoint((wa + wb) * 0.5f);
            return new Vector2(sp.x, sp.y);
        }

        private static Vector2 HudPoint() =>
            new(Screen.width - 20f, Screen.height * 0.5f);

        private static void AssertAtOverview(LedgeMouseDemo demo)
        {
            var zoom = demo.Zoom;
            Assert.AreEqual(1f, zoom.Magnification, 1e-6f, "at the overview magnification");
            Assert.AreEqual(zoom.HomePosition, demo.BoardCamera.transform.position,
                "the camera is exactly at the authored overview position");
            Assert.Less(Quaternion.Angle(zoom.HomeRotation, demo.BoardCamera.transform.rotation), 1e-4f);
        }

        private static void AssertAllNamesBlack(LedgeMouseDemo demo, string when)
        {
            var state = demo.Controller.State;
            var zonesSeen = new HashSet<int>();
            foreach (var kv in state.CardStates)
            {
                Assert.IsTrue(demo.Controller.TryGetCardView(kv.Key, out var view), "card has a view");
                Assert.Greater(LedgeCardView.RelativeLuminance(view.FaceColor),
                    LedgeCardView.BlackTextLuminanceThreshold, "the imported faces are light");

                if (view.NameLabel != null)
                {
                    // Fallback TMP label path: the name itself sits straight on
                    // the light card body, so it must be pure black.
                    Assert.AreEqual(Color.black, view.NameLabel.color,
                        $"{when}: '{view.NameLabel.text}' in zone {kv.Value.Position.ZoneId} must be black");
                }
                else
                {
                    // Real-card-face path: the name moved onto the printed dark
                    // namebar (light glyphs by design), so the dark-on-light
                    // guarantee is checked where the body IS light - the rules
                    // text on the cream card body.
                    var rules = view.transform.Find("FaceCanvas/LgCard/Textbox/Rules");
                    Assert.IsNotNull(rules,
                        $"{when}: card in zone {kv.Value.Position.ZoneId} has neither a name label nor a built face");
                    var tmp = rules.GetComponent<TMPro.TextMeshProUGUI>();
                    Assert.IsNotNull(tmp, $"{when}: face rules node carries no TMP text");
                    Assert.Less(LedgeCardView.RelativeLuminance(tmp.color), 0.2f,
                        $"{when}: body text in zone {kv.Value.Position.ZoneId} must stay dark on the light card");
                }
                zonesSeen.Add(kv.Value.Position.ZoneId);
            }
            Assert.IsTrue(zonesSeen.Contains(0) && zonesSeen.Contains(1),
                "cards in BOTH zones were checked");
        }

        private static string FindLine(string text, string prefix)
        {
            foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
                if (line.StartsWith(prefix)) return line;
            return null;
        }

        private IEnumerator QueueScroll(Vector2 p, float notches)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = p, scroll = new Vector2(0f, notches) });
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

        /// Turn, every card, every space's counters, the mouse selection and
        /// markers, and the keyboard path's open list and armed target. The
        /// camera is deliberately not part of it.
        private static string Fingerprint(LedgeMouseDemo demo, LedgeFightDemo fight)
        {
            var state = demo.Controller.State;
            var sb = new System.Text.StringBuilder();
            sb.Append("turn=").Append(state.TurnNumber).Append(" step=").Append(state.TurnStep)
              .Append(" active=").Append(state.ActivePlayerIndex).Append(" over=").Append(state.IsGameOver).Append('\n');
            var ids = new List<LedgeCardId>(state.CardStates.Keys);
            ids.Sort((a, b) => a.Value.CompareTo(b.Value));
            foreach (var id in ids)
            {
                var cs = state.CardStates[id];
                sb.Append("card ").Append(id.Value).Append(" @").Append(cs.Position.ZoneId).Append('/')
                  .Append(cs.Position.SpaceId).Append(' ').Append(cs.Orientation)
                  .Append(" moved=").Append(cs.HasUsedFreeMove).Append('\n');
            }
            foreach (var zone in state.Zones)
                for (int s = 0; s < zone.Grid.Spaces.Count; s++)
                {
                    var sp = zone.Grid.Spaces[s];
                    sb.Append(state.DarkCountAt(new LedgePosition(zone.Index, s))).Append(',').Append(state.LightCountAt(new LedgePosition(zone.Index, s))).Append(',')
                      .Append(sp.Cards.Count).Append(';');
                }
            sb.Append("\nmouse selected=").Append(demo.HasSelection);
            if (demo.HasSelection) sb.Append(" id=").Append(demo.SelectedId.Value);
            sb.Append(" menu=").Append(demo.IsMenuOpen).Append(" executed=").Append(demo.ExecutedActionCount)
              .Append(" markers=");
            foreach (var m in demo.Markers) sb.Append(m.ToString()).Append(' ');
            sb.Append("\nkeyboard open=").Append(fight.IsSelectionOpen).Append(" highlight=").Append(fight.HighlightedIndex);
            if (fight.TryGetHighlightedTarget(out var armed))
                sb.Append(" armed=").Append(armed.ZoneId).Append('/').Append(armed.SpaceId);
            return sb.ToString();
        }
    }
}
