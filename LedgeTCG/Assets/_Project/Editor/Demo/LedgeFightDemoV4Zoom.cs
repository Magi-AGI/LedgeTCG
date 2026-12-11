using System;
using System.Collections.Generic;
using System.IO;
using Magi.LedgeTCG.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Magi.LedgeTCG.EditorTools.Demo
{
    /// LEGIBILITY EVIDENCE ONLY — a close-up of the seated cards.
    ///
    /// WHY THIS EXISTS. The v4 playtest framing (fov 40, pitch 65, 1280x720)
    /// puts a card at roughly 45x45 screen pixels, which leaves the card's
    /// NAME text about 4-5 pixels tall. That is enough to see THAT a label is
    /// there, but not enough for a human — or a vision model — to read the
    /// glyphs and judge whether the mirror fix actually landed. Checking the
    /// rotation math instead would just be re-asserting the thing under test.
    ///
    /// So this renders the SAME scene, the SAME card GameObjects and the SAME
    /// materials from a camera pulled in close. Nothing about the cards is
    /// modified — only the observer moves — so a glyph that reads correctly
    /// here reads correctly in the playtest build, just smaller.
    ///
    /// NO FLIP, exactly as LedgeFightDemoV4Shots: ReadPixels -> EncodeToPNG.
    /// A mirrored glyph in this PNG is a real mirrored glyph on screen.
    public static class LedgeFightDemoV4Zoom
    {
        private const string Tag = "[LedgeV4Zoom]";
        private const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";
        private const int Width = 1280;
        private const int Height = 720;

        public static void CaptureZoom()
        {
            try
            {
                if (SystemInfo.graphicsDeviceType
                    == UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    Debug.LogError($"{Tag} SKIP no graphics device (-nographics?)");
                    EditorApplication.Exit(4);
                    return;
                }

                string outDir = ResolveOutDir();
                Directory.CreateDirectory(outDir);

                var scene = EditorSceneManager.OpenScene(MatchScenePath, OpenSceneMode.Single);
                var roots = scene.GetRootGameObjects();
                var controller = FindIn<LedgeMatchController>(roots);
                var cam = FindIn<Camera>(roots);
                if (controller == null || cam == null)
                {
                    Debug.LogError($"{Tag} controller/cam missing");
                    EditorApplication.Exit(2);
                    return;
                }

                var demo = controller.GetComponent<LedgeFightDemo>();
                var mouse = controller.GetComponent<LedgeMouseDemo>();
                if (demo != null) demo.EditorBootstrapForCapture();
                if (mouse != null) mouse.EditorBootstrapForCapture(cam);
                controller.Initialize();

                // Find the attacker's world position through the production
                // view, so the zoom frames the real seated card.
                var view = controller.GetComponentInChildren<LedgeCardView>(true);
                if (view == null)
                {
                    Debug.LogError($"{Tag} no LedgeCardView in scene");
                    EditorApplication.Exit(2);
                    return;
                }

                var views = controller.GetComponentsInChildren<LedgeCardView>(true);
                Debug.Log($"{Tag} cardViews={views.Length}");

                // Frame each ACTUAL card transform, not the centroid of three
                // scattered cards — that centroid lands on empty board.
                int idx = 0;
                foreach (var v in views)
                {
                    var p = v.transform.position;
                    Debug.Log($"{Tag} card[{idx}] '{v.name}' pos={p:F3}");
                    // Straight overhead, close: same flat card, many more pixels.
                    cam.transform.position = p + new Vector3(0f, 1.1f, -0.30f);
                    cam.transform.rotation = Quaternion.Euler(75f, 0f, 0f);
                    cam.fieldOfView = 40f;
                    Shot(cam, outDir, $"v4-zoom-card{idx}");
                    idx++;
                }

                Debug.Log($"{Tag} RESULT ok dir={outDir}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"{Tag} EXCEPTION {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                EditorApplication.Exit(3);
            }
        }

        private static void Shot(Camera cam, string outDir, string name)
        {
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
                tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                tex.Apply();
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
            }

            string path = Path.Combine(outDir, name + ".png");
            File.WriteAllBytes(path, ImageConversion.EncodeToPNG(tex));
            Debug.Log($"{Tag} wrote {path}");

            UnityEngine.Object.DestroyImmediate(tex);
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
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
                if (string.Equals(args[i], "-ledgeShotOut", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(args[i + 1]))
                    return Path.GetFullPath(args[i + 1].Trim().Trim('"')).Replace('\\', '/');
            return "E:/GitHub/Magi-AGI/LedgeTCG/Artifacts/v4-shots";
        }
    }
}
