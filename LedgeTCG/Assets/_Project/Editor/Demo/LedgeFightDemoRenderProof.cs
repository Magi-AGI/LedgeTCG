using System;
using System.Collections.Generic;
using System.IO;
using Magi.LedgeTCG.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Magi.LedgeTCG.EditorTools.Demo
{
    /// Headless, read-only proof that the Match scene's camera actually
    /// renders the board: the URP Unlit shader resolves, geometry is in frame,
    /// and the error/"missing shader" magenta is not what ends up on screen.
    ///
    /// The camera is rendered into an offscreen RenderTexture, read back, and
    /// the pixels analysed; the frame is also written to disk as a PNG so a
    /// human can eyeball it after a CI run.
    ///
    /// Invoke from a batchmode editor WITHOUT -nographics (that is the
    /// supported way to get a real graphics device headlessly; no player
    /// window is opened):
    ///   Unity.exe -batchmode -projectPath &lt;proj&gt; \
    ///     -executeMethod Magi.LedgeTCG.EditorTools.Demo.LedgeFightDemoRenderProof.RenderProof
    ///
    /// This method never saves the scene or dirties any asset.
    ///
    /// Exit codes: 0 frame rendered and looks sane; 2 scene or camera missing;
    /// 3 unhandled exception; 4 no graphics device (ran with -nographics?);
    /// 5 frame rendered but is empty or dominated by the error shader colour.
    public static class LedgeFightDemoRenderProof
    {
        private const string Tag = "[LedgeRenderProof]";
        public const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";
        public const string UnlitShaderName = "Universal Render Pipeline/Unlit";
        public const string OutputPngPath = "E:/GitHub/Magi-AGI/LedgeTCG/Builds/logs/frame-proof.png";

        private const int Width = 1280;
        private const int Height = 720;

        /// Pixels differing from the background corner by more than this in any channel count as drawn.
        private const int BackgroundTolerance = 12;
        /// Fail if more than this fraction of pixels is error-shader magenta.
        private const float MaxMagentaFraction = 0.01f;
        /// Fail if fewer than this fraction of pixels differ from the background.
        private const float MinNonBackgroundFraction = 0.005f;

        public static void RenderProof()
        {
            try
            {
                // 1. A real graphics device is required to render anything at all.
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    Debug.LogError($"{Tag} SKIP no graphics device (ran with -nographics?); cannot render.");
                    EditorApplication.Exit(4);
                    return;
                }
                Debug.Log($"{Tag} graphicsDevice={SystemInfo.graphicsDeviceType} {SystemInfo.graphicsDeviceName}");

                // 2. The shader under test.
                var unlit = Shader.Find(UnlitShaderName);
                Debug.Log($"{Tag} Shader.Find('{UnlitShaderName}') -> {(unlit == null ? "NULL" : "OK")}");

                // 3. Open the scene (read-only; never saved).
                var scene = EditorSceneManager.OpenScene(MatchScenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                {
                    Debug.LogError($"{Tag} Could not open {MatchScenePath}");
                    EditorApplication.Exit(2);
                    return;
                }

                var roots = scene.GetRootGameObjects();

                // 4. Build the board. Nothing has called Start in edit mode, so
                //    without this the camera would look at an empty board.
                LedgeMatchController controller = null;
                foreach (var root in roots)
                {
                    controller = root.GetComponentInChildren<LedgeMatchController>(true);
                    if (controller != null) break;
                }

                if (controller == null)
                {
                    Debug.LogWarning($"{Tag} No LedgeMatchController found in {MatchScenePath}; rendering the scene as authored.");
                }
                else
                {
                    try
                    {
                        controller.Initialize();
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"{Tag} controller.Initialize() threw {ex.GetType().Name}: {ex.Message}; rendering anyway.");
                    }
                    Debug.Log($"{Tag} controller children after Initialize: {controller.transform.childCount}");
                }

                // 5. Find the camera.
                Camera cam = null;
                foreach (var root in roots)
                {
                    cam = root.GetComponentInChildren<Camera>(true);
                    if (cam != null) break;
                }

                if (cam == null)
                {
                    Debug.LogError($"{Tag} No Camera found in {MatchScenePath}");
                    EditorApplication.Exit(2);
                    return;
                }
                Debug.Log($"{Tag} camera position={cam.transform.position:F3} fov={cam.fieldOfView:F1}");

                // 6. Render offscreen and read back.
                var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
                {
                    antiAliasing = 1
                };
                var prevTarget = cam.targetTexture;
                var prevActive = RenderTexture.active;
                var tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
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

                // 7. Analyse the pixels.
                var pixels = tex.GetPixels32();
                int total = pixels.Length;
                int magenta = 0;
                int nonBg = 0;
                var distinctColors = new HashSet<int>();
                var background = total > 0 ? pixels[0] : new Color32(0, 0, 0, 255);

                for (int i = 0; i < total; i++)
                {
                    var p = pixels[i];
                    if (p.r > 200 && p.b > 200 && p.g < 60) magenta++;
                    distinctColors.Add((p.r << 16) | (p.g << 8) | p.b);
                    if (Math.Abs(p.r - background.r) > BackgroundTolerance ||
                        Math.Abs(p.g - background.g) > BackgroundTolerance ||
                        Math.Abs(p.b - background.b) > BackgroundTolerance)
                    {
                        nonBg++;
                    }
                }

                int distinct = distinctColors.Count;
                float safeTotal = Mathf.Max(1, total);
                Debug.Log($"{Tag} pixels={total} distinctColors={distinct} " +
                          $"nonBackground={nonBg} ({100f * nonBg / safeTotal:F2}%) " +
                          $"magenta={magenta} ({100f * magenta / safeTotal:F2}%)");

                // 8. Write the PNG for human inspection.
                try
                {
                    var png = ImageConversion.EncodeToPNG(tex);
                    var dir = Path.GetDirectoryName(OutputPngPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllBytes(OutputPngPath, png);
                    Debug.Log($"{Tag} wrote {Path.GetFullPath(OutputPngPath)} ({png.Length} bytes)");
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"{Tag} failed to write PNG to {OutputPngPath}: {ex.GetType().Name}: {ex.Message}");
                }

                // 9. Clean up.
                UnityEngine.Object.DestroyImmediate(tex);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);

                // 10. Verdict.
                float magentaFraction = magenta / safeTotal;
                float nonBgFraction = nonBg / safeTotal;
                bool ok;
                string reason;
                if (magentaFraction > MaxMagentaFraction)
                {
                    ok = false;
                    reason = $"error-shader magenta covers {100f * magentaFraction:F2}% of frame";
                }
                else if (distinct <= 1 || nonBgFraction < MinNonBackgroundFraction)
                {
                    ok = false;
                    reason = $"nothing drawn (distinctColors={distinct}, nonBackground={100f * nonBgFraction:F2}%)";
                }
                else
                {
                    ok = true;
                    reason = "geometry in frame, no error shader";
                }

                Debug.Log($"{Tag} RESULT ok={(ok ? "true" : "false")} reason={reason}");
                EditorApplication.Exit(ok ? 0 : 5);
            }
            catch (Exception ex)
            {
                Debug.LogError($"{Tag} EXCEPTION {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                EditorApplication.Exit(3);
            }
        }
    }
}
