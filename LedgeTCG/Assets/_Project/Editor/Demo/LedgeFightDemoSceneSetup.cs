using Magi.LedgeTCG.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Magi.LedgeTCG.EditorTools.Demo
{
    /// Headless, idempotent wiring of LedgeFightDemo into the Match scene.
    ///
    /// Done in code rather than by hand-editing Match.unity so Unity assigns
    /// the script GUID and fileID itself — a hand-authored GUID is the classic
    /// way to produce a scene that silently loses its component.
    ///
    /// Invoke from a batchmode editor:
    ///   Unity.exe -batchmode -projectPath &lt;proj&gt; -quit \
    ///     -executeMethod Magi.LedgeTCG.EditorTools.Demo.LedgeFightDemoSceneSetup.AddDemoToMatchScene
    public static class LedgeFightDemoSceneSetup
    {
        public const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";

        /// Adds LedgeFightDemo to the scene's LedgeMatchController GameObject
        /// and saves. Re-running is a no-op: the component is only added when
        /// it is not already there, and the scene is saved either way so the
        /// method is safe to call from a script that cannot check first.
        public static void AddDemoToMatchScene()
        {
            var scene = EditorSceneManager.OpenScene(MatchScenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError($"[FightDemoSetup] Could not open {MatchScenePath}");
                EditorApplication.Exit(2);
                return;
            }

            LedgeMatchController controller = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                controller = root.GetComponentInChildren<LedgeMatchController>(true);
                if (controller != null) break;
            }

            if (controller == null)
            {
                Debug.LogError("[FightDemoSetup] No LedgeMatchController in the Match scene");
                EditorApplication.Exit(3);
                return;
            }

            var demo = controller.GetComponent<LedgeFightDemo>();
            if (demo == null)
            {
                demo = Undo.AddComponent<LedgeFightDemo>(controller.gameObject);
                Debug.Log("[FightDemoSetup] Added LedgeFightDemo to "
                          + controller.gameObject.name);
            }
            else
            {
                Debug.Log("[FightDemoSetup] LedgeFightDemo already present; leaving it alone");
            }

            demo.EnableDemo = true;
            demo.ShowHud = true;
            EditorUtility.SetDirty(demo);

            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene, MatchScenePath);
            if (!saved)
            {
                Debug.LogError("[FightDemoSetup] SaveScene failed");
                EditorApplication.Exit(4);
                return;
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[FightDemoSetup] OK — saved " + MatchScenePath);
        }
    }
}
