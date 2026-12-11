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
    /// v8 through the REAL Match scene and REAL queued Input System events:
    ///   B  the far front row is drawn against the seam, picking follows the
    ///      drawing in both zones at every zoom/pan, ids/adjacency unchanged;
    ///   A  (v11) W/A/S/D pan the whole view, change nothing but the camera,
    ///      are clamped to the board and reach the enemy back row; a
    ///      middle-drag turns the view but never pans, and is refused over
    ///      the HUD (v8's middle-drag grab-to-pan moved to the keys);
    ///   C  pointing at a card explains the rules' verdict before any click,
    ///      and an illegal right-click explains its refusal.
    public class LedgeSeamPlayTests
    {
        private const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";

        private static readonly LedgePosition Ember = LedgeFightDemo.AttackerPosition;
        private static readonly LedgePosition Ashward = LedgeFightDemo.OwnAllyPosition;
        private static readonly LedgePosition Cinder = LedgeFightDemo.SeamEnemyPosition;
        private static readonly LedgePosition Ashfang = LedgeFightDemo.OffSeamEnemyPosition;

        /// v9: an empty hex on Alice's front row that does not touch Ember
        /// Recruit (column 0) — neither a Fight (empty) nor a move (not one step).
        private static readonly LedgePosition FarEmpty =
            new(0, (LedgeFightDemo.ZoneHeight - 1) * LedgeFightDemo.ZoneWidth);

        private Mouse mouse;
        private Keyboard keyboard;
        private InputSettings.BackgroundBehavior savedBackground;
        private InputSettings.EditorInputBehaviorInPlayMode savedEditor;

        [SetUp]
        public void AddDevices()
        {
            var settings = InputSystem.settings;
            savedBackground = settings.backgroundBehavior;
            savedEditor = settings.editorInputBehaviorInPlayMode;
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
            var settings = InputSystem.settings;
            settings.backgroundBehavior = savedBackground;
            settings.editorInputBehaviorInPlayMode = savedEditor;
        }

        // ================= B. board facing =================

        [UnityTest]
        public IEnumerator Far_front_row_faces_the_seam_with_ids_columns_and_adjacency_unchanged()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var c = demo.Controller;
            var state = c.State;

            Assert.IsTrue(c.TryGetZoneView(1, out var far) && far.FrontRowAtNearEdge, "the far zone is drawn front-to-the-seam");
            Assert.IsTrue(c.TryGetZoneView(0, out var near) && !near.FrontRowAtNearEdge, "our zone keeps its drawing");

            // The four occupants are exactly where the rules put them.
            Assert.AreEqual("Ember Recruit", NameAt(demo, Ember));
            Assert.AreEqual("Ashward Sentinel", NameAt(demo, Ashward));
            Assert.AreEqual("Cinderlink", NameAt(demo, Cinder));
            Assert.AreEqual("Ashfang Brute", NameAt(demo, Ashfang));
            Assert.AreEqual(state.Zones[1].Grid.Height - 1, state.GetSpaceAt(Cinder).Row, "Cinderlink is still on Bob's FRONT row");

            // Bob's front row is Bob's row nearest the seam; ours is ours.
            int w = state.Zones[1].Grid.Width, h = state.Zones[1].Grid.Height;
            float bobFront = WorldOf(c, Cinder).z, aliceFront = WorldOf(c, Ember).z;
            for (int row = 0; row < h - 1; row++)
            {
                Assert.Greater(WorldOf(c, new LedgePosition(1, row * w + 3)).z, bobFront, $"Bob row {row} is behind his front row");
                Assert.Less(WorldOf(c, new LedgePosition(0, row * w + 3)).z, aliceFront, $"Alice row {row} is behind her front row");
            }
            Assert.Less(bobFront - aliceFront, 2f * 1.5f * c.HexSize, "the two front rows are neighbours across the seam");

            // Same-column cross-front pairs line up exactly.
            Assert.AreEqual(WorldOf(c, Ember).x, WorldOf(c, Cinder).x, 1e-4f, "Ember Recruit sits straight across from Cinderlink");
            Assert.AreEqual(WorldOf(c, Ashward).x, WorldOf(c, Ashfang).x, 1e-4f, "Ashward Sentinel sits straight across from Ashfang Brute");

            // Board ADJACENCY did not move: still exactly one cross-front
            // neighbour (geometry). TARGETING is a separate question since v9
            // (CP024): the column no longer limits it, so both of Bob's
            // front-row cards are legal Fight targets — tied, in board order.
            Assert.IsTrue(state.AreAdjacent(Ember, Cinder));
            Assert.IsFalse(state.AreAdjacent(Ember, Ashfang));
            CollectionAssert.AreEqual(new[] { Cinder, Ashfang }, ToPositions(c.GetFightTargets(state.GetSpaceAt(Ember).Cards.Top)),
                "both front-row enemies are legal Fight targets, whatever the column");

            // Faces still read left-to-right from the camera, far seat included.
            foreach (var pos in new[] { Ember, Ashward, Cinder, Ashfang })
            {
                Assert.IsTrue(c.TryGetCardView(c.State.GetSpaceAt(pos).Cards.Top, out var view));
                var face = view.transform.Find("FaceCanvas");
                var t = face != null ? face : view.NameLabel.transform;
                Assert.IsTrue(LedgeWorldTextOrientation.ReadsCorrectlyFrom(t, demo.BoardCamera),
                    $"{NameAt(demo, pos)} must read left-to-right, not upside down");
            }
        }

        [UnityTest]
        public IEnumerator Every_drawn_space_picks_back_to_itself_at_overview_zoom_and_pan()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            AssertEveryVisibleSpacePicksItself(demo, "overview", 20);

            yield return Scroll(SeamPoint(demo), +1f);
            for (int i = 0; i < 4; i++) yield return Scroll(SeamPoint(demo), +1f);
            AssertEveryVisibleSpacePicksItself(demo, "zoomed", 5);

            yield return HoldKeys(new[] { Key.D, Key.W }, 5);
            Assert.Greater(demo.Zoom.KeyPanFrames, 0, "setup: the view actually panned");
            AssertEveryVisibleSpacePicksItself(demo, "zoomed + panned", 5);

            // v11: turned and tilted, the drawn spaces still pick themselves.
            var turnFrom = new Vector2(LedgeHudGutter.LeftEdgePixels(Screen.width, Screen.height) * 0.1f, Screen.height * 0.5f);
            yield return MiddleDrag(turnFrom, turnFrom + new Vector2(120f, 0f), 6);
            yield return MiddleDrag(turnFrom, turnFrom + new Vector2(0f, 40f), 4);
            Assert.AreNotEqual(0f, demo.Zoom.Yaw, "setup: the view turned");
            AssertEveryVisibleSpacePicksItself(demo, "zoomed + panned + turned + tilted", 5);

            for (int i = 0; i < 12; i++) yield return Scroll(SeamPoint(demo), +1f);
            AssertEveryVisibleSpacePicksItself(demo, "max zoom + panned", 1);
        }

        // ================= A. pan (v11: W/A/S/D; v8 was middle-drag) =================

        [UnityTest]
        public IEnumerator Wasd_pans_the_whole_view_and_changes_nothing_else()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var fight = demo.GetComponent<LedgeFightDemo>();
            var zoom = demo.Zoom;
            var cam = demo.BoardCamera;

            yield return Click(PointOf(demo, Ember), MouseButton.Left);
            yield return PressKey(UnityEngine.InputSystem.Key.F);
            Assert.IsTrue(demo.HasSelection);
            for (int i = 0; i < 5; i++) yield return Scroll(SeamPoint(demo), +1f);
            float mag = zoom.Magnification;
            string before = Fingerprint(demo, fight);
            var camBefore = cam.transform.position;
            var centreBefore = zoom.Center;

            // The v8 pan property, carried to the keys: the board under a
            // FIXED pixel moves by exactly the pan, so the whole view slides.
            var pixel = SeamPoint(demo);
            Assert.IsTrue(LedgeBoardPicker.TryHitBoardPlane(demo.Controller, cam, pixel, out var underBefore));
            // Real time, not a frame count: batchmode editor frames can be
            // well under a millisecond, and the pan is speed x elapsed time.
            yield return HoldKeysFor(new[] { Key.A, Key.S }, 0.2f);
            Assert.IsTrue(LedgeBoardPicker.TryHitBoardPlane(demo.Controller, cam, pixel, out var underAfter));
            var pan = zoom.Center - centreBefore;

            Assert.Greater(pan.magnitude, 0.01f, "the keys moved the view");
            Assert.Less(Vector3.Distance(underAfter, underBefore + pan), 0.01f, "the whole view slid by the pan");
            Assert.AreEqual(camBefore.y, cam.transform.position.y, 1e-4f, "panning never zooms");
            Assert.AreEqual(mag, zoom.Magnification, 1e-6f);
            Assert.IsFalse(zoom.IsKeyPanning, "releasing the keys stopped the pan");
            Assert.AreEqual(before, Fingerprint(demo, fight),
                "a pan must not touch turn, selection, the armed target, counters, markers or the menu");
        }

        [UnityTest]
        public IEnumerator Middle_drag_turns_but_never_pans_at_the_overview_and_is_refused_over_the_HUD()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var zoom = demo.Zoom;
            var cam = demo.BoardCamera;

            var from = SeamPoint(demo);
            yield return MiddleDrag(from, from + new Vector2(-60f, -60f), 4);
            Assert.AreEqual(1, zoom.OrbitStarts, "the drag started");
            Assert.AreNotEqual(0f, zoom.Yaw, "v11: a middle-drag turns the view, even at the overview");
            Assert.AreEqual(zoom.HomeCenter, zoom.Center, "...about the same board point: it never pans");
            Assert.AreEqual(1f, zoom.Magnification, 1e-6f, "...and never zooms");
            Assert.AreEqual(0, zoom.KeyPanFrames);
            yield return PressKey(Key.R);
            Assert.IsTrue(zoom.IsAtOverview, "R takes the turn back out");

            for (int i = 0; i < 4; i++) yield return Scroll(SeamPoint(demo), +1f);
            var zoomedPose = (cam.transform.position, cam.transform.rotation);
            int blocked = zoom.BlockedOrbitStarts;
            var hud = new Vector2(Screen.width - 15f, Screen.height * 0.5f);
            Assert.IsTrue(demo.IsPointerOverHud(hud), "setup: inside the HUD gutter");
            yield return MiddleDrag(hud, hud + new Vector2(-200f, -80f), 4);
            Assert.AreEqual(zoomedPose, (cam.transform.position, cam.transform.rotation),
                "a drag that starts on the HUD never moves or turns the board");
            Assert.AreEqual(blocked + 1, zoom.BlockedOrbitStarts);
        }

        [UnityTest]
        public IEnumerator Pan_is_clamped_to_the_board_and_reaches_the_enemy_back_row_at_max_zoom()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var zoom = demo.Zoom;
            var cam = demo.BoardCamera;
            var backRow = new LedgePosition(1, LedgeFightDemo.ZoneWidth / 2);   // Bob's back row, centre column

            for (int i = 0; i < 12; i++) yield return Scroll(SeamPoint(demo), +1f);
            Assert.AreEqual(LedgeBoardZoom.MaxMagnification, zoom.Magnification, 1e-4f);

            // v11: hold W. At the home heading that moves the view straight
            // along z, toward Bob's back row, until the board clamp stops it.
            var ct = demo.Controller.transform;
            float farEdge = WorldOf(demo.Controller, backRow).z + demo.Controller.HexSize;
            bool reached = false, plateau = false;
            float lastZ = ct.InverseTransformPoint(zoom.Center).z;
            int stillFrames = 0;
            float until = Time.realtimeSinceStartup + 40f;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
            while (!plateau && Time.realtimeSinceStartup < until)
            {
                yield return null;
                reached |= InBoardRegion(demo, ScreenOf(demo, backRow));
                float z = ct.InverseTransformPoint(zoom.Center).z;
                stillFrames = Mathf.Abs(z - lastZ) < 1e-5f ? stillFrames + 1 : 0;
                plateau = stillFrames >= 10;
                lastZ = z;
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            Assert.IsTrue(reached, "Bob's back row comes into view by panning at max zoom");
            Assert.IsTrue(plateau, "panning stops at the board's far edge instead of running off it");
            Assert.LessOrEqual(lastZ, farEdge + 1e-3f, "the view centre never leaves the board footprint");

            // The board is still under the middle of the view.
            Assert.IsTrue(LedgeBoardPicker.TryHitBoardPlane(demo.Controller, cam,
                new Vector2(Screen.width * 0.5f, Screen.height * 0.5f), out var hit));
            Assert.LessOrEqual(ct.InverseTransformPoint(hit).z, farEdge + 1e-3f);

            yield return PressKey(UnityEngine.InputSystem.Key.R);
            Assert.IsFalse(zoom.IsZoomed, "R brings it all back");
        }

        // ================= C. why =================

        [UnityTest]
        public IEnumerator Pointing_at_cards_explains_the_rules_verdict_before_any_click()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            yield return Hover(PointOf(demo, Cinder));
            Assert.AreEqual(LedgeReasonKind.IdentifyOnly, demo.HoverReason.Kind, "nothing selected yet: it just names the card");
            StringAssert.Contains("Cinderlink", demo.HoverReason.Text);

            yield return Click(PointOf(demo, Ember), MouseButton.Left);
            int executed = demo.ExecutedActionCount;

            var expect = new (LedgePosition pos, LedgeReasonKind kind, bool legal, string text)[]
            {
                // v9 (CP024): the column no longer limits targeting — both
                // of Bob's front-row cards are legal. v10: in range by the row
                // arithmetic, and each says what the Fight is predicted to do.
                (Cinder, LedgeReasonKind.FightLegalEnemy, true, "Ember Recruit survives"),
                (Ashfang, LedgeReasonKind.FightLegalEnemy, true, "Can Fight Ashfang Brute: in range"),
                (Ashward, LedgeReasonKind.AlliedSpace, false, "Ashward Sentinel is your own card"),
                (Ember, LedgeReasonKind.OwnSpaceActions, true, "Right-click Ember Recruit itself"),
            };
            foreach (var (pos, kind, legal, text) in expect)
            {
                yield return Hover(PointOf(demo, pos));
                var r = demo.HoverReason;
                Assert.AreEqual(kind, r.Kind, r.Text);
                Assert.AreEqual(legal, r.Legal);
                Assert.AreEqual(demo.OptionsFor(pos).Count > 0, r.Legal, "the reason agrees with the engine's option list");
                StringAssert.Contains(text, r.Text);
                Assert.IsTrue(demo.HoverTip.IsVisible, "the tip is on screen before any click");
                Assert.AreEqual(r.Text, demo.HoverTip.Text);
                Assert.LessOrEqual(demo.HoverTip.ScreenRect.xMax,
                    LedgeHudGutter.LeftEdgePixels(Screen.width, Screen.height) + 0.5f, "the tip never covers the HUD");
            }
            Assert.AreEqual(executed, demo.ExecutedActionCount, "hovering is a pure query");
        }

        [UnityTest]
        public IEnumerator An_illegal_right_click_explains_the_refusal_and_changes_nothing()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var fight = demo.GetComponent<LedgeFightDemo>();
            yield return Click(PointOf(demo, Ember), MouseButton.Left);
            string before = Fingerprint(demo, fight);

            // v9: Ashfang Brute is a legal (tied) target now, so the refusal
            // case is an empty hex that is not one step from Ember Recruit.
            yield return Click(PointOf(demo, FarEmpty), MouseButton.Right);
            Assert.AreEqual(before, Fingerprint(demo, fight));
            Assert.AreEqual(LedgeReasonKind.MoveNotTouching, demo.LastRefusal.Kind);
            StringAssert.Contains("No legal action", demo.StatusLine);
            StringAssert.Contains("one step", demo.StatusLine);

            yield return Click(PointOf(demo, Ashward), MouseButton.Right);
            Assert.AreEqual(before, Fingerprint(demo, fight));
            Assert.AreEqual(LedgeReasonKind.AlliedSpace, demo.LastRefusal.Kind);
            StringAssert.Contains("your own card", demo.StatusLine);
        }

        // ================= helpers =================

        private static IEnumerator LoadMatchScene()
        {
#if UNITY_EDITOR
            EditorSceneManager.LoadSceneInPlayMode(MatchScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;
            Assert.AreEqual("Match", SceneManager.GetActiveScene().name);
#else
            Assert.Ignore("Runs from the Editor's PlayMode runner.");
            yield break;
#endif
        }

        private static LedgeMouseDemo FindMouseDemo()
        {
            var demo = Object.FindAnyObjectByType<LedgeMouseDemo>();
            Assert.IsNotNull(demo);
            Assert.IsNotNull(demo.Controller.State);
            Assert.IsTrue(demo.Zoom != null && demo.Zoom.IsBound);
            Assert.Greater(demo.BoardCamera.pixelWidth, 1);
            return demo;
        }

        private static string NameAt(LedgeMouseDemo demo, LedgePosition pos) =>
            demo.GetComponent<LedgeFightDemo>().DisplayNameOf(demo.Controller.State.GetSpaceAt(pos).Cards.Top);

        private static Vector3 WorldOf(LedgeMatchController c, LedgePosition pos)
        {
            Assert.IsTrue(c.TryGetSpaceWorldPosition(pos, out var w), $"{pos} has a world position");
            return w;
        }

        private static Vector2 ScreenOf(LedgeMouseDemo demo, LedgePosition pos)
        {
            var sp = demo.BoardCamera.WorldToScreenPoint(WorldOf(demo.Controller, pos));
            return new Vector2(sp.x, sp.y);
        }

        private static bool InBoardRegion(LedgeMouseDemo demo, Vector2 p) =>
            p.x > 1f && p.y > 1f && p.x < Screen.width - 1f && p.y < Screen.height - 1f
            && !demo.IsPointerOverHud(p);

        private static Vector2 PointOf(LedgeMouseDemo demo, LedgePosition pos)
        {
            var p = ScreenOf(demo, pos);
            Assert.IsTrue(InBoardRegion(demo, p), $"{pos} must be in the board region ({p})");
            return p;
        }

        private static Vector2 SeamPoint(LedgeMouseDemo demo) =>
            Vector2.Lerp(ScreenOf(demo, Ember), ScreenOf(demo, Cinder), 0.5f);

        private static void AssertEveryVisibleSpacePicksItself(LedgeMouseDemo demo, string when, int minChecked)
        {
            var state = demo.Controller.State;
            int checkedCount = 0;
            foreach (var zone in state.Zones)
                foreach (var space in zone.Grid.Spaces)
                {
                    var pos = new LedgePosition(zone.Index, space.Id);
                    var p = ScreenOf(demo, pos);
                    if (!InBoardRegion(demo, p)) continue;
                    Assert.IsTrue(LedgeBoardPicker.TryPick(demo.Controller, demo.BoardCamera, p, out var picked),
                        $"{when}: {pos} at {p} picks something");
                    Assert.AreEqual(pos, picked, $"{when}: the space drawn at {p} must pick back to itself");
                    checkedCount++;
                }
            Assert.GreaterOrEqual(checkedCount, minChecked, $"{when}: enough spaces on screen to mean something");
        }

        private static List<LedgePosition> ToPositions(IReadOnlyList<LedgeFightCandidate> candidates)
        {
            var list = new List<LedgePosition>();
            foreach (var cand in candidates) list.Add(cand.Position);
            return list;
        }

        private IEnumerator Hover(Vector2 p)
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
                InputSystem.QueueStateEvent(mouse,
                    new MouseState { position = Vector2.Lerp(from, to, i / (float)steps) }.WithButton(MouseButton.Middle, true));
                yield return null;
            }
            InputSystem.QueueStateEvent(mouse, new MouseState { position = to });
            yield return null;
        }

        private IEnumerator HoldKeys(Key[] keys, int frames)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            for (int i = 0; i < frames; i++) yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        private IEnumerator HoldKeysFor(Key[] keys, float seconds)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            float until = Time.realtimeSinceStartup + seconds;
            do { yield return null; } while (Time.realtimeSinceStartup < until);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        private IEnumerator PressKey(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        private static string Fingerprint(LedgeMouseDemo demo, LedgeFightDemo fight)
        {
            var state = demo.Controller.State;
            var sb = new System.Text.StringBuilder();
            sb.Append(state.TurnNumber).Append('|').Append(state.TurnStep).Append('|').Append(state.ActivePlayerIndex).Append('\n');
            var ids = new List<LedgeCardId>(state.CardStates.Keys);
            ids.Sort((a, b) => a.Value.CompareTo(b.Value));
            foreach (var id in ids)
            {
                var cs = state.CardStates[id];
                sb.Append(id.Value).Append('@').Append(cs.Position.ZoneId).Append('/').Append(cs.Position.SpaceId)
                  .Append(' ').Append(cs.Orientation).Append(' ').Append(cs.HasUsedFreeMove).Append('\n');
            }
            foreach (var zone in state.Zones)
                foreach (var sp in zone.Grid.Spaces)
                    sb.Append(state.DarkCountAt(new LedgePosition(zone.Index, sp.Id))).Append(',').Append(state.LightCountAt(new LedgePosition(zone.Index, sp.Id))).Append(';');
            sb.Append("\nsel=").Append(demo.HasSelection).Append(demo.HasSelection ? demo.SelectedId.Value : -1)
              .Append(" menu=").Append(demo.IsMenuOpen).Append(" exec=").Append(demo.ExecutedActionCount).Append(" markers=");
            foreach (var m in demo.Markers) sb.Append(m.ToString()).Append(' ');
            sb.Append(" kb=").Append(fight.IsSelectionOpen).Append('/').Append(fight.HighlightedIndex);
            return sb.ToString();
        }
    }
}
