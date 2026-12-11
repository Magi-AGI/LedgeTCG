using Magi.LedgeTCG.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Magi.LedgeTCG.EditorTools.Demo
{
    /// Headless, idempotent wiring of the v3 MOUSE path into Match.unity.
    ///
    /// Adds LedgeMouseDemo beside the existing LedgeMatchController and
    /// LedgeFightDemo. Done in code, like LedgeFightDemoSceneSetup, so Unity
    /// assigns the script GUID itself rather than a hand-authored one that
    /// silently loses the component.
    ///
    /// Additive on purpose: LedgeFightDemo keeps its scenario, its card
    /// loading and its keyboard HUD, all of which the existing PlayMode suite
    /// proves. The mouse path is a second input route on the same object, not
    /// a replacement, so v2's F/Tab/Enter still works in the v3 build.
    ///
    ///   Unity.exe -batchmode -nographics -projectPath &lt;proj&gt; \
    ///     -executeMethod Magi.LedgeTCG.EditorTools.Demo.LedgeMouseDemoSceneSetup.AddMouseDemoToMatchScene
    public static class LedgeMouseDemoSceneSetup
    {
        private const string Tag = "[LedgeMouseSetup]";
        public const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";

        public static void AddMouseDemoToMatchScene()
        {
            try
            {
                var scene = EditorSceneManager.OpenScene(MatchScenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                {
                    Debug.LogError($"{Tag} could not open {MatchScenePath}");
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
                    Debug.LogError($"{Tag} no LedgeMatchController in the Match scene");
                    EditorApplication.Exit(3);
                    return;
                }

                // The mouse path needs the scenario the Fight demo seeds, so
                // refuse rather than ship a scene that boots an empty board.
                var fight = controller.GetComponent<LedgeFightDemo>();
                if (fight == null)
                {
                    Debug.LogError($"{Tag} LedgeFightDemo is missing — run "
                                   + "LedgeFightDemoSceneSetup.AddDemoToMatchScene first");
                    EditorApplication.Exit(4);
                    return;
                }
                fight.EnableDemo = true;
                fight.ShowHud = true;
                EditorUtility.SetDirty(fight);

                var mouse = controller.GetComponent<LedgeMouseDemo>();
                if (mouse == null)
                {
                    mouse = Undo.AddComponent<LedgeMouseDemo>(controller.gameObject);
                    Debug.Log($"{Tag} added LedgeMouseDemo to {controller.gameObject.name}");
                }
                else
                {
                    Debug.Log($"{Tag} LedgeMouseDemo already present; reusing it");
                }
                mouse.EnableMouse = true;
                mouse.ShowOverlay = true;
                EditorUtility.SetDirty(mouse);

                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene, MatchScenePath))
                {
                    Debug.LogError($"{Tag} SaveScene failed");
                    EditorApplication.Exit(5);
                    return;
                }
                AssetDatabase.SaveAssets();

                Debug.Log($"{Tag} RESULT fightDemo=ok mouseDemo=ok saved={MatchScenePath}");
                EditorApplication.Exit(0);
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"{Tag} EXCEPTION {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                EditorApplication.Exit(3);
            }
        }
    }
}
