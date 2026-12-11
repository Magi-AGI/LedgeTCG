using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Magi.LedgeTCG.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Magi.LedgeTCG.EditorTools.Demo
{
    /// v4 visual evidence: three real offscreen frames of the Match scene at
    /// 1280x720, written as PNGs for human inspection.
    ///
    /// WHY A SECOND CAPTURE ENTRY POINT. LedgeFightDemoRenderProof renders ONE
    /// frame of the authored scene and judges it statistically (not magenta,
    /// not blank). The v4 changes are claims about what a PLAYER SEES in
    /// specific interaction states — idle, a card selected with Fight targets
    /// shown, and the worst-case post-action/menu-armed state — so the
    /// evidence has to be one frame per state, with the HUD present, not a
    /// single generic shot.
    ///
    /// NO WINDOW IS EVER OPENED. The camera renders into a RenderTexture and
    /// the pixels are read back; this runs in `-batchmode` WITHOUT
    /// `-nographics` (a real graphics device headlessly).
    ///
    /// NO FLIP IS APPLIED ANYWHERE. ReadPixels -> EncodeToPNG, exactly as
    /// LedgeFightDemoRenderProof does it. That matters for the mirror fix: if
    /// the capture path flipped anything it could manufacture OR mask the very
    /// defect under test, so the path is left bit-for-bit faithful and a
    /// mirrored glyph in a PNG is a real mirrored glyph on screen.
    ///
    /// CAVEAT, carried deliberately. A ScreenSpaceOverlay canvas does not
    /// appear in an offscreen camera render, so each HUD canvas is temporarily
    /// re-parented to ScreenSpaceCamera for the shot (the same trick the
    /// PlayMode capture tests use) and restored afterwards. The geometry is
    /// identical at the reference resolution, but this is a FAITHFUL-OR-WORSE
    /// representation of overlay coverage rather than a literal player frame.
    /// The shipped player uses ScreenSpaceOverlay.
    ///
    /// Invoke from a batchmode editor WITHOUT -nographics:
    ///   Unity.exe -batchmode -projectPath &lt;proj&gt; \
    ///     -executeMethod Magi.LedgeTCG.EditorTools.Demo.LedgeFightDemoV4Shots.CaptureAll \
    ///     [-ledgeShotOut &lt;dir&gt;]
    ///
    /// Never saves the scene or dirties an asset.
    ///
    /// Exit codes: 0 all three frames written and non-blank; 2 scene/camera
    /// missing; 3 unhandled exception; 4 no graphics device (-nographics);
    /// 5 a frame was blank or error-shader magenta.
    public static class LedgeFightDemoV4Shots
    {
        private const string Tag = "[LedgeV4Shots]";
        public const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";
        public const string OutArg = "-ledgeShotOut";
        public const string DefaultOutDir =
            "E:/GitHub/Magi-AGI/LedgeTCG/Builds/logs/v4-shots";

        private const int Width = 1280;
        private const int Height = 720;
        private const float MaxMagentaFraction = 0.01f;
        private const int MinDistinctColors = 64;

        public static void CaptureAll()
        {
            try
            {
                if (SystemInfo.graphicsDeviceType
                    == UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    Debug.LogError($"{Tag} SKIP no graphics device (ran with -nographics?); "
                                   + "colour and legibility CANNOT be verified this way.");
                    EditorApplication.Exit(4);
                    return;
                }
                Debug.Log($"{Tag} graphicsDevice={SystemInfo.graphicsDeviceType} "
                          + $"{SystemInfo.graphicsDeviceName}");

                string outDir = ResolveOutDir();
                Directory.CreateDirectory(outDir);

                var scene = EditorSceneManager.OpenScene(MatchScenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                {
                    Debug.LogError($"{Tag} Could not open {MatchScenePath}");
                    EditorApplication.Exit(2);
                    return;
                }

                var roots = scene.GetRootGameObjects();
                var controller = FindIn<LedgeMatchController>(roots);
                var cam = FindIn<Camera>(roots);
                if (controller == null || cam == null)
                {
                    Debug.LogError($"{Tag} controller={controller != null} cam={cam != null}");
                    EditorApplication.Exit(2);
                    return;
                }

                var demo = controller.GetComponent<LedgeFightDemo>();
                var mouse = controller.GetComponent<LedgeMouseDemo>();

                // Edit mode ran no Awake and no Start, so replay both demo
                // lifecycles through their explicit capture seams BEFORE
                // touching Initialize. Order is load-bearing: the demo's Awake
                // body assigns controller.Scenario, and Initialize is one-shot
                // (`if (state != null) return;`), so initializing first would
                // permanently lock in the default board — no attacker, no
                // targets, and states 2-4 collapsing to idle.
                if (demo != null) demo.EditorBootstrapForCapture();
                // Injects the very camera this capture renders from, so the
                // production picking path resolves real screen points instead
                // of failing against a null camera.
                if (mouse != null) mouse.EditorBootstrapForCapture(cam);
                controller.Initialize(); // no-op if a seam already built state

                Debug.Log($"{Tag} demo={demo != null} mouse={mouse != null} "
                          + $"zones={controller.State.Zones.Count}");
                if (demo != null)
                    Debug.Log($"{Tag} demoReady={demo.DemoReady} "
                              + $"unavailable='{demo.UnavailableReason}'");
                if (mouse != null)
                {
                    string camName = mouse.BoardCamera != null ? mouse.BoardCamera.name : "NULL";
                    Debug.Log($"{Tag} mouseCam={camName}");
                }

                // Report the real, tooling-verified board size with the shots.
                int perZone = controller.State.Zones.Count > 0
                    ? controller.State.Zones[0].Grid.SpaceCount : 0;
                int totalSpaces = 0;
                foreach (var z in controller.State.Zones) totalSpaces += z.Grid.SpaceCount;
                Debug.Log($"{Tag} BOARD spacesPerZone={perZone} totalSpaces={totalSpaces} "
                          + $"cameraPos={cam.transform.position:F2} "
                          + $"euler={cam.transform.eulerAngles:F2} fov={cam.fieldOfView:F1}");

                var hudCanvases = BuildHuds(demo, mouse);

                var log = new StringBuilder();
                log.AppendLine($"spacesPerZone={perZone} totalSpaces={totalSpaces}");
                log.AppendLine($"camera pos={cam.transform.position:F3} "
                               + $"euler={cam.transform.eulerAngles:F3} fov={cam.fieldOfView:F2}");
                log.AppendLine($"cardSize={LedgeCardView.WidthUnits}x{LedgeCardView.HeightUnits}");

                bool allOk = true;

                // --- 1. idle / normal ---
                allOk &= Shot(cam, hudCanvases, outDir, "v4-01-normal-idle", log);

                // --- 2. selected: a source picked, Fight targets shown ---
                if (demo != null) demo.OpenOrRefreshTargets();
                if (mouse != null && demo != null)
                {
                    // Through the production click path, at the real screen
                    // point of the attacker's space, so the selection state is
                    // the one a player's click produces.
                    if (mouse.TryGetScreenPointFor(
                            LedgeFightDemo.AttackerPosition, out var sp))
                        mouse.HandleLeftClick(sp);
                    else
                        Debug.LogWarning($"{Tag} attacker space has no screen point");
                }
                RefreshHudText(demo, mouse);
                allOk &= Shot(cam, hudCanvases, outDir, "v4-02-selected-fight-targets", log);

                // --- 3. worst case: post-action AND menu-armed ---
                if (demo != null)
                {
                    // A real refused Fight: Enter with no highlight writes the
                    // multi-line refusal block, which is the HUD's bulkiest
                    // always-visible content.
                    demo.ConfirmHighlighted();
                }
                if (mouse != null)
                {
                    // Right-click the source's OWN space: the orientation
                    // ladder is the production case that yields 2+ options and
                    // therefore arms the context menu without mutating.
                    if (mouse.TryGetScreenPointFor(mouse.SelectedPosition, out var own))
                        mouse.HandleRightClick(own);
                }
                RefreshHudText(demo, mouse);
                Debug.Log($"{Tag} menuOpen={(mouse != null && mouse.IsMenuOpen)} "
                          + $"helpExpanded={(demo != null && demo.ShowHelp)}");
                allOk &= Shot(cam, hudCanvases, outDir, "v4-03-postaction-menu-armed", log);

                // --- 4. the same worst case with H expanded, to prove the
                //        toggle still fits its gutter and does not spill. ---
                if (demo != null) demo.ToggleHelp();
                RefreshHudText(demo, mouse);
                allOk &= Shot(cam, hudCanvases, outDir, "v4-04-help-expanded", log);
                if (demo != null) demo.ToggleHelp();

                RestoreHuds(hudCanvases);

                File.WriteAllText(Path.Combine(outDir, "v4-shots-stats.txt"), log.ToString());
                Debug.Log($"{Tag}\n{log}");
                Debug.Log($"{Tag} RESULT ok={allOk} dir={outDir}");
                EditorApplication.Exit(allOk ? 0 : 5);
            }
            catch (Exception ex)
            {
                Debug.LogError($"{Tag} EXCEPTION {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                EditorApplication.Exit(3);
            }
        }

        private static void RefreshHudText(LedgeFightDemo demo, LedgeMouseDemo mouse)
        {
            if (demo != null && demo.Hud != null) demo.Hud.Text = demo.BuildHudText();
            if (mouse != null && mouse.Hud != null) mouse.Hud.Text = mouse.BuildStatusText();
        }

        /// Builds the HUDs in edit mode (nothing called Start) and returns the
        /// canvases so they can be made visible to an offscreen camera.
        private static List<CanvasRestore> BuildHuds(LedgeFightDemo demo, LedgeMouseDemo mouse)
        {
            var list = new List<CanvasRestore>();
            if (demo != null)
            {
                var hud = demo.Hud ?? demo.gameObject.AddComponent<LedgeFightDemoHud>();
                hud.Build();
                hud.Text = demo.BuildHudText();
                list.Add(new CanvasRestore(hud.Canvas));
            }
            if (mouse != null)
            {
                var mh = mouse.Hud ?? mouse.gameObject.AddComponent<LedgeMouseHud>();
                mh.Build();
                mh.Text = mouse.BuildStatusText();
                list.Add(new CanvasRestore(mh.Canvas));
                if (mouse.Menu != null) list.Add(new CanvasRestore(mouse.Menu.Canvas));
            }
            return list;
        }

        private static void RestoreHuds(List<CanvasRestore> canvases)
        {
            foreach (var c in canvases) c.Restore();
        }

        /// A ScreenSpaceOverlay canvas is invisible to an offscreen camera
        /// render, so switch it to ScreenSpaceCamera for the shot and put it
        /// back afterwards. This is the documented caveat on this evidence.
        private readonly struct CanvasRestore
        {
            private readonly Canvas canvas;
            private readonly RenderMode mode;
            private readonly Camera worldCamera;

            public CanvasRestore(Canvas c)
            {
                canvas = c;
                mode = c != null ? c.renderMode : RenderMode.ScreenSpaceOverlay;
                worldCamera = c != null ? c.worldCamera : null;
            }

            public void AttachTo(Camera cam)
            {
                if (canvas == null) return;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 1f;
            }

            public void Restore()
            {
                if (canvas == null) return;
                canvas.renderMode = mode;
                canvas.worldCamera = worldCamera;
            }
        }

        private static bool Shot(
            Camera cam, List<CanvasRestore> canvases, string outDir, string name,
            StringBuilder log)
        {
            foreach (var c in canvases) c.AttachTo(cam);

            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 1
            };
            var tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                // No flip, no reversed row loop, no negative Rect — see the
                // type comment. The capture must not be able to lie about
                // mirroring.
                tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                tex.Apply();
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
            }

            var pixels = tex.GetPixels32();
            var distinct = new HashSet<int>();
            int magenta = 0;
            double sum = 0, sumSq = 0;
            foreach (var p in pixels)
            {
                distinct.Add((p.r << 16) | (p.g << 8) | p.b);
                if (p.r > 200 && p.b > 200 && p.g < 60) magenta++;
                double luma = 0.2126 * p.r + 0.7152 * p.g + 0.0722 * p.b;
                sum += luma;
                sumSq += luma * luma;
            }
            int n = Mathf.Max(1, pixels.Length);
            double mean = sum / n;
            double std = Math.Sqrt(Math.Max(0, sumSq / n - mean * mean));
            float magentaFraction = magenta / (float)n;

            string path = Path.Combine(outDir, name + ".png");
            File.WriteAllBytes(path, ImageConversion.EncodeToPNG(tex));

            bool ok = magentaFraction <= MaxMagentaFraction
                      && distinct.Count >= MinDistinctColors
                      && std > 2.0;
            log.AppendLine($"{name}: distinct={distinct.Count} lumaStdDev={std:F2} "
                           + $"magenta={magentaFraction * 100f:F3}% ok={ok} -> {path}");
            Debug.Log($"{Tag} {name} distinct={distinct.Count} std={std:F2} "
                      + $"magenta={magentaFraction * 100f:F3}% ok={ok}");

            UnityEngine.Object.DestroyImmediate(tex);
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            return ok;
        }

        private static T FindIn<T>(GameObject[] roots) where T : Component
        {
            foreach (var root in roots)
            {
                var hit = root.GetComponentInChildren<T>(true);
                if (hit != null) return hit;
            }
            return null;
        }

        private static string ResolveOutDir()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], OutArg, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(args[i + 1]))
                    return Path.GetFullPath(args[i + 1].Trim().Trim('"')).Replace('\\', '/');
            return DefaultOutDir;
        }
    }
}
