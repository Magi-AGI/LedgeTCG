using Magi.LedgeTCG.Demo;
using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// v11 camera maths, with no scene: WASD pan relative to the camera's
    /// heading, middle-drag orbit (yaw) and tilt (pitch) about a fixed
    /// board pivot, the pitch clamps, and cursor-anchored wheel zoom at an
    /// orbited / tilted pose.
    ///
    /// Like LedgeBoardZoomTests, every screen-space claim is checked against
    /// an INDEPENDENT pinhole projection of the Match-scene camera (pos
    /// 6.7/16.5/-2.5, pitch 65, vertical FOV 40, 1280x720), generalised here
    /// to any camera rotation, so a wrong formula cannot pass by agreeing
    /// with itself.
    public sealed class LedgeBoardCameraTests
    {
        private static readonly Vector3 HomePos = new(6.7f, 16.5f, -2.5f);
        private static readonly Quaternion HomeRot = Quaternion.Euler(65f, 0f, 0f);
        private static readonly Vector3 Up = Vector3.up;   // the board plane is y = 0
        private const float HomePitch = 65f;
        private const float FovDeg = 40f;
        private const float W = 1280f;
        private const float H = 720f;
        private static readonly Vector2 ScreenCentre = new(W * 0.5f, H * 0.5f);

        private static Vector3 HomeForward => HomeRot * Vector3.forward;
        private static float HomeDistance => HomePos.y / -HomeForward.y;
        private static Vector3 HomeCenter => HomePos + HomeForward * HomeDistance;

        private static Vector2 Project(Vector3 camPos, Quaternion camRot, Vector3 world)
        {
            var local = Quaternion.Inverse(camRot) * (world - camPos);
            float t = Mathf.Tan(FovDeg * 0.5f * Mathf.Deg2Rad);
            float xNdc = local.x / (local.z * t * (W / H));
            float yNdc = local.y / (local.z * t);
            return new Vector2((xNdc + 1f) * 0.5f * W, (yNdc + 1f) * 0.5f * H);
        }

        /// The y = 0 board point under `pixel`, or false when that pixel's
        /// ray never comes down to the board (above the horizon).
        private static bool TryHitBoard(Vector3 camPos, Quaternion camRot, Vector2 pixel, out Vector3 hit)
        {
            float t = Mathf.Tan(FovDeg * 0.5f * Mathf.Deg2Rad);
            var dirLocal = new Vector3(
                (pixel.x / W * 2f - 1f) * t * (W / H), (pixel.y / H * 2f - 1f) * t, 1f);
            var dir = camRot * dirLocal;
            hit = default;
            if (dir.y >= -1e-6f) return false;
            hit = camPos + dir * (-camPos.y / dir.y);
            return true;
        }

        private static Quaternion Rot(float yaw, float pitch) =>
            LedgeBoardZoom.OrbitRotation(HomeRot, Up, yaw, pitch, HomePitch);

        private static Vector3 CamPos(Vector3 center, Quaternion rot, float m) =>
            LedgeBoardZoom.CameraPositionFor(center, rot * Vector3.forward, HomeDistance, m);

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z).normalized;

        private static readonly (float yaw, float pitch)[] Poses =
        {
            (0f, HomePitch), (90f, HomePitch), (180f, HomePitch), (-90f, HomePitch),
            (90f, 40f), (180f, LedgeBoardZoom.MaxPitch), (-45f, LedgeBoardZoom.MinPitch), (30f, 80f),
        };

        // ================= the home pose =================

        [Test]
        public void Home_yaw_and_pitch_reproduce_the_authored_overview_exactly()
        {
            Assert.AreEqual(HomePitch, LedgeBoardZoom.PitchOf(HomeForward, Up), 1e-3f,
                "the overview camera looks 65 degrees down at the board");
            Assert.Less(Quaternion.Angle(HomeRot, Rot(0f, HomePitch)), 1e-4f,
                "yaw 0 at the home pitch is the authored overview rotation, not an approximation of it");
            Assert.Greater(LedgeBoardZoom.MinPitch, 0f, "the lowest tilt is still above the board plane");
            Assert.Less(LedgeBoardZoom.MaxPitch, 90f, "the highest tilt stops short of straight down");
            Assert.That(HomePitch, Is.InRange(LedgeBoardZoom.MinPitch, LedgeBoardZoom.MaxPitch),
                "the overview itself is inside the tilt range");
        }

        // ================= WASD =================

        [Test]
        public void Wasd_moves_the_view_relative_to_the_heading_at_0_90_180_minus90_yaw_and_tilted()
        {
            foreach (var (yaw, pitch) in Poses)
            {
                var rot = Rot(yaw, pitch);
                var heading = Flat(rot * Vector3.forward);
                var right = Flat(rot * Vector3.right);
                var w = LedgeBoardZoom.KeyPanDelta(new Vector2(0f, 1f), rot, Up, 2f, 0.1f);
                var d = LedgeBoardZoom.KeyPanDelta(new Vector2(1f, 0f), rot, Up, 2f, 0.1f);
                var s = LedgeBoardZoom.KeyPanDelta(new Vector2(0f, -1f), rot, Up, 2f, 0.1f);
                var a = LedgeBoardZoom.KeyPanDelta(new Vector2(-1f, 0f), rot, Up, 2f, 0.1f);
                string at = $"yaw {yaw}, pitch {pitch}";

                Assert.Greater(w.magnitude, 1e-4f, $"{at}: W moves the view");
                Assert.AreEqual(0f, w.y, 1e-6f, $"{at}: panning stays on the board plane");
                Assert.Greater(Vector3.Dot(w.normalized, heading), 0.9999f, $"{at}: W = forward along where the camera looks");
                Assert.Greater(Vector3.Dot(d.normalized, right), 0.9999f, $"{at}: D = the camera's right");
                Assert.Less(Vector3.Distance(s, -w), 1e-6f, $"{at}: S is exactly the reverse of W");
                Assert.Less(Vector3.Distance(a, -d), 1e-6f, $"{at}: A is exactly the reverse of D");

                // In screen terms: after W the board point that was at the
                // screen centre has slid DOWN the screen (the view went
                // forward), and after D it has slid LEFT (the view went right).
                var cam = CamPos(new Vector3(5f, 0f, 7f), rot, 2f);
                Assert.IsTrue(TryHitBoard(cam, rot, ScreenCentre, out var mid), $"{at}: the centre ray meets the board");
                Assert.Less(Project(cam + w, rot, mid).y, ScreenCentre.y - 1f, $"{at}: W slides the board down the screen");
                Assert.AreEqual(ScreenCentre.x, Project(cam + w, rot, mid).x, 0.5f, $"{at}: ...and not sideways");
                Assert.Less(Project(cam + d, rot, mid).x, ScreenCentre.x - 1f, $"{at}: D slides the board to the left");
                Assert.AreEqual(ScreenCentre.y, Project(cam + d, rot, mid).y, 0.5f, $"{at}: ...and not up or down");
            }

            // The named headings, in world terms.
            Assert.Greater(Vector3.Dot(LedgeBoardZoom.KeyPanDelta(Vector2.up, Rot(0f, HomePitch), Up, 1f, 1f).normalized, Vector3.forward), 0.9999f);
            Assert.Greater(Vector3.Dot(LedgeBoardZoom.KeyPanDelta(Vector2.up, Rot(90f, HomePitch), Up, 1f, 1f).normalized, Vector3.right), 0.9999f);
            Assert.Greater(Vector3.Dot(LedgeBoardZoom.KeyPanDelta(Vector2.up, Rot(180f, HomePitch), Up, 1f, 1f).normalized, Vector3.back), 0.9999f);
        }

        [Test]
        public void Wasd_pan_is_frame_rate_independent_equal_time_gives_equal_displacement()
        {
            var rot = Rot(30f, 50f);
            var keys = new Vector2(1f, 1f);
            float m = 3f;
            var oneStep = LedgeBoardZoom.KeyPanDelta(keys, rot, Up, m, 0.1f);
            var tenSteps = Vector3.zero;
            for (int i = 0; i < 10; i++) tenSteps += LedgeBoardZoom.KeyPanDelta(keys, rot, Up, m, 0.01f);
            var uneven = Vector3.zero;
            foreach (var dt in new[] { 0.03f, 0.05f, 0.02f }) uneven += LedgeBoardZoom.KeyPanDelta(keys, rot, Up, m, dt);

            Assert.Greater(oneStep.magnitude, 1e-4f, "the keys move the view");
            Assert.Less(Vector3.Distance(oneStep, tenSteps), 1e-5f, "10 frames of 10 ms = 1 frame of 100 ms");
            Assert.Less(Vector3.Distance(oneStep, uneven), 1e-5f, "uneven frames summing to 100 ms = 1 frame of 100 ms");
        }

        [Test]
        public void A_diagonal_is_not_faster_than_a_cardinal()
        {
            foreach (var (yaw, pitch) in Poses)
            {
                var rot = Rot(yaw, pitch);
                float cardinal = LedgeBoardZoom.KeyPanDelta(new Vector2(0f, 1f), rot, Up, 2f, 0.1f).magnitude;
                float diagonal = LedgeBoardZoom.KeyPanDelta(new Vector2(1f, 1f), rot, Up, 2f, 0.1f).magnitude;
                Assert.Greater(cardinal, 1e-4f);
                Assert.AreEqual(cardinal, diagonal, 1e-6f, $"yaw {yaw}, pitch {pitch}: W+D is as fast as W, not 1.41x");
            }
        }

        [Test]
        public void Pan_speed_is_the_overview_speed_divided_by_the_magnification()
        {
            var rot = Rot(0f, HomePitch);
            float at1 = LedgeBoardZoom.KeyPanDelta(Vector2.up, rot, Up, 1f, 0.25f).magnitude;
            float at6 = LedgeBoardZoom.KeyPanDelta(Vector2.up, rot, Up, 6f, 0.25f).magnitude;
            Assert.AreEqual(LedgeBoardZoom.KeyPanSpeedAtOverview * 0.25f, at1, 1e-5f, "board units per second at 1x");
            Assert.AreEqual(at1 / 6f, at6, 1e-6f,
                "at 6x the view creeps six times slower, so the same key-hold crosses the same share of the screen");
        }

        // ================= middle-drag orbit and tilt =================

        [Test]
        public void Horizontal_drag_turns_only_yaw_and_vertical_drag_tilts_only_pitch()
        {
            float k = LedgeBoardZoom.OrbitDegreesPerPixel;
            var turned = LedgeBoardZoom.OrbitAngles(10f, 50f, new Vector2(100f, 0f));
            Assert.AreEqual(10f + 100f * k, turned.x, 1e-4f, "dragging right turns the view right");
            Assert.AreEqual(50f, turned.y, 1e-6f, "a horizontal drag leaves the tilt alone");

            var tilted = LedgeBoardZoom.OrbitAngles(10f, 50f, new Vector2(0f, -40f));
            Assert.AreEqual(10f, tilted.x, 1e-6f, "a vertical drag leaves the heading alone");
            Assert.AreEqual(50f + 40f * k, tilted.y, 1e-4f, "dragging DOWN tilts toward top-down");
            Assert.AreEqual(50f - 40f * k, LedgeBoardZoom.OrbitAngles(10f, 50f, new Vector2(0f, 40f)).y, 1e-4f,
                "dragging UP lowers the camera toward a side-on look");
        }

        [Test]
        public void Orbit_and_tilt_keep_the_board_pivot_fixed_through_a_full_turn()
        {
            var pivot = new Vector3(4.2f, 0f, 6.1f);
            foreach (float m in new[] { 1f, 2.5f, 6f })
                foreach (float pitch in new[] { LedgeBoardZoom.MinPitch, HomePitch, LedgeBoardZoom.MaxPitch })
                    for (float yaw = -180f; yaw <= 180f; yaw += 15f)
                    {
                        var rot = Rot(yaw, pitch);
                        var cam = CamPos(pivot, rot, m);
                        Assert.IsTrue(TryHitBoard(cam, rot, ScreenCentre, out var hit));
                        Assert.Less(Vector3.Distance(hit, pivot), 1e-3f,
                            $"m {m}, yaw {yaw}, pitch {pitch}: the screen centre still looks at the same board point");
                        Assert.AreEqual(HomeDistance / m, Vector3.Distance(cam, pivot), 1e-3f,
                            "orbiting never changes the zoom distance");
                        Assert.AreEqual(pitch, LedgeBoardZoom.PitchOf(rot * Vector3.forward, Up), 1e-3f,
                            "the camera looks down at exactly the tilt asked for");
                    }
        }

        [Test]
        public void Pitch_is_clamped_and_no_drag_sequence_puts_the_camera_below_or_through_the_board()
        {
            float yaw = 0f, pitch = HomePitch;
            var drags = new[]
            {
                new Vector2(5000f, -5000f), new Vector2(-12000f, 9000f), new Vector2(3f, -7000f),
                new Vector2(0f, 7000f), new Vector2(-1e6f, -1e6f), new Vector2(1e6f, 1e6f), new Vector2(17f, -3f),
            };
            var pivot = new Vector3(3f, 0f, 9f);
            foreach (var drag in drags)
            {
                var a = LedgeBoardZoom.OrbitAngles(yaw, pitch, drag);
                yaw = a.x;
                pitch = a.y;
                Assert.That(pitch, Is.InRange(LedgeBoardZoom.MinPitch, LedgeBoardZoom.MaxPitch), $"after drag {drag}");
                Assert.That(yaw, Is.InRange(-180f, 180f), $"after drag {drag}");
                var rot = Rot(yaw, pitch);
                foreach (float m in new[] { 1f, 1.25f, 3f, 6f })
                {
                    var cam = CamPos(pivot, rot, m);
                    Assert.Greater(cam.y, (HomeDistance / LedgeBoardZoom.MaxMagnification)
                                          * Mathf.Sin(LedgeBoardZoom.MinPitch * Mathf.Deg2Rad) - 1e-3f,
                        $"drag {drag}, {m}x: the camera stays clearly above the board");
                    Assert.Greater(Vector3.Dot(rot * Vector3.up, Up), 0f, $"drag {drag}: never upside down");
                    Assert.Less(Vector3.Dot(rot * Vector3.forward, Up), 0f, $"drag {drag}: always looking down at the board");
                }
            }
            Assert.AreEqual(LedgeBoardZoom.MinPitch, LedgeBoardZoom.ClampPitch(-90f), 1e-6f);
            Assert.AreEqual(LedgeBoardZoom.MaxPitch, LedgeBoardZoom.ClampPitch(270f), 1e-6f);
        }

        [Test]
        public void Yaw_wraps_freely_so_a_full_turn_comes_back_to_the_start()
        {
            Assert.AreEqual(10f, LedgeBoardZoom.WrapYaw(370f), 1e-4f);
            Assert.AreEqual(170f, LedgeBoardZoom.WrapYaw(-190f), 1e-4f);
            Assert.That(LedgeBoardZoom.WrapYaw(540f), Is.InRange(-180f, 180f));

            float yaw = 0f, pitch = HomePitch;
            float quarter = 90f / LedgeBoardZoom.OrbitDegreesPerPixel;
            for (int i = 0; i < 4; i++)
            {
                var a = LedgeBoardZoom.OrbitAngles(yaw, pitch, new Vector2(quarter, 0f));
                yaw = a.x;
                pitch = a.y;
            }
            Assert.AreEqual(0f, Mathf.DeltaAngle(0f, yaw), 1e-3f, "four quarter turns are a full turn");
            Assert.Less(Quaternion.Angle(HomeRot, Rot(yaw, pitch)), 1e-3f, "and the camera faces the way it started");
        }

        [Test]
        public void The_horizon_stays_level_at_every_heading_and_tilt()
        {
            for (float yaw = -180f; yaw <= 180f; yaw += 30f)
                foreach (float pitch in new[] { LedgeBoardZoom.MinPitch, 45f, HomePitch, LedgeBoardZoom.MaxPitch })
                    Assert.AreEqual(0f, Vector3.Dot(Rot(yaw, pitch) * Vector3.right, Up), 1e-5f,
                        $"yaw {yaw}, pitch {pitch}: no roll — the camera's right stays parallel to the board");
        }

        // ================= wheel zoom at an orbited / tilted camera =================

        [Test]
        public void Cursor_anchored_zoom_keeps_the_board_point_under_the_cursor_at_orbited_and_tilted_poses()
        {
            var center = new Vector3(5f, 0f, 7f);
            var pixels = new[] { new Vector2(445f, 200f), new Vector2(200f, 100f), new Vector2(900f, 300f), ScreenCentre };
            foreach (var (yaw, pitch) in Poses)
            {
                var rot = Rot(yaw, pitch);
                float m = 2f, next = 2f * 1.25f;
                var cam = CamPos(center, rot, m);
                foreach (var u in pixels)
                {
                    if (!TryHitBoard(cam, rot, u, out var anchor)) continue;
                    var c2 = LedgeBoardZoom.ZoomAboutPoint(center, anchor, m, next);
                    var cam2 = CamPos(c2, rot, next);
                    Assert.Less(Vector2.Distance(Project(cam2, rot, anchor), u), 0.05f,
                        $"yaw {yaw}, pitch {pitch}, pixel {u}: the board point under the cursor stays under it");
                }
            }
        }

        [Test]
        public void Pan_then_orbit_then_tilt_then_zoom_stays_self_consistent_and_zooms_back_to_the_overview()
        {
            var c = HomeCenter;
            float m = 1f, yaw = 0f, pitch = HomePitch;
            var rot = Rot(yaw, pitch);

            void CheckPivot(string when)
            {
                var cam = CamPos(c, rot, m);
                Assert.IsTrue(TryHitBoard(cam, rot, ScreenCentre, out var hit), $"{when}: centre ray meets the board");
                Assert.Less(Vector3.Distance(hit, c), 1e-3f, $"{when}: the pivot is where the camera looks");
                Assert.Greater(cam.y, 0f, $"{when}: above the board");
            }

            void ZoomInAt(Vector2 u, string when)
            {
                var cam = CamPos(c, rot, m);
                Assert.IsTrue(TryHitBoard(cam, rot, u, out var anchor), $"{when}: the cursor is over the board");
                float next = Mathf.Min(m * LedgeBoardZoom.StepFactor, LedgeBoardZoom.MaxMagnification);
                c = LedgeBoardZoom.ZoomAboutPoint(c, anchor, m, next);
                m = next;
                Assert.Less(Vector2.Distance(Project(CamPos(c, rot, m), rot, anchor), u), 0.05f,
                    $"{when}: no drift — the anchor is still under the cursor");
                CheckPivot(when);
            }

            c += LedgeBoardZoom.KeyPanDelta(Vector2.up, rot, Up, m, 0.5f);
            CheckPivot("after W");
            var a = LedgeBoardZoom.OrbitAngles(yaw, pitch, new Vector2(400f, 0f)); yaw = a.x; pitch = a.y; rot = Rot(yaw, pitch);
            CheckPivot("after orbit");
            a = LedgeBoardZoom.OrbitAngles(yaw, pitch, new Vector2(0f, 100f)); yaw = a.x; pitch = a.y; rot = Rot(yaw, pitch);
            CheckPivot("after tilt");
            for (int i = 0; i < 3; i++) ZoomInAt(new Vector2(300f, 250f), $"zoom in {i + 1}");
            c += LedgeBoardZoom.KeyPanDelta(Vector2.right, rot, Up, m, 0.3f);
            CheckPivot("after D");
            a = LedgeBoardZoom.OrbitAngles(yaw, pitch, new Vector2(-900f, -300f)); yaw = a.x; pitch = a.y; rot = Rot(yaw, pitch);
            CheckPivot("after second orbit + tilt");
            ZoomInAt(new Vector2(500f, 200f), "zoom in after the second orbit");

            // Wheel all the way out about the home anchor: the centre walks
            // back to the overview centre exactly, whatever was done before.
            while (m > 1f + 1e-4f)
            {
                float next = Mathf.Max(1f, m / LedgeBoardZoom.StepFactor);
                var anchor = LedgeBoardZoom.HomeAnchor(c, HomeCenter, m);
                c = LedgeBoardZoom.ZoomAboutPoint(c, anchor, m, next);
                m = next;
            }
            Assert.Less(Vector3.Distance(c, HomeCenter), 1e-3f, "zooming out lands on the overview centre");
        }
    }
}
