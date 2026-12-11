using Magi.LedgeBoardGame.Models;
using Magi.LedgeTCG.Demo;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// v5 contracts that need no scene: the zoom maths, its clamp bounds, the
    /// HUD gutter arithmetic, and the black-on-light card text rule.
    ///
    /// The zoom maths is checked against an independent pinhole projection
    /// of the Match-scene camera (pos 6.7/16.5/-2.5, pitch 65, vertical FOV
    /// 40, 1280x720) rather than against the formulas themselves, so a wrong
    /// formula cannot pass by agreeing with itself.
    public sealed class LedgeBoardZoomTests
    {
        private static readonly Vector3 HomePos = new(6.7f, 16.5f, -2.5f);
        private static readonly Quaternion HomeRot = Quaternion.Euler(65f, 0f, 0f);
        private const float FovDeg = 40f;
        private const float W = 1280f;
        private const float H = 720f;

        private static Vector3 Forward => HomeRot * Vector3.forward;

        /// Distance along the camera's forward axis to the y = 0 board plane.
        private static float HomeDistance => HomePos.y / -Forward.y;

        private static Vector3 HomeCenter => HomePos + Forward * HomeDistance;

        private static Vector2 Project(Vector3 camPos, Vector3 world)
        {
            var local = Quaternion.Inverse(HomeRot) * (world - camPos);
            float t = Mathf.Tan(FovDeg * 0.5f * Mathf.Deg2Rad);
            float xNdc = local.x / (local.z * t * (W / H));
            float yNdc = local.y / (local.z * t);
            return new Vector2((xNdc + 1f) * 0.5f * W, (yNdc + 1f) * 0.5f * H);
        }

        private static Vector3 HitBoard(Vector3 camPos, Vector2 pixel)
        {
            float t = Mathf.Tan(FovDeg * 0.5f * Mathf.Deg2Rad);
            var dirLocal = new Vector3(
                (pixel.x / W * 2f - 1f) * t * (W / H), (pixel.y / H * 2f - 1f) * t, 1f);
            var dir = HomeRot * dirLocal;
            float s = -camPos.y / dir.y;
            return camPos + dir * s;
        }

        // ================= zoom maths =================

        [Test]
        public void ZoomIn_KeepsTheBoardPointUnderTheCursorOnTheSamePixel()
        {
            var pixels = new[]
            {
                new Vector2(445f, 360f), new Vector2(200f, 100f), new Vector2(700f, 650f),
                new Vector2(640f, 360f), new Vector2(60f, 690f),
            };
            foreach (var u in pixels)
            {
                var anchor = HitBoard(HomePos, u);
                Assert.Less(Vector2.Distance(Project(HomePos, anchor), u), 0.05f,
                    "test projection sanity: the overview camera sees the anchor at its pixel");

                foreach (var m in new[] { 1.25f, 2f, 3.05f, LedgeBoardZoom.MaxMagnification })
                {
                    var center = LedgeBoardZoom.ZoomAboutPoint(HomeCenter, anchor, 1f, m);
                    var camPos = LedgeBoardZoom.CameraPositionFor(center, Forward, HomeDistance, m);
                    Assert.Less(Vector2.Distance(Project(camPos, anchor), u), 0.05f,
                        $"zooming 1x -> {m}x about the cursor point must keep it on pixel {u}");
                    Assert.AreEqual(HomePos.y / m, camPos.y, 1e-3f,
                        "a dolly at fixed orientation scales the camera height by 1/m");
                }
            }
        }

        [Test]
        public void ChainedZoomIns_AboutDifferentPoints_EachKeepTheirOwnPixel()
        {
            float m = 1f;
            var center = HomeCenter;
            var cursorPixels = new[] { new Vector2(445f, 360f), new Vector2(520f, 380f), new Vector2(300f, 300f) };
            foreach (var u in cursorPixels)
            {
                var camPos = LedgeBoardZoom.CameraPositionFor(center, Forward, HomeDistance, m);
                var anchor = HitBoard(camPos, u);
                float next = LedgeBoardZoom.ClampMagnification(m * LedgeBoardZoom.StepFactor);
                center = LedgeBoardZoom.ZoomAboutPoint(center, anchor, m, next);
                m = next;
                var after = LedgeBoardZoom.CameraPositionFor(center, Forward, HomeDistance, m);
                Assert.Less(Vector2.Distance(Project(after, anchor), u), 0.05f,
                    $"notch to {m}x must keep the hovered point on {u}");
            }
        }

        [Test]
        public void ZoomOut_AboutTheHomeAnchor_AlwaysLandsExactlyOnTheOverview()
        {
            // Zoom in about three different points, the way a player wanders.
            float m = 1f;
            var center = HomeCenter;
            foreach (var u in new[] { new Vector2(445f, 360f), new Vector2(150f, 600f), new Vector2(700f, 120f) })
            {
                for (int i = 0; i < 3; i++)
                {
                    var camPos = LedgeBoardZoom.CameraPositionFor(center, Forward, HomeDistance, m);
                    var anchor = HitBoard(camPos, u);
                    float next = LedgeBoardZoom.ClampMagnification(m * LedgeBoardZoom.StepFactor);
                    center = LedgeBoardZoom.ZoomAboutPoint(center, anchor, m, next);
                    m = next;
                }
            }
            Assert.Greater(m, 5f, "setup: nine notches is deep in");

            // Zoom back out one notch at a time, about the home anchor.
            var previous = center;
            int steps = 0;
            while (m > 1f + LedgeBoardZoom.SnapEpsilon && steps < 50)
            {
                float next = Mathf.Max(1f, m / LedgeBoardZoom.StepFactor);
                var anchor = LedgeBoardZoom.HomeAnchor(center, HomeCenter, m);
                center = LedgeBoardZoom.ZoomAboutPoint(center, anchor, m, next);

                // Every zoom-out step moves the centre straight toward home.
                var toHomeBefore = HomeCenter - previous;
                var moved = center - previous;
                if (toHomeBefore.sqrMagnitude > 1e-8f && moved.sqrMagnitude > 1e-10f)
                    Assert.Greater(Vector3.Dot(toHomeBefore.normalized, moved.normalized), 0.9999f,
                        "zoom-out walks the view centre in a straight line back to the overview");
                previous = center;
                m = next;
                steps++;
            }
            Assert.AreEqual(1f, m, 1e-6f, "zooming out ends at exactly 1x");
            Assert.Less(Vector3.Distance(center, HomeCenter), 1e-3f,
                "fully zoomed out IS the overview framing, however the player zoomed in");
        }

        [Test]
        public void HomeAnchor_AfterOneZoomIn_IsTheZoomInPoint_SoOutRetracesIn()
        {
            var anchor = HitBoard(HomePos, new Vector2(445f, 360f));
            float m = 3.05f;
            var center = LedgeBoardZoom.ZoomAboutPoint(HomeCenter, anchor, 1f, m);
            var home = LedgeBoardZoom.HomeAnchor(center, HomeCenter, m);
            Assert.Less(Vector3.Distance(home, anchor), 1e-3f);
        }

        [Test]
        public void CameraPosition_AtOneX_IsTheOverviewPose()
        {
            var pos = LedgeBoardZoom.CameraPositionFor(HomeCenter, Forward, HomeDistance, 1f);
            Assert.Less(Vector3.Distance(pos, HomePos), 1e-3f);
        }

        // ================= clamp bounds =================

        [Test]
        public void Magnification_IsClampedBetweenTheOverviewAndSixX()
        {
            Assert.AreEqual(1f, LedgeBoardZoom.MinMagnification, "the zoomed-out end is the overview");
            Assert.AreEqual(6f, LedgeBoardZoom.MaxMagnification,
                "the close-up bound chosen from the v5 1280x720 player capture");
            Assert.AreEqual(1f, LedgeBoardZoom.ClampMagnification(0.2f));
            Assert.AreEqual(1f, LedgeBoardZoom.ClampMagnification(1f));
            Assert.AreEqual(3f, LedgeBoardZoom.ClampMagnification(3f));
            Assert.AreEqual(6f, LedgeBoardZoom.ClampMagnification(6f));
            Assert.AreEqual(6f, LedgeBoardZoom.ClampMagnification(1000f));

            // Reachable in a handful of notches, not dozens.
            Assert.Less(Mathf.Pow(LedgeBoardZoom.StepFactor, 8f), LedgeBoardZoom.MaxMagnification);
            Assert.Greater(Mathf.Pow(LedgeBoardZoom.StepFactor, 9f), LedgeBoardZoom.MaxMagnification);
        }

        [Test]
        public void ScrollNotches_UniformRangeIsOnePerNotch_PlatformRangeIs120()
        {
            Assert.AreEqual(1f, LedgeBoardZoom.NotchesFromScroll(1f, false));
            Assert.AreEqual(-1f, LedgeBoardZoom.NotchesFromScroll(-1f, false));
            Assert.AreEqual(1f, LedgeBoardZoom.NotchesFromScroll(120f, true));
            Assert.AreEqual(-2f, LedgeBoardZoom.NotchesFromScroll(-240f, true));
        }

        // ================= v11 WASD pan (replaces the v8 grab-to-pan) =================

        /// The v8 pan property carried over to the keys: for a fixed
        /// orientation and magnification, a key-pan step slides the board
        /// point under EVERY pixel by exactly the step, and never zooms.
        [Test]
        public void KeyPan_SlidesTheWholeViewByTheKeyStep_AtFixedZoom()
        {
            float m = 3f;
            var center = LedgeBoardZoom.ZoomAboutPoint(HomeCenter, HitBoard(HomePos, new Vector2(445f, 360f)), 1f, m);
            var cam0 = LedgeBoardZoom.CameraPositionFor(center, Forward, HomeDistance, m);
            var step = LedgeBoardZoom.KeyPanDelta(new Vector2(-1f, 1f), HomeRot, Vector3.up, m, 0.25f);
            Assert.Greater(step.magnitude, 1e-3f, "A+W moves the view");
            var cam1 = LedgeBoardZoom.CameraPositionFor(center + step, Forward, HomeDistance, m);
            foreach (var pixel in new[] { new Vector2(420f, 240f), new Vector2(700f, 600f), new Vector2(501f, 381f) })
                Assert.Less(Vector3.Distance(HitBoard(cam1, pixel), HitBoard(cam0, pixel) + step), 1e-3f,
                    $"the board under {pixel} moved by exactly the key step");
            Assert.AreEqual(cam0.y, cam1.y, 1e-4f, "panning never changes the zoom (camera height)");
        }

        [Test]
        public void ControlHint_NamesWheelZoom_WasdPan_MiddleDragRotateTilt_AndReset()
        {
            StringAssert.Contains("wheel=zoom", LedgeBoardZoom.ControlHint);
            StringAssert.Contains("WASD=pan", LedgeBoardZoom.ControlHint);
            StringAssert.Contains("MMB=turn/tilt", LedgeBoardZoom.ControlHint);
            StringAssert.Contains("R=reset", LedgeBoardZoom.ControlHint);
            StringAssert.DoesNotContain("drag = pan", LedgeBoardZoom.ControlHint,
                "v11: the middle button rotates and tilts; WASD pans");
            StringAssert.DoesNotContain("wheel-click", LedgeBoardZoom.ControlHint, "R is the only reset");
        }

        [Test]
        public void ZoomHint_IsOneShortLine()
        {
            StringAssert.DoesNotContain("\n", LedgeBoardZoom.ControlHint);
            // v11 names one more control (rotate/tilt); 48 keeps the HUD's
            // "ZOOM 1.0x: ..." line inside its one-line 60-character budget
            // (LedgeBoardZoomPlayTests.Mouse_HUD_carries_a_compact_live_zoom_hint).
            Assert.LessOrEqual(LedgeBoardZoom.ControlHint.Length, 48,
                "the zoom hint must stay compact — oversized on-screen instructions were a v4 fix");
        }

        // ================= HUD gutter =================

        [Test]
        public void HudGutter_LeftEdge_MatchesTheHudPanelsAtAnyHeight()
        {
            // 1280x720: 1280 - (12 + 412) = 856, the HUD panels' left edge.
            Assert.AreEqual(856f, LedgeHudGutter.LeftEdgePixels(1280f, 720f), 1e-3f);
            Assert.AreEqual(LedgeFightDemoHud.GutterLeftEdge, LedgeHudGutter.LeftEdgePixels(1280f, 720f), 1e-3f);
            // The scalers match HEIGHT, so the gutter scales with Screen.height.
            Assert.AreEqual(1920f - 424f * 1.5f, LedgeHudGutter.LeftEdgePixels(1920f, 1080f), 1e-3f);
            Assert.AreEqual(640f - 424f * (480f / 720f), LedgeHudGutter.LeftEdgePixels(640f, 480f), 1e-3f);

            Assert.IsTrue(LedgeHudGutter.Contains(new Vector2(900f, 360f), 1280f, 720f));
            Assert.IsTrue(LedgeHudGutter.Contains(new Vector2(856f, 10f), 1280f, 720f));
            Assert.IsFalse(LedgeHudGutter.Contains(new Vector2(855f, 360f), 1280f, 720f));
            Assert.IsFalse(LedgeHudGutter.Contains(new Vector2(445f, 360f), 1280f, 720f));
        }

        // ================= black text on light faces =================

        private static readonly Color LightFace = new(0.92f, 0.90f, 0.82f);
        private static readonly Color DarkFace = new(0.18f, 0.18f, 0.22f);

        [Test]
        public void LabelColour_IsBlackOnLightFaces_AndWhiteOnlyOnDarkFaces()
        {
            Assert.AreEqual(Color.black, LedgeCardView.LabelColorFor(LightFace),
                "the cream Light-tone face every imported card uses gets black text");
            Assert.AreEqual(Color.black, LedgeCardView.LabelColorFor(LedgeCardView.PlaceholderFaceColor),
                "the grey placeholder face is light enough for black too");
            Assert.AreEqual(Color.white, LedgeCardView.LabelColorFor(DarkFace),
                "a Dark-tone face keeps white text, so the rule cannot hide a dark card's name");

            Assert.AreEqual(1f, LedgeCardView.RelativeLuminance(Color.white), 1e-4f);
            Assert.AreEqual(0f, LedgeCardView.RelativeLuminance(Color.black), 1e-4f);
        }

        [Test]
        public void ImportedLightCard_NameLabel_ResolvesToBlack()
        {
            AssertNameLabelColour(Tone.Light, Color.black);
        }

        [Test]
        public void DarkToneCard_NameLabel_StaysWhite()
        {
            AssertNameLabelColour(Tone.Dark, Color.white);
        }

        private static void AssertNameLabelColour(Tone tone, Color expected)
        {
            var host = new GameObject("LabelColourGuard");
            var card = ScriptableObject.CreateInstance<LedgeCard>();
            bool priorIgnore = LogAssert.ignoreFailingMessages;
            try
            {
                // LedgeCardView.Build destroys primitive colliders with
                // Object.Destroy, which edit mode reports as an error log;
                // that is an artefact of building runtime views here.
                LogAssert.ignoreFailingMessages = true;
                card.displayName = "Ember Recruit";
                card.primaryTone = tone;
                card.secondaryTone = tone;
                card.bakedHtml = string.Empty;

                var view = host.AddComponent<LedgeCardView>();
                view.Build(new LedgeCardId(7), card);

                Assert.IsNotNull(view.NameLabel, "a card with no baked HTML renders a TMP name label");
                Assert.AreEqual("Ember Recruit", view.NameLabel.text);
                Assert.AreEqual(expected, view.NameLabel.color,
                    $"a {tone}-tone face must print its name in {expected}");
                Assert.AreEqual(expected, LedgeCardView.LabelColorFor(view.FaceColor),
                    "the label colour is derived from the face actually built");
            }
            finally
            {
                LogAssert.ignoreFailingMessages = priorIgnore;
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(card);
            }
        }

        [Test]
        public void Card_counters_are_board_game_discs_on_the_bare_strip_dark_first()
        {
            // v10 (CP025): energy is drawn ON THE CARD with the Ledge board
            // game's own counter sprites and palette — not as a text glyph —
            // on the strip the letterboxed face leaves bare, so no art, name,
            // rules or stats are covered.
            var host = new GameObject("CounterGuard");
            bool priorIgnore = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                var view = host.AddComponent<LedgeCardView>();
                view.Build(new LedgeCardId(7), null);
                var stack = new TokenStack();
                stack.ResolveEntry(Tone.Dark, 2);
                view.RefreshCounters(stack);

                var c = view.Counters;
                Assert.IsNotNull(c, "every card view carries a counter view");
                Assert.IsTrue(c.IsShowing);
                Assert.AreEqual(2, c.DarkDiscs);
                Assert.AreEqual(0, c.LightDiscs);
                var discs = c.ActiveDiscs;
                Assert.AreEqual(2, discs.Count);
                foreach (var d in discs)
                {
                    Assert.AreSame(Magi.LedgeBoardGame.Board.LedgeSpriteFactory.Counter, d.sprite,
                        "the disc is the board game's Counter sprite");
                    Assert.AreEqual(Magi.LedgeBoardGame.Board.LedgePalette.CounterDark, d.color);
                }

                // Off the face: the strip's centre is beyond the face's half-width.
                var canvas = c.transform.Find("CounterCanvas");
                Assert.IsNotNull(canvas);
                Assert.Greater(Mathf.Abs(canvas.localPosition.x), LedgeCardCounterView.FaceWorldWidth * 0.5f,
                    "counters sit on the bare strip, not on the card face");
                Assert.LessOrEqual(Mathf.Abs(canvas.localPosition.x) + LedgeCardCounterView.DiscDiameter * 0.57f,
                    LedgeCardView.WidthUnits * 0.5f + 1e-4f, "and inside the card's edge");

                // Light stacks above Dark, exactly like the board game's pile.
                stack.SetCount(Tone.Light, 1);
                view.RefreshCounters(stack);
                Assert.AreEqual(2, c.DarkDiscs);
                Assert.AreEqual(1, c.LightDiscs);
                Assert.AreEqual(Magi.LedgeBoardGame.Board.LedgePalette.CounterLight, c.ActiveDiscs[2].color);

                // Empty: nothing drawn.
                view.RefreshCounters(new TokenStack());
                Assert.IsFalse(c.IsShowing);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = priorIgnore;
                Object.DestroyImmediate(host);
            }
        }
    }
}
