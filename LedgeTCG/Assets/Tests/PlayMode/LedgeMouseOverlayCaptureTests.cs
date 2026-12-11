using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Magi.LedgeTCG.Demo;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace Magi.LedgeTCG.Tests.PlayMode
{
    /// Real pixel evidence for the v3 mouse highlights.
    ///
    /// The marker assertions in LedgeMouseDemoPlayTests prove the MODEL (which
    /// spaces, which kinds, which labels) and the overlay's visible count, but
    /// not that anything is legible on screen. A UI change cannot be closed on
    /// source review alone when runtime capture is feasible, so this renders
    /// the production camera into an offscreen RenderTexture and writes PNGs:
    /// one with nothing selected, one with the attacker selected and the
    /// highlight rings up.
    ///
    /// Offscreen by necessity. ScreenCapture.CaptureScreenshotAsTexture
    /// returns null in batchmode (no presentable backbuffer) and
    /// WaitForEndOfFrame can stall there forever, so the camera is rendered
    /// into a RenderTexture, read back and encoded. Needs a real graphics
    /// device: run WITHOUT -nographics, which a batchmode editor supports and
    /// which opens no window.
    ///
    /// It records frame statistics rather than failing on a blank frame, so a
    /// null graphics device produces honest "unverified" evidence instead of a
    /// confusing red test.
    public class LedgeMouseOverlayCaptureTests
    {
        private const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";
        private const int W = 1280, H = 720;

        /// Per-channel 0..255 delta a pixel must exceed to count as changed.
        /// Small but non-zero: shrugs off any 1-bit readback/encode jitter
        /// without hiding a real ring, which is drawn at full contrast.
        private const int DiffTolerance = 8;

        /// A single ring over one hex is already thousands of pixels at
        /// 1280x720, so this is a floor well below the real signal and well
        /// above any stray-pixel noise.
        private const int MinChangedPixels = 500;

        /// Rings over three spaces plus their glyph labels are a minority of
        /// the frame. Exceeding this means the whole image moved, which would
        /// not prove anything about highlights.
        private const double MaxChangedFraction = 0.50;

        [UnityTest]
        public IEnumerator Capture_overlay_highlight_frames_for_visual_evidence()
        {
#if !UNITY_EDITOR
            Assert.Ignore("Capture runs from the Editor's PlayMode runner.");
            yield break;
#else
            EditorSceneManager.LoadSceneInPlayMode(
                MatchScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;

            var demo = Object.FindFirstObjectByType<LedgeMouseDemo>();
            Assert.IsNotNull(demo, "Match.unity must carry LedgeMouseDemo");

            string dir = VerifyDirectory();
            Directory.CreateDirectory(dir);
            var log = new StringBuilder();
            log.AppendLine($"graphicsDeviceType={SystemInfo.graphicsDeviceType}");
            log.AppendLine($"Screen={Screen.width}x{Screen.height}");

            var cam = Camera.main ?? Object.FindFirstObjectByType<Camera>();
            Assert.IsNotNull(cam, "the Match scene has a camera");

            // Route the HUD canvases through the camera so they appear in an
            // offscreen render; a ScreenSpaceOverlay canvas does not.
            AttachCanvasToCamera(demo.Hud != null ? demo.Hud.Canvas : null, cam);
            var fight = demo.GetComponent<LedgeFightDemo>();
            AttachCanvasToCamera(fight != null && fight.Hud != null ? fight.Hud.Canvas : null, cam);
            yield return null;

            // --- frame 1: nothing selected ---
            var before = Capture(cam);
            var beforeStats = Analyze(before);
            var beforePixels = before.GetPixels32();
            string beforePath = Path.Combine(dir, "mouse-overlay-unselected.png");
            File.WriteAllBytes(beforePath, before.EncodeToPNG());
            log.AppendLine($"unselected: distinct={beforeStats.distinct} "
                           + $"stdDevLuma={beforeStats.stdDev:F4} "
                           + $"nonBackground={beforeStats.nonBackground} -> {beforePath}");
            Object.Destroy(before);

            // --- frame 2: attacker selected, highlights up ---
            demo.HandleLeftClick(ScreenPointOrZero(demo, LedgeFightDemo.AttackerPosition));
            yield return null;
            yield return null;

            Assert.IsTrue(demo.HasSelection, "the capture needs a live selection");
            log.AppendLine($"markers={demo.Markers.Count} "
                           + $"overlayVisible={(demo.Overlay != null ? demo.Overlay.VisibleMarkerCount : -1)}");
            foreach (var marker in demo.Markers)
                log.AppendLine($"  marker {marker.Kind} zone {marker.Position.ZoneId} "
                               + $"space {marker.Position.SpaceId} \"{marker.Label}\"");

            var after = Capture(cam);
            var afterStats = Analyze(after);
            var afterPixels = after.GetPixels32();
            string afterPath = Path.Combine(dir, "mouse-overlay-selected-highlights.png");
            File.WriteAllBytes(afterPath, after.EncodeToPNG());
            log.AppendLine($"selected: distinct={afterStats.distinct} "
                           + $"stdDevLuma={afterStats.stdDev:F4} "
                           + $"nonBackground={afterStats.nonBackground} -> {afterPath}");
            Object.Destroy(after);

            // The metric that actually proves new highlight pixels rendered:
            // a direct per-pixel diff of the two captured frames.
            //
            // nonBackground is NOT that metric and used to be asserted here by
            // mistake. It counts pixels differing from pixel[0], and the board
            // fills the whole viewport, so pixel[0] is board, not background:
            // the count saturated at the same value (597330) in both frames
            // while the rings were plainly drawn. Identical nonBackground is
            // no evidence either way. The diff below is, and it is localized
            // to the highlighted spaces, which is what "the rings are drawn
            // where the markers say" means in pixels.
            var diff = Diff(beforePixels, afterPixels, DiffTolerance);
            log.AppendLine($"diff: changedPixels={diff.changed} "
                           + $"of {beforePixels.Length} "
                           + $"({diff.Fraction * 100.0:F3}% tol={DiffTolerance}) "
                           + $"maxChannelDelta={diff.maxDelta}");
            log.AppendLine($"diff bbox: x=[{diff.minX}..{diff.maxX}] "
                           + $"y=[{diff.minY}..{diff.maxY}] "
                           + $"w={diff.Width} h={diff.Height}");
            log.AppendLine($"distinctColours: {beforeStats.distinct} -> {afterStats.distinct} "
                           + $"(delta={afterStats.distinct - beforeStats.distinct})");

            // The honest verdict: with a real device the highlighted frame must
            // differ from the unselected one, which is what "the rings are
            // actually drawn" means in pixels.
            bool haveDevice =
                SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            log.AppendLine($"haveGraphicsDevice={haveDevice}");
            if (haveDevice)
            {
                log.AppendLine($"highlightsChangedTheFrame={diff.changed > 0}");
            }
            else
            {
                log.AppendLine("VERDICT=unverified-visuals (null graphics device; "
                               + "run without -nographics for real pixels)");
            }

            log.AppendLine("mouse_hud_at_capture:");
            log.AppendLine(demo.BuildStatusText());

            string statsPath = Path.Combine(dir, "mouse-overlay-capture-stats.txt");
            File.WriteAllText(statsPath, log.ToString());
            Debug.Log("[MouseOverlayCapture]\n" + log);

            Assert.IsTrue(File.Exists(statsPath), "capture statistics are always recorded");
            if (haveDevice)
            {
                Assert.Greater(afterStats.distinct, 1,
                    "a real graphics device must produce a non-blank frame");

                // Primary proof: new pixels were rendered by the selection.
                Assert.Greater(diff.changed, MinChangedPixels,
                    $"selecting a card must render new highlight pixels; only "
                    + $"{diff.changed} of {beforePixels.Length} pixels changed "
                    + $"beyond tolerance {DiffTolerance}");

                // Guard the other direction: a full-frame change (camera moved,
                // scene reloaded, exposure shift) would also raise the count
                // without proving anything about highlight rings. Real rings
                // over three spaces touch a small minority of the frame.
                Assert.Less(diff.Fraction, MaxChangedFraction,
                    $"the change must be localized highlights, not a whole-frame "
                    + $"difference ({diff.Fraction * 100.0:F3}% of pixels changed)");

                // Corroborating proof: the rings introduce colours the
                // unselected frame did not contain.
                Assert.Greater(afterStats.distinct, beforeStats.distinct,
                    "highlight rings must add distinct colours to the frame");
            }
#endif
        }

        private static Vector2 ScreenPointOrZero(LedgeMouseDemo demo, LedgePosition pos) =>
            demo.TryGetScreenPointFor(pos, out var sp) ? sp : Vector2.zero;

        private static void AttachCanvasToCamera(Canvas canvas, Camera cam)
        {
            if (canvas == null) return;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 1f;
        }

        private static Texture2D Capture(Camera cam)
        {
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                rt.Release();
                Object.Destroy(rt);
            }
            return tex;
        }

        private readonly struct ImageStats
        {
            public readonly int distinct;
            public readonly double stdDev;
            public readonly int nonBackground;
            public ImageStats(int distinct, double stdDev, int nonBackground)
            {
                this.distinct = distinct;
                this.stdDev = stdDev;
                this.nonBackground = nonBackground;
            }
        }

        /// Result of a per-pixel comparison of two same-size frames: how many
        /// pixels changed beyond tolerance, the largest single-channel delta,
        /// and the bounding box of the change so "localized" is checkable
        /// rather than asserted.
        private readonly struct DiffStats
        {
            public readonly int changed;
            public readonly int total;
            public readonly int maxDelta;
            public readonly int minX, minY, maxX, maxY;

            public DiffStats(int changed, int total, int maxDelta,
                             int minX, int minY, int maxX, int maxY)
            {
                this.changed = changed;
                this.total = total;
                this.maxDelta = maxDelta;
                this.minX = minX;
                this.minY = minY;
                this.maxX = maxX;
                this.maxY = maxY;
            }

            public double Fraction => total > 0 ? (double)changed / total : 0.0;
            public int Width => maxX >= minX ? maxX - minX + 1 : 0;
            public int Height => maxY >= minY ? maxY - minY + 1 : 0;
        }

        /// Counts pixels whose R, G or B moved by more than `tolerance`
        /// between the two frames. This is the metric that proves the
        /// highlight rings actually rasterized: a frame with no new geometry
        /// returns 0 regardless of how the board fills the viewport.
        private static DiffStats Diff(Color32[] a, Color32[] b, int tolerance)
        {
            Assert.AreEqual(a.Length, b.Length, "the two captures must be the same size");
            int changed = 0, maxDelta = 0;
            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
            for (int i = 0; i < a.Length; i++)
            {
                int dr = Mathf.Abs(a[i].r - b[i].r);
                int dg = Mathf.Abs(a[i].g - b[i].g);
                int db = Mathf.Abs(a[i].b - b[i].b);
                int d = Mathf.Max(dr, Mathf.Max(dg, db));
                if (d > maxDelta) maxDelta = d;
                if (d <= tolerance) continue;

                changed++;
                int x = i % W;
                int y = i / W;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
            if (maxX < 0) { minX = 0; minY = 0; }
            return new DiffStats(changed, a.Length, maxDelta, minX, minY, maxX, maxY);
        }

        /// Blank-check: a uniform frame has one distinct colour and zero luma
        /// variance, so these numbers are what make "not blank" checkable
        /// rather than asserted.
        private static ImageStats Analyze(Texture2D tex)
        {
            var pixels = tex.GetPixels32();
            var seen = new HashSet<uint>();
            double sum = 0, sumSq = 0;
            int nonBackground = 0;
            uint first = pixels.Length > 0 ? Pack(pixels[0]) : 0u;
            for (int i = 0; i < pixels.Length; i++)
            {
                uint p = Pack(pixels[i]);
                if (seen.Count < 4096) seen.Add(p);
                double luma =
                    (0.299 * pixels[i].r + 0.587 * pixels[i].g + 0.114 * pixels[i].b) / 255.0;
                sum += luma;
                sumSq += luma * luma;
                if (p != first) nonBackground++;
            }
            int n = Mathf.Max(1, pixels.Length);
            double mean = sum / n;
            double variance = Mathf.Max(0f, (float)(sumSq / n - mean * mean));
            return new ImageStats(seen.Count, Mathf.Sqrt((float)variance), nonBackground);
        }

        private static uint Pack(Color32 c) =>
            (uint)((c.r << 24) | (c.g << 16) | (c.b << 8) | c.a);

        private static string VerifyDirectory() =>
            Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "..", ".verify", "20261209"));
    }
}
