using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Magi.LedgeTCG.EditorTools.Demo
{
    /// Headless, idempotent hardening of the standalone Fight demo player.
    /// Two independent fixes, driven from one batchmode entry point.
    ///
    /// 1. Shader inclusion. LedgeShaderFallback asks for
    ///    "Universal Render Pipeline/Unlit" at runtime via Shader.Find. Nothing
    ///    in the project references that shader as an asset — no material, no
    ///    renderer — so the player build strips it and Shader.Find returns null
    ///    in the shipped game, not just under -nographics. Adding it to
    ///    Always Included Shaders gives the build an inclusion anchor. This is
    ///    done through SerializedObject on the real GraphicsSettings object
    ///    rather than by hand-editing the YAML, so Unity writes the correct
    ///    fileID/guid/type triple itself.
    ///
    /// 2. Camera framing. Re-derived for the v4 7x7 board.
    ///
    ///    The 3x3 board was 6.5 world units deep and fit a 60° FOV camera at
    ///    (1.5, 6, -2) pitched 60°. Two 7-row zones plus the gap are 13.70
    ///    units deep and 7.95 wide, so that framing cuts most of the board
    ///    off. Worse, the old camera x = 1.5 put the board under the
    ///    top-left HUD, which is the occlusion Lake reported.
    ///
    ///    v4 framing, solved against the real projection rather than guessed:
    ///      position (6.70, 16.50, -2.50), pitch 65° about X, FOV 40°
    ///    At 1280x720 that puts the whole board footprint (x ∈ [-0.60, 7.35],
    ///    z ∈ [-0.60, 13.10]) inside screen x ∈ [182, 681], y ∈ [30, 689] —
    ///    entirely LEFT of the HUD gutter, whose left edge is x = 856, giving
    ///    ~175px of clearance. The visible ground band is z ∈ [-1.06, 14.00],
    ///    so both zones and the board frame are in view with margin.
    ///
    ///    A narrower FOV (40° vs 60°) is what keeps cards legible: it trades
    ///    the empty table around the board for on-screen card size. A flat
    ///    0.78 x 0.80 card covers ~49x49 px on the near row and ~37x29 px on
    ///    the far row, versus the ~25px the old 60° framing would have given.
    ///
    /// Invoke from a batchmode editor:
    ///   Unity.exe -batchmode -projectPath &lt;proj&gt; -quit \
    ///     -executeMethod Magi.LedgeTCG.EditorTools.Demo.LedgeFightDemoHarden.ApplyHardening
    ///
    /// Exit codes: 0 both fixes applied or already in place; 2 at least one
    /// fix failed; 3 unhandled exception.
    public static class LedgeFightDemoHarden
    {
        private const string Tag = "[LedgeHarden]";
        public const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";
        public const string GraphicsSettingsPath = "ProjectSettings/GraphicsSettings.asset";
        public const string UnlitShaderName = "Universal Render Pipeline/Unlit";

        /// Camera pose that brings the whole two-zone 7x7 board into frame
        /// while leaving the right-hand HUD gutter clear of it.
        public const float CameraX = 6.70f;
        public const float CameraY = 16.50f;
        public const float CameraZ = -2.50f;
        /// Downward pitch about X, in degrees.
        public const float CameraPitch = 65f;
        /// Vertical field of view. Narrower than the old 60° on purpose —
        /// see the type comment: this is the card-legibility lever.
        public const float CameraFov = 40f;

        /// Board footprint for 7x7 zones at HexSize 0.6 and ZoneGap 0.5,
        /// including a one-hex margin. The framing budget is asserted against
        /// these by the EditMode framing test.
        public const float BoardMinX = -0.60f;
        public const float BoardMaxX = 7.35f;
        public const float BoardMinZ = -0.60f;
        public const float BoardMaxZ = 13.10f;

        public static void ApplyHardening()
        {
            try
            {
                // Run both; do not short-circuit so one failure still reports the other.
                bool shaderOk = EnsureUnlitShaderAlwaysIncluded();
                bool cameraOk = FixCameraFraming();

                Debug.Log($"{Tag} RESULT shader={shaderOk} camera={cameraOk}");
                EditorApplication.Exit(shaderOk && cameraOk ? 0 : 2);
            }
            catch (Exception ex)
            {
                Debug.LogError($"{Tag} EXCEPTION {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                EditorApplication.Exit(3);
            }
        }

        private static bool EnsureUnlitShaderAlwaysIncluded()
        {
            // In the editor this resolves even though it would not in a stripped player.
            var shader = Shader.Find(UnlitShaderName);
            if (shader == null)
            {
                Debug.LogError($"{Tag} Shader.Find('{UnlitShaderName}') returned null in the editor");
                return false;
            }

            UnityEngine.Object settingsObject = null;
            var assets = AssetDatabase.LoadAllAssetsAtPath(GraphicsSettingsPath);
            if (assets != null)
            {
                foreach (var asset in assets)
                {
                    if (asset != null)
                    {
                        settingsObject = asset;
                        break;
                    }
                }
            }

            if (settingsObject == null)
            {
                Debug.LogError($"{Tag} Could not load any object from {GraphicsSettingsPath}");
                return false;
            }

            var so = new SerializedObject(settingsObject);
            var list = so.FindProperty("m_AlwaysIncludedShaders");
            if (list == null || !list.isArray)
            {
                Debug.LogError($"{Tag} m_AlwaysIncludedShaders missing or not an array on {settingsObject.GetType().Name}");
                return false;
            }

            int before = list.arraySize;
            var present = new List<string>(before);
            for (int i = 0; i < before; i++)
            {
                var element = list.GetArrayElementAtIndex(i);
                var existing = element.objectReferenceValue;
                if (existing != null) present.Add(existing.name);
                if (existing == shader)
                {
                    Debug.Log($"{Tag} '{UnlitShaderName}' already present in always-included shaders ({before} entries)");
                    return true;
                }
            }

            list.InsertArrayElementAtIndex(before);
            var added = list.GetArrayElementAtIndex(before);
            added.objectReferenceValue = shader;
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();

            int after = list.arraySize;
            Debug.Log($"{Tag} always-included shaders: {before} -> {after}, added '{UnlitShaderName}' (existing: {string.Join(", ", present)})");
            return true;
        }

        private static bool FixCameraFraming()
        {
            var scene = EditorSceneManager.OpenScene(MatchScenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError($"{Tag} Could not open {MatchScenePath}");
                return false;
            }

            Camera cam = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                cam = root.GetComponentInChildren<Camera>(true);
                if (cam != null) break;
            }

            if (cam == null)
            {
                Debug.LogError($"{Tag} No Camera found in {MatchScenePath}");
                return false;
            }

            var t = cam.transform;
            var before = t.position;
            var beforeEuler = t.eulerAngles;
            var target = new Vector3(CameraX, CameraY, CameraZ);
            bool posOk = (before - target).sqrMagnitude < 1e-6f;
            bool rotOk = Mathf.Abs(Mathf.DeltaAngle(beforeEuler.x, CameraPitch)) < 0.01f
                         && Mathf.Abs(Mathf.DeltaAngle(beforeEuler.y, 0f)) < 0.01f
                         && Mathf.Abs(Mathf.DeltaAngle(beforeEuler.z, 0f)) < 0.01f;
            bool fovOk = Mathf.Abs(cam.fieldOfView - CameraFov) < 0.01f;
            if (posOk && rotOk && fovOk)
            {
                Debug.Log($"{Tag} camera already framed at {before:F3} "
                          + $"pitch={beforeEuler.x:F2} fov={cam.fieldOfView:F1}");
                return true;
            }

            // Position, pitch and FOV all move together: the v4 framing is one
            // solved pose for the 7x7 board, not a z nudge. Pitch stays pure
            // about X (no Y/Z) — a Y rotation would desync the mouse overlay,
            // which hard-sets marker rotation to identity.
            t.position = target;
            t.rotation = Quaternion.Euler(CameraPitch, 0f, 0f);
            cam.fieldOfView = CameraFov;
            Debug.Log($"{Tag} camera {before:F3} -> {t.position:F3}, "
                      + $"pitch {beforeEuler.x:F2} -> {CameraPitch:F2}, "
                      + $"fov {cam.fieldOfView:F1} (was re-set to {CameraFov:F1})");
            Debug.Log($"{Tag} camera euler={t.eulerAngles:F3} "
                      + $"board x[{BoardMinX},{BoardMaxX}] z[{BoardMinZ},{BoardMaxZ}]");

            EditorUtility.SetDirty(cam);
            EditorUtility.SetDirty(cam.transform);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, MatchScenePath))
            {
                Debug.LogError($"{Tag} Failed to save {MatchScenePath}");
                return false;
            }

            return true;
        }
    }
}
