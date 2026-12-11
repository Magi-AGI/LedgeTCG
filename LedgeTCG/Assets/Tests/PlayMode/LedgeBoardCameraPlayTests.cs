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
    /// v11 camera controls through the REAL Match scene and REAL queued Input
    /// System events (Lake: "WASD is used for panning the camera ... the
    /// middle mouse button becomes a way for us to rotate and tilt the
    /// camera"):
    ///
    ///   * W/A/S/D pan relative to where the camera is looking — at the home
    ///     heading, after 90 and 180 degree orbits, and tilted;
    ///   * the pan uses elapsed time, and a diagonal is not faster;
    ///   * a middle-button drag turns (horizontal) and tilts (vertical) about a
    ///     fixed board pivot, never pans, and the tilt is clamped so the
    ///     camera can never dip below or through the board;
    ///   * the wheel still zooms about the cursor after an orbit/tilt;
    ///   * R restores position, magnification, centre AND orientation;
    ///   * camera input never changes game state, the middle button never
    ///     selects, targets, resets or opens a menu, and drags that start on
    ///     the HUD or while a menu is open are refused and counted;
    ///   * the camera keys never shadow H/F/Tab/Enter/0-3/Escape;
    ///   * clicks still pick the right card at an oblique pose, and a Fight
    ///     there has the same outcome as at the home pose.
    ///
    /// Aim points come from the DISPLAYED geometry (a space's world position
    /// projected through the live camera), never from the picker under test.
    public class LedgeBoardCameraPlayTests
    {
        private const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";

        private static readonly LedgePosition Ember = LedgeFightDemo.AttackerPosition;
        private static readonly LedgePosition Ashward = LedgeFightDemo.OwnAllyPosition;
        private static readonly LedgePosition Cinder = LedgeFightDemo.SeamEnemyPosition;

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
            mouse = null;
            keyboard = null;
            var settings = InputSystem.settings;
            settings.backgroundBehavior = savedBackground;
            settings.editorInputBehaviorInPlayMode = savedEditor;
        }

        // ================= WASD =================

        [UnityTest]
        public IEnumerator Wasd_pans_relative_to_the_heading_at_home_after_90_and_180_degree_orbits_and_tilted()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var zoom = demo.Zoom;
            for (int i = 0; i < 4; i++) yield return Scroll(SeamPoint(demo), +1f);

            float quarter = 90f / LedgeBoardZoom.OrbitDegreesPerPixel;
            var dragFrom = new Vector2(Mathf.Min(30f, BoardRegionRight() * 0.1f), Screen.height * 0.5f);
            var stages = new[] { "home heading", "after a 90 degree orbit", "after a 180 degree orbit", "tilted" };
            for (int stage = 0; stage < stages.Length; stage++)
            {
                if (stage == 1 || stage == 2)
                {
                    float yawBefore = zoom.Yaw;
                    yield return MiddleDrag(dragFrom, dragFrom + new Vector2(quarter, 0f), 10);
                    Assert.AreEqual(0f, Mathf.DeltaAngle(yawBefore + 90f, zoom.Yaw), 0.5f, $"setup: {stages[stage]}");
                }
                if (stage == 3)
                {
                    float pitchBefore = zoom.Pitch;
                    yield return MiddleDrag(dragFrom, dragFrom + new Vector2(0f, 60f), 6);
                    Assert.Less(zoom.Pitch, pitchBefore - 5f, "setup: tilted toward a side-on look");
                }

                yield return ExpectKeyMoves(demo, Key.W, +1f, false, stages[stage]);
                yield return ExpectKeyMoves(demo, Key.S, -1f, false, stages[stage]);
                yield return ExpectKeyMoves(demo, Key.D, +1f, true, stages[stage]);
                yield return ExpectKeyMoves(demo, Key.A, -1f, true, stages[stage]);
            }
            Assert.Greater(zoom.KeyPanFrames, 0);
        }

        [UnityTest]
        public IEnumerator Key_pan_follows_elapsed_time_and_a_diagonal_is_not_faster()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var zoom = demo.Zoom;
            for (int i = 0; i < 4; i++) yield return Scroll(SeamPoint(demo), +1f);
            float expected = LedgeBoardZoom.KeyPanSpeedAtOverview / zoom.Magnification;

            float d0 = zoom.KeyPanDistance, t0 = zoom.KeyPanSeconds;
            var c0 = zoom.Center;
            yield return HoldKeys(new[] { Key.W }, 8);
            float dW = zoom.KeyPanDistance - d0, tW = zoom.KeyPanSeconds - t0;
            Assert.Greater(tW, 0f, "the hold took time");
            Assert.AreEqual(expected, dW / tW, expected * 1e-3f, "W speed = overview speed / magnification, per second");
            Assert.AreEqual(dW, Vector3.Distance(c0, zoom.Center), 1e-3f, "the view moved exactly as far as the keys said");

            d0 = zoom.KeyPanDistance;
            t0 = zoom.KeyPanSeconds;
            yield return HoldKeys(new[] { Key.S, Key.D }, 8);
            float dSD = zoom.KeyPanDistance - d0, tSD = zoom.KeyPanSeconds - t0;
            Assert.AreEqual(expected, dSD / tSD, expected * 1e-3f, "S+D together is no faster than one key");
        }

        // ================= middle-drag orbit and tilt =================

        [UnityTest]
        public IEnumerator Middle_drag_turns_and_tilts_about_a_fixed_board_pivot_and_never_pans()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var zoom = demo.Zoom;
            var cam = demo.BoardCamera;
            for (int i = 0; i < 4; i++) yield return Scroll(SeamPoint(demo), +1f);

            var pivot = zoom.Center;
            float m = zoom.Magnification, yaw0 = zoom.Yaw, pitch0 = zoom.Pitch;
            float distance = Vector3.Distance(cam.transform.position, pivot);
            int starts = zoom.OrbitStarts;
            var from = new Vector2(BoardRegionRight() * 0.1f, Screen.height * 0.5f);

            yield return MiddleDrag(from, from + new Vector2(200f, 0f), 8);
            Assert.AreEqual(0f, Mathf.DeltaAngle(yaw0 + 200f * LedgeBoardZoom.OrbitDegreesPerPixel, zoom.Yaw), 0.05f,
                "a horizontal drag turns the view");
            Assert.AreEqual(pitch0, zoom.Pitch, 1e-3f, "...and does not tilt it");
            AssertPivot(demo, pivot, m, distance, "after turning");

            yield return MiddleDrag(from, from + new Vector2(0f, -50f), 5);
            Assert.AreEqual(pitch0 + 50f * LedgeBoardZoom.OrbitDegreesPerPixel, zoom.Pitch, 0.05f,
                "dragging down tilts toward top-down");
            AssertPivot(demo, pivot, m, distance, "after tilting");

            // A full turn in four drags comes back to the same heading, about
            // the same point, with no drift.
            float yawStart = zoom.Yaw;
            float quarter = 90f / LedgeBoardZoom.OrbitDegreesPerPixel;
            for (int i = 0; i < 4; i++)
            {
                yield return MiddleDrag(from, from + new Vector2(quarter, 0f), 10);
                AssertPivot(demo, pivot, m, distance, $"quarter turn {i + 1}");
            }
            Assert.AreEqual(0f, Mathf.DeltaAngle(yawStart, zoom.Yaw), 0.1f, "a full turn comes home");
            Assert.AreEqual(starts + 6, zoom.OrbitStarts, "each press/release is exactly one drag");
            Assert.Greater(zoom.OrbitMoves, 0);
            Assert.IsFalse(zoom.IsOrbiting, "the release ended the drag");
            Assert.AreEqual(0, zoom.KeyPanFrames, "no drag ever panned");
        }

        [UnityTest]
        public IEnumerator Tilt_is_clamped_and_the_camera_never_dips_below_or_through_the_board()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var zoom = demo.Zoom;
            var from = new Vector2(BoardRegionRight() * 0.2f, Screen.height * 0.5f);
            var wheelAt = new Vector2(BoardRegionRight() * 0.5f, Screen.height * 0.25f);

            // Wild drags at both ends of the zoom, with wheel notches between.
            var drags = new[]
            {
                new Vector2(0f, 400f), new Vector2(0f, -400f), new Vector2(300f, 380f), new Vector2(-250f, -420f),
                new Vector2(0f, 420f), new Vector2(40f, -10f),
            };
            for (int round = 0; round < 2; round++)
            {
                foreach (var d in drags)
                {
                    yield return MiddleDrag(from, from + d, 3);
                    AssertAboveBoard(demo, $"round {round}, drag {d}");
                    yield return Scroll(wheelAt, round == 0 ? +1f : -1f);
                    AssertAboveBoard(demo, $"round {round}, drag {d} + wheel");
                }
                for (int i = 0; i < 12; i++) yield return Scroll(wheelAt, +1f);
            }

            yield return MiddleDrag(from, from + new Vector2(0f, 400f), 3);
            Assert.AreEqual(LedgeBoardZoom.MinPitch, zoom.Pitch, 1e-3f, "dragging far up stops at the lowest tilt");
            AssertAboveBoard(demo, "at the lowest tilt");
            yield return MiddleDrag(from, from + new Vector2(0f, -420f), 3);
            Assert.AreEqual(LedgeBoardZoom.MaxPitch, zoom.Pitch, 1e-3f, "dragging far down stops short of straight down");
            AssertAboveBoard(demo, "at the highest tilt");
        }

        // ================= wheel after orbit/tilt =================

        [UnityTest]
        public IEnumerator Wheel_zoom_keeps_the_card_under_the_cursor_after_an_orbit_and_tilt()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var zoom = demo.Zoom;
            var cam = demo.BoardCamera;

            var from = new Vector2(BoardRegionRight() * 0.1f, Screen.height * 0.5f);
            yield return MiddleDrag(from, from + new Vector2(150f, 0f), 6);
            yield return MiddleDrag(from, from + new Vector2(0f, 40f), 4);
            Assert.AreNotEqual(0f, zoom.Yaw, "setup: turned");
            Assert.AreNotEqual(zoom.HomePitch, zoom.Pitch, "setup: tilted");

            var p = RequireBoardPoint(demo, Ember);
            Assert.IsTrue(LedgeBoardPicker.TryHitBoardPlane(demo.Controller, cam, p, out var before));
            var rot = cam.transform.rotation;
            for (int i = 1; i <= 3; i++)
            {
                yield return Scroll(p, +1f);
                Assert.IsTrue(LedgeBoardPicker.TryHitBoardPlane(demo.Controller, cam, p, out var now));
                Assert.Less(Vector3.Distance(before, now), 0.01f, $"notch {i}: the board point under the cursor stayed put");
                Assert.IsTrue(LedgeBoardPicker.TryPick(demo.Controller, cam, p, out var picked));
                Assert.AreEqual(Ember, picked, $"notch {i}: still pointing at Ember Recruit");
                Assert.Less(Quaternion.Angle(rot, cam.transform.rotation), 1e-3f, "the wheel never turns or tilts");
            }
        }

        // ================= R =================

        [UnityTest]
        public IEnumerator R_restores_position_zoom_centre_and_orientation_from_any_pose_in_one_press()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var zoom = demo.Zoom;

            for (int i = 0; i < 4; i++) yield return Scroll(SeamPoint(demo), +1f);
            yield return HoldKeys(new[] { Key.W, Key.A }, 6);
            var from = new Vector2(BoardRegionRight() * 0.1f, Screen.height * 0.5f);
            yield return MiddleDrag(from, from + new Vector2(170f, 0f), 6);
            yield return MiddleDrag(from, from + new Vector2(0f, 70f), 4);
            for (int i = 0; i < 2; i++) yield return Scroll(new Vector2(BoardRegionRight() * 0.5f, Screen.height * 0.3f), +1f);
            yield return HoldKeys(new[] { Key.D }, 4);
            Assert.IsFalse(zoom.IsAtOverview, "setup: panned, turned, tilted and zoomed");
            Assert.AreNotEqual(0f, zoom.Yaw);

            yield return PressKey(Key.R);
            AssertAtHome(demo, "one R press");
        }

        // ================= no side effects =================

        [UnityTest]
        public IEnumerator Camera_input_changes_no_game_selection_or_target_state()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var fight = demo.GetComponent<LedgeFightDemo>();
            var zoom = demo.Zoom;

            yield return Click(RequireBoardPoint(demo, Ember), MouseButton.Left);
            yield return PressKey(Key.F);
            yield return PressKey(Key.Tab);
            Assert.IsTrue(demo.HasSelection && fight.IsSelectionOpen && fight.TryGetHighlightedTarget(out _),
                "setup: a mouse selection plus an armed keyboard target");
            string before = Fingerprint(demo, fight);

            var from = new Vector2(BoardRegionRight() * 0.15f, Screen.height * 0.5f);
            for (int i = 0; i < 3; i++) yield return Scroll(SeamPoint(demo), +1f);
            yield return HoldKeys(new[] { Key.W }, 5);
            yield return MiddleDrag(from, from + new Vector2(120f, -30f), 6);
            yield return HoldKeys(new[] { Key.A, Key.S }, 5);
            yield return Click(from, MouseButton.Middle);
            yield return Scroll(from, -1f);
            Assert.Greater(zoom.KeyPanFrames, 0, "setup: the keys panned");
            Assert.Greater(zoom.OrbitMoves, 0, "setup: the drag turned the view");
            Assert.AreEqual(before, Fingerprint(demo, fight), "camera input mutated game/selection/target state");

            yield return PressKey(Key.R);
            Assert.AreEqual(before, Fingerprint(demo, fight), "R mutated game/selection/target state");
        }

        [UnityTest]
        public IEnumerator Middle_button_never_selects_targets_resets_or_opens_a_menu_and_refuses_HUD_and_menu_starts()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var fight = demo.GetComponent<LedgeFightDemo>();
            var zoom = demo.Zoom;
            var cam = demo.BoardCamera;

            // A middle click on a card selects nothing.
            yield return Click(RequireBoardPoint(demo, Ember), MouseButton.Middle);
            Assert.IsFalse(demo.HasSelection, "a middle click is not a selection");
            Assert.IsFalse(demo.IsMenuOpen);

            // With a card selected, a middle click on a legal target fires nothing.
            yield return Click(RequireBoardPoint(demo, Ember), MouseButton.Left);
            int executed = demo.ExecutedActionCount;
            string before = Fingerprint(demo, fight);
            yield return Click(RequireBoardPoint(demo, Cinder), MouseButton.Middle);
            yield return MiddleDrag(RequireBoardPoint(demo, Cinder), RequireBoardPoint(demo, Cinder) + new Vector2(20f, 0f), 3);
            Assert.AreEqual(executed, demo.ExecutedActionCount, "the middle button never fights");
            Assert.IsFalse(demo.IsMenuOpen, "the middle button never opens the menu");
            Assert.AreEqual(before, Fingerprint(demo, fight));

            // Zoomed: a middle click does not reset.
            for (int i = 0; i < 3; i++) yield return Scroll(SeamPoint(demo), +1f);
            float mag = zoom.Magnification;
            yield return Click(SeamPoint(demo), MouseButton.Middle);
            Assert.AreEqual(mag, zoom.Magnification, 1e-5f, "a middle click is not a reset");

            // A drag that starts on the HUD is refused and counted.
            int blocked = zoom.BlockedOrbitStarts;
            var camPose = (cam.transform.position, cam.transform.rotation);
            var hud = new Vector2(Screen.width - 15f, Screen.height * 0.5f);
            Assert.IsTrue(demo.IsPointerOverHud(hud), "setup: inside the HUD gutter");
            yield return MiddleDrag(hud, hud + new Vector2(-200f, 60f), 4);
            Assert.AreEqual(blocked + 1, zoom.BlockedOrbitStarts, "the HUD-origin drag was refused");
            Assert.AreEqual(camPose, (cam.transform.position, cam.transform.rotation), "...and the view did not move");

            // A drag while the context menu is open is refused and counted,
            // and the menu stays open.
            yield return PressKey(Key.R);
            yield return Click(RequireBoardPoint(demo, Cinder), MouseButton.Right);      // Fight
            yield return Click(RequireBoardPoint(demo, Ember), MouseButton.Right);       // stand/kneel menu
            Assert.IsTrue(demo.IsMenuOpen, "setup: two legal actions open the menu");
            blocked = zoom.BlockedOrbitStarts;
            camPose = (cam.transform.position, cam.transform.rotation);
            var free = new Vector2(BoardRegionRight() * 0.1f, Screen.height * 0.1f);
            yield return MiddleDrag(free, free + new Vector2(150f, 40f), 4);
            Assert.AreEqual(blocked + 1, zoom.BlockedOrbitStarts, "the drag with a menu open was refused");
            Assert.AreEqual(camPose, (cam.transform.position, cam.transform.rotation), "...and the view did not move");
            Assert.IsTrue(demo.IsMenuOpen, "...and the menu is still open");

            // WASD waits while the menu is open too.
            int keyBlocked = zoom.BlockedKeyPans;
            yield return HoldKeys(new[] { Key.W }, 4);
            Assert.Greater(zoom.BlockedKeyPans, keyBlocked, "WASD is refused while the menu is open");
            Assert.AreEqual(camPose, (cam.transform.position, cam.transform.rotation), "...so the board stays under the menu");
        }

        [UnityTest]
        public IEnumerator Camera_keys_never_shadow_H_F_Tab_digits_Escape_or_Enter()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var fight = demo.GetComponent<LedgeFightDemo>();
            var zoom = demo.Zoom;

            yield return PressWhileHolding(Key.W, Key.F);
            Assert.IsTrue(fight.IsSelectionOpen, "F opened the target list while W was held");
            int highlight = fight.HighlightedIndex;
            yield return PressWhileHolding(Key.D, Key.Tab);
            Assert.AreNotEqual(highlight, fight.HighlightedIndex, "Tab moved the highlight while D was held");
            bool help = fight.ShowHelp;
            yield return PressWhileHolding(Key.S, Key.H);
            Assert.AreNotEqual(help, fight.ShowHelp, "H toggled the help while S was held");
            yield return PressWhileHolding(Key.A, Key.Digit2);
            Assert.AreEqual(LedgeDemoLayout.ScreenedBrute, fight.Layout, "2 switched the layout while A was held");
            yield return PressWhileHolding(Key.W, Key.Numpad0);
            Assert.AreEqual(LedgeDemoLayout.Normal, fight.Layout, "numpad 0 reset the layout while W was held");
            Assert.Greater(zoom.KeyPanFrames, 0, "and the held keys panned the camera meanwhile");

            yield return Click(RequireBoardPoint(demo, Ember), MouseButton.Left);
            Assert.IsTrue(demo.HasSelection);
            yield return PressWhileHolding(Key.D, Key.Escape);
            Assert.IsFalse(demo.HasSelection, "Escape deselected while D was held");

            yield return PressWhileHolding(Key.S, Key.F);
            if (!fight.TryGetHighlightedTarget(out _)) yield return PressWhileHolding(Key.S, Key.Tab);
            Assert.IsTrue(fight.IsSelectionOpen && fight.TryGetHighlightedTarget(out _), "setup: a target is armed");
            var lastFight = demo.Controller.State.LastFight;
            yield return PressWhileHolding(Key.A, Key.Enter);
            Assert.IsNotNull(demo.Controller.State.LastFight, "Enter confirmed the Fight while A was held");
            Assert.AreNotSame(lastFight, demo.Controller.State.LastFight, "...a new Fight, executed by the keyboard path");
        }

        [UnityTest]
        public IEnumerator Wasd_belongs_to_the_camera_only_while_the_controllers_own_dev_keys_are_off()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var zoom = demo.Zoom;
            var controller = demo.Controller;
            Assert.IsFalse(controller.EnableInput, "the demo switches the controller's Space/P/L/D shortcuts off");

            var c0 = zoom.Center;
            yield return HoldKeys(new[] { Key.W }, 4);
            Assert.Greater(Vector3.Distance(c0, zoom.Center), 1e-4f, "W pans while those shortcuts are off");

            // If the controller's own keys were live, D would be theirs: the
            // camera then stands down from WASD entirely (pressing W here, not
            // D, so the controller's D action itself is never fired).
            controller.EnableInput = true;
            try
            {
                var c1 = zoom.Center;
                int blocked = zoom.BlockedKeyPans;
                yield return HoldKeys(new[] { Key.W }, 4);
                Assert.AreEqual(c1, zoom.Center, "no camera pan while the controller owns D");
                Assert.Greater(zoom.BlockedKeyPans, blocked);
            }
            finally
            {
                controller.EnableInput = false;
            }
        }

        // ================= picking and actions at an oblique pose =================

        [UnityTest]
        public IEnumerator Select_and_Fight_at_an_oblique_pose_match_the_home_pose_and_work_again_after_R()
        {
            // The oblique run.
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var zoom = demo.Zoom;
            for (int i = 0; i < 3; i++) yield return Scroll(SeamPoint(demo), +1f);
            var from = new Vector2(BoardRegionRight() * 0.1f, Screen.height * 0.5f);
            yield return MiddleDrag(from, from + new Vector2(110f, 0f), 6);     // ~33 degrees round
            yield return MiddleDrag(from, from + new Vector2(0f, 50f), 4);      // lower, more side-on
            Assert.Greater(Mathf.Abs(zoom.Yaw), 20f, "setup: turned");
            Assert.Less(zoom.Pitch, zoom.HomePitch - 10f, "setup: tilted");
            var goal = new Vector2(BoardRegionRight() * 0.5f, Screen.height * 0.5f);
            yield return KeyPanUntil(() => Vector2.Lerp(ScreenOfSpace(demo, Ember), ScreenOfSpace(demo, Cinder), 0.5f), goal, 12f, 15f);

            yield return Click(RequireBoardPoint(demo, Ember), MouseButton.Left);
            Assert.IsTrue(demo.HasSelection, demo.StatusLine);
            Assert.AreEqual(demo.Controller.State.GetSpaceAt(Ember).Cards.Top, demo.SelectedId,
                "a left click at the oblique pose selects the card drawn under it");
            yield return Click(RequireBoardPoint(demo, Cinder), MouseButton.Right);
            string oblique = OutcomeOf(demo);

            yield return PressKey(Key.R);
            AssertAtHome(demo, "after the oblique Fight");
            yield return Click(RequireBoardPoint(demo, Ashward), MouseButton.Left);
            Assert.AreEqual(demo.Controller.State.GetSpaceAt(Ashward).Cards.Top, demo.SelectedId,
                "after R a left click selects the card under it again");

            // The same Fight from the home pose, on a fresh board.
            yield return LoadMatchScene();
            demo = FindMouseDemo();
            yield return Click(RequireBoardPoint(demo, Ember), MouseButton.Left);
            yield return Click(RequireBoardPoint(demo, Cinder), MouseButton.Right);
            string home = OutcomeOf(demo);

            StringAssert.Contains("defenderDestroyed=True", home, "setup: the home Fight destroyed Cinderlink");
            Assert.AreEqual(home, oblique, "the oblique-pose Fight resolves exactly like the home-pose Fight");
        }

        // ================= helpers =================

        private IEnumerator ExpectKeyMoves(LedgeMouseDemo demo, Key key, float sign, bool sideways, string when)
        {
            var zoom = demo.Zoom;
            var cam = demo.BoardCamera;
            var up = zoom.BoardUp;
            var heading = LedgeBoardZoom.BoardHeading(cam.transform.rotation, up);
            var right = Vector3.Cross(up, heading).normalized;
            var expect = (sideways ? right : heading) * sign;
            var c0 = zoom.Center;
            float height0 = Vector3.Dot(cam.transform.position - zoom.Center, up);
            var rot0 = cam.transform.rotation;

            yield return HoldKeys(new[] { key }, 6);
            var moved = zoom.Center - c0;
            Assert.Greater(moved.magnitude, 1e-4f, $"{when}: {key} moved the view");
            Assert.Greater(Vector3.Dot(moved.normalized, expect), 0.99f,
                $"{when}: {key} moves {(sideways ? "sideways" : "along the heading")} relative to the camera (yaw {zoom.Yaw:F1})");
            Assert.AreEqual(height0, Vector3.Dot(cam.transform.position - zoom.Center, up), 1e-4f,
                $"{when}: panning never zooms");
            Assert.Less(Quaternion.Angle(rot0, cam.transform.rotation), 1e-3f, $"{when}: panning never turns");
        }

        private static void AssertPivot(LedgeMouseDemo demo, Vector3 pivot, float m, float distance, string when)
        {
            var zoom = demo.Zoom;
            var cam = demo.BoardCamera;
            Assert.Less(Vector3.Distance(pivot, zoom.Center), 1e-4f, $"{when}: the pivot did not move (no pan)");
            Assert.AreEqual(m, zoom.Magnification, 1e-6f, $"{when}: no zoom");
            Assert.IsTrue(LedgeBoardPicker.TryHitBoardPlane(demo.Controller, cam,
                cam.pixelRect.center, out var hit), $"{when}: the view centre is on the board plane");
            Assert.Less(Vector3.Distance(hit, pivot), 1e-3f, $"{when}: the camera still looks at the pivot");
            Assert.AreEqual(distance, Vector3.Distance(cam.transform.position, pivot), 1e-3f,
                $"{when}: same distance from the pivot");
            AssertAboveBoard(demo, when);
        }

        private static void AssertAboveBoard(LedgeMouseDemo demo, string when)
        {
            var zoom = demo.Zoom;
            var t = demo.BoardCamera.transform;
            var board = demo.Controller.transform;
            Assert.That(zoom.Pitch, Is.InRange(LedgeBoardZoom.MinPitch, LedgeBoardZoom.MaxPitch), $"{when}: tilt in range");
            Assert.Greater(Vector3.Dot(t.position - board.position, board.up), 0.5f, $"{when}: clearly above the board");
            Assert.Greater(Vector3.Dot(t.up, board.up), 0f, $"{when}: never upside down");
            Assert.Less(Vector3.Dot(t.forward, board.up), 0f, $"{when}: always looking down at the board");
        }

        private static void AssertAtHome(LedgeMouseDemo demo, string when)
        {
            var zoom = demo.Zoom;
            var t = demo.BoardCamera.transform;
            Assert.IsTrue(zoom.IsAtOverview, $"{when}: at the overview");
            Assert.AreEqual(1f, zoom.Magnification, 1e-6f, $"{when}: magnification");
            Assert.AreEqual(zoom.HomeCenter, zoom.Center, $"{when}: centre");
            Assert.AreEqual(0f, zoom.Yaw, 1e-6f, $"{when}: heading");
            Assert.AreEqual(zoom.HomePitch, zoom.Pitch, 1e-6f, $"{when}: tilt");
            Assert.AreEqual(zoom.HomePosition, t.position, $"{when}: the exact authored camera position");
            Assert.Less(Quaternion.Angle(zoom.HomeRotation, t.rotation), 1e-4f, $"{when}: the exact authored rotation");
            Assert.IsFalse(zoom.IsOrbiting, $"{when}: no drag left running");
        }

        private static string OutcomeOf(LedgeMouseDemo demo)
        {
            var s = demo.Controller.State;
            var o = s.LastFight;
            Assert.IsNotNull(o, "a Fight was executed");
            return $"order={o.Order} reason={o.OrderReason} attackerDestroyed={o.AttackerDestroyed} "
                   + $"defenderDestroyed={o.DefenderDestroyed} emberDark={s.DarkCountAt(Ember)} "
                   + $"cinderOccupied={s.GetSpaceAt(Cinder).IsOccupied} emberPosture={s.GetCardState(s.GetSpaceAt(Ember).Cards.Top).Orientation}";
        }

        private static IEnumerator LoadMatchScene()
        {
#if UNITY_EDITOR
            EditorSceneManager.LoadSceneInPlayMode(MatchScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;
            Assert.AreEqual("Match", SceneManager.GetActiveScene().name);
#else
            Assert.Ignore("The camera scene tests run from the Editor's PlayMode runner.");
            yield break;
#endif
        }

        private static LedgeMouseDemo FindMouseDemo()
        {
            var demo = Object.FindAnyObjectByType<LedgeMouseDemo>();
            Assert.IsNotNull(demo, "Match.unity carries LedgeMouseDemo");
            Assert.IsNotNull(demo.Controller.State, "the controller initialised");
            Assert.IsNotNull(demo.Zoom, "LedgeMouseDemo installs the board camera controls");
            Assert.IsTrue(demo.Zoom.IsBound, "the camera controls bound to the board camera");
            Assert.Greater(demo.BoardCamera.pixelWidth, 1, "a real viewport is needed for queued input");
            return demo;
        }

        private static float BoardRegionRight() => LedgeHudGutter.LeftEdgePixels(Screen.width, Screen.height);

        private static Vector2 ScreenOfSpace(LedgeMouseDemo demo, LedgePosition pos)
        {
            Assert.IsTrue(demo.Controller.TryGetSpaceWorldPosition(pos, out var w), $"{pos} has a world position");
            var sp = demo.BoardCamera.WorldToScreenPoint(w);
            return new Vector2(sp.x, sp.y);
        }

        /// A space's displayed position, asserted to be on the board region.
        private static Vector2 RequireBoardPoint(LedgeMouseDemo demo, LedgePosition pos)
        {
            var p = ScreenOfSpace(demo, pos);
            Assert.That(p.x, Is.InRange(1f, (float)Screen.width - 1f), $"{pos} is on screen (x {p.x})");
            Assert.That(p.y, Is.InRange(1f, (float)Screen.height - 1f), $"{pos} is on screen (y {p.y})");
            Assert.IsFalse(demo.IsPointerOverHud(p), $"{pos} is not under the HUD ({p})");
            return p;
        }

        private static Vector2 SeamPoint(LedgeMouseDemo demo) =>
            Vector2.Lerp(ScreenOfSpace(demo, Ember), ScreenOfSpace(demo, Cinder), 0.5f);

        private IEnumerator Scroll(Vector2 p, float notches)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = p, scroll = new Vector2(0f, notches) });
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = p });
            yield return null;
        }

        private IEnumerator Click(Vector2 p, MouseButton button)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = p }.WithButton(button, true));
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

        private IEnumerator PressKey(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        private IEnumerator HoldKeys(Key[] keys, int frames)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            for (int i = 0; i < frames; i++) yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        /// `held` goes down first and stays down for a few frames on either
        /// side of a tap of `tap`, exactly like a player holding a camera key.
        private IEnumerator PressWhileHolding(Key held, Key tap)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(held));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(held, tap));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(held));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        /// Steers with W/A/S/D until `point` sits within `tolerance` px of
        /// `goal` (or `maxSeconds` of real time pass) — a player's framing.
        /// Real time, not frames: the pan is speed x elapsed time, and
        /// batchmode editor frames can be well under a millisecond.
        private IEnumerator KeyPanUntil(System.Func<Vector2> point, Vector2 goal, float tolerance, float maxSeconds)
        {
            var keys = new List<Key>(2);
            float until = Time.realtimeSinceStartup + maxSeconds;
            while (Time.realtimeSinceStartup < until)
            {
                var e = goal - point();
                if (Mathf.Abs(e.x) <= tolerance && Mathf.Abs(e.y) <= tolerance) break;
                keys.Clear();
                if (e.y < -tolerance) keys.Add(Key.W);        // the point is above the goal: slide the board down
                else if (e.y > tolerance) keys.Add(Key.S);
                if (e.x < -tolerance) keys.Add(Key.D);        // the point is right of the goal: slide the board left
                else if (e.x > tolerance) keys.Add(Key.A);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys.ToArray()));
                yield return null;
            }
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
                  .Append(" moved=").Append(cs.HasUsedFreeMove)
                  .Append(" dark=").Append(cs.Energy.DarkCount).Append(" light=").Append(cs.Energy.LightCount).Append('\n');
            }
            sb.Append("mouse selected=").Append(demo.HasSelection);
            if (demo.HasSelection) sb.Append(" id=").Append(demo.SelectedId.Value);
            sb.Append(" menu=").Append(demo.IsMenuOpen).Append(" executed=").Append(demo.ExecutedActionCount)
              .Append(" markers=");
            foreach (var m in demo.Markers) sb.Append(m.ToString()).Append(' ');
            sb.Append("\nkeyboard open=").Append(fight.IsSelectionOpen).Append(" highlight=").Append(fight.HighlightedIndex)
              .Append(" layout=").Append(fight.Layout);
            if (fight.TryGetHighlightedTarget(out var armed))
                sb.Append(" armed=").Append(armed.ZoneId).Append('/').Append(armed.SpaceId);
            return sb.ToString();
        }
    }
}
