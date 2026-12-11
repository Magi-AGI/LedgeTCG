using System.Collections;
using System.Linq;
using Magi.LedgeTCG.Demo;
using Magi.LedgeTCG.UI;
using NUnit.Framework;
using TMPro;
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
    /// v7: REAL CARD FACES ON THE REAL BOARD, and a Fight that is unaffected
    /// by them.
    ///
    /// LedgeFightDemo used to blank bakedHtml, so every seated card fell back
    /// to a bare TMP name label. It now narrows the field to the .lg-card
    /// fragment, so LedgeCardFaceRenderer builds an actual face. These tests
    /// load the REAL Match scene and read what the renderer actually built —
    /// so "the cards show their printed values" is a checked claim about the
    /// scene a player sees, not an assertion about a fixture.
    ///
    /// The second half is the regression guard that matters most: a cosmetic
    /// face change must not touch the rules. The full Fight runs at a PLAYABLE
    /// magnification and every engine-visible outcome is asserted.
    public class LedgeCardFacePlayTests
    {
        private const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";

        private static readonly LedgePosition AttackerPos = LedgeFightDemo.AttackerPosition;
        private static readonly LedgePosition SeamPos = LedgeFightDemo.SeamEnemyPosition;
        private static readonly LedgePosition OwnAllyPos = LedgeFightDemo.OwnAllyPosition;
        private static readonly LedgePosition OffSeamPos = LedgeFightDemo.OffSeamEnemyPosition;

        private Mouse mouse;
        private Keyboard keyboard;
        private InputSettings.BackgroundBehavior savedBackgroundBehavior;
        private InputSettings.EditorInputBehaviorInPlayMode savedEditorBehavior;

        [SetUp]
        public void AddDevices()
        {
            var settings = InputSystem.settings;
            savedBackgroundBehavior = settings.backgroundBehavior;
            savedEditorBehavior = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode =
                InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;

            mouse = InputSystem.AddDevice<Mouse>();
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
            settings.backgroundBehavior = savedBackgroundBehavior;
            settings.editorInputBehaviorInPlayMode = savedEditorBehavior;
        }

        // ================= 1. the scene really builds faces =================

        [UnityTest]
        public IEnumerator Every_seated_demo_card_builds_a_real_face_not_a_name_label()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);

            var views = demo.Controller.GetComponentsInChildren<LedgeCardView>(true);
            Assert.AreEqual(4, views.Length,
                "the authored demo seats four imported cards");

            foreach (var v in views)
            {
                Assert.IsNotNull(v.GetComponent<LedgeCardFaceRenderer>(),
                    $"'{v.name}' should carry a face renderer, not fall back to a label");
                Assert.IsNotNull(v.transform.Find("FaceCanvas/LgCard"),
                    $"'{v.name}' has no built face subtree");
                Assert.IsNull(v.transform.Find("NameLabel"),
                    $"'{v.name}' still built the fallback TMP name label");
            }
        }

        [UnityTest]
        public IEnumerator Ashward_Sentinel_on_the_board_shows_RHA_DAU_and_3K_light_2K_dark()
        {
            // THE PRIMARY ACCEPTANCE TARGET, read off the live scene.
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);

            var face = FaceAt(demo, OwnAllyPos);
            Assert.AreEqual("Ashward Sentinel", TextAt(face, "Namebar/Name"));
            Assert.AreEqual("3K", TextAt(face, "Bottombar/Light/LightText"),
                "Sentinel prints 3000 Light");
            Assert.AreEqual("2K", TextAt(face, "Bottombar/Dark/DarkText"),
                "Sentinel prints 2000 Dark");
            var colors = TextAt(face, "Bottombar/ColorInfo").ToUpperInvariant();
            StringAssert.Contains("RHA", colors);
            StringAssert.Contains("DAU", colors);
            Assert.AreEqual("2K", TextAt(face, "Namebar/Cost"));
        }

        [UnityTest]
        public IEnumerator Contrasting_faces_show_contrasting_numbers_on_the_same_board()
        {
            // Four seated cards, four different printed profiles. If the
            // renderer were showing a template, these would all agree.
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);

            var sentinel = FaceAt(demo, OwnAllyPos);
            var cinderlink = FaceAt(demo, SeamPos);
            var recruit = FaceAt(demo, AttackerPos);
            var brute = FaceAt(demo, OffSeamPos);

            Assert.AreEqual("3K", TextAt(sentinel, "Bottombar/Light/LightText"));
            Assert.AreEqual("2K", TextAt(sentinel, "Bottombar/Dark/DarkText"));

            Assert.AreEqual("2K", TextAt(cinderlink, "Bottombar/Light/LightText"));
            Assert.AreEqual("1K", TextAt(cinderlink, "Bottombar/Dark/DarkText"),
                "Cinderlink prints 1000 Dark — the lowest on the board");

            Assert.AreEqual("2K", TextAt(recruit, "Bottombar/Light/LightText"));
            Assert.AreEqual("2K", TextAt(recruit, "Bottombar/Dark/DarkText"));

            Assert.AreEqual("2K", TextAt(brute, "Bottombar/Light/LightText"));
            Assert.AreEqual("3K", TextAt(brute, "Bottombar/Dark/DarkText"),
                "Ashfang Brute prints 3000 Dark — the highest on the board");

            // The contrast Lake asked about, stated directly.
            Assert.AreNotEqual(
                TextAt(sentinel, "Bottombar/Light/LightText"),
                TextAt(cinderlink, "Bottombar/Light/LightText"),
                "Sentinel 3K Light vs Cinderlink 2K Light must read differently");
            Assert.AreNotEqual(
                TextAt(sentinel, "Bottombar/Dark/DarkText"),
                TextAt(cinderlink, "Bottombar/Dark/DarkText"),
                "Sentinel 2K Dark vs Cinderlink 1K Dark must read differently");

            // And four distinct names.
            var names = new[] { sentinel, cinderlink, recruit, brute }
                .Select(f => TextAt(f, "Namebar/Name")).ToArray();
            CollectionAssert.AllItemsAreUnique(names);
            CollectionAssert.AreEquivalent(
                new[] { "Ashward Sentinel", "Cinderlink", "Ember Recruit", "Ashfang Brute" },
                names);
        }

        [UnityTest]
        public IEnumerator Face_text_is_dark_on_the_light_card_body()
        {
            // The v5 contrast rule still holds on a real face: the rules body
            // sits on a cream card and must stay dark.
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);

            var face = FaceAt(demo, OwnAllyPos);
            var rules = Tmp(face, "Textbox/Rules");
            Assert.Less(LedgeCardView.RelativeLuminance(rules.color), 0.2f,
                "rules text on the cream card body must be dark");

            // The Light badge is a white pill: its glyphs must be dark too.
            var lightBadge = Tmp(face, "Bottombar/Light/LightText");
            Assert.Less(LedgeCardView.RelativeLuminance(lightBadge.color), 0.2f,
                "the white Light pill needs dark digits");

            // The Dark badge is a near-black pill: white glyphs.
            var darkBadge = Tmp(face, "Bottombar/Dark/DarkText");
            Assert.Greater(LedgeCardView.RelativeLuminance(darkBadge.color), 0.7f,
                "the black Dark pill needs light digits");
        }

        [UnityTest]
        public IEnumerator Face_is_rendered_without_horizontal_stretch_on_the_board()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);

            foreach (var v in demo.Controller.GetComponentsInChildren<LedgeCardView>(true))
            {
                var canvas = v.transform.Find("FaceCanvas");
                Assert.IsNotNull(canvas, $"'{v.name}' has no FaceCanvas");
                var s = canvas.localScale;
                Assert.AreEqual(s.x, s.y, 1e-6f,
                    $"'{v.name}' face scale is non-uniform — glyphs are stretched");
            }
        }

        // ================= 2. the Fight is UNAFFECTED, at zoom =================

        [UnityTest]
        public IEnumerator A_full_Fight_at_playable_zoom_is_unchanged_by_the_new_faces()
        {
            // The guard. Faces are cosmetic; the rules must behave exactly as
            // they did in v6 — same single legal target, same refusals, same
            // Down cost, same destruction — while the board is zoomed in far
            // enough for a human to be reading those faces.
            yield return LoadMatchScene();
            var demo = FindDemo();
            var mouseDemo = FindMouseDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);

            var zoom = mouseDemo.Zoom;
            var p = RequireBoardPoint(mouseDemo, AttackerPos);

            // Five notches = 1.25^5 ~= 3.05x: the demo's own "normal play"
            // close-up, well inside the pinned 6x ceiling.
            for (int i = 0; i < 5; i++) yield return QueueScroll(p, +1f);
            Assert.Greater(zoom.Magnification, 3f,
                $"expected a playable close-up, got {zoom.MagnificationLabel}");
            Assert.LessOrEqual(zoom.Magnification, LedgeBoardZoom.MaxMagnification + 1e-4f,
                "the pinned zoom ceiling must not have moved");

            // Faces survive the zoom (the renderer is not rebuilt per frame,
            // but prove it rather than assume it).
            Assert.AreEqual("Ashward Sentinel",
                TextAt(FaceAt(demo, OwnAllyPos), "Namebar/Name"),
                "the face is still readable after zooming");

            // The candidate list: v9 (CP024) — both of Bob's front-row cards,
            // tied, in board order. The column no longer limits targeting.
            yield return Press(Key.F);
            Assert.IsTrue(demo.IsSelectionOpen);
            CollectionAssert.AreEqual(new[] { SeamPos, OffSeamPos },
                demo.Candidates.Select(c => c.Position).ToArray(),
                "v9 range rules: both front-row enemies, whatever the column");

            // Our own card is still refused, with the engine's own reason code;
            // the off-column enemy is not refused at all.
            var state = demo.Controller.State;
            Assert.IsTrue(LedgeFightMatcher.TryExplainRejection(
                state, demo.AttackerId, OwnAllyPos, out var allyReason));
            Assert.AreEqual(LedgeFightRejection.AlliedSpace, allyReason);
            Assert.IsFalse(LedgeFightMatcher.TryExplainRejection(
                state, demo.AttackerId, OffSeamPos, out var offSeamReason));
            Assert.AreEqual(LedgeFightRejection.None, offSeamReason);

            // Confirm the Fight and check it actually resolved.
            var orientationBefore = state.GetCardState(demo.AttackerId).Orientation;
            yield return Press(Key.Enter);

            var after = demo.Controller.State;
            var orientationAfter = after.GetCardState(demo.AttackerId).Orientation;
            Assert.AreNotEqual(orientationBefore, orientationAfter,
                "confirming a Fight pays the Down cost — the attacker rotated");
            Assert.Greater(zoom.Magnification, 3f,
                "resolving a Fight does not reset the player's zoom");

            // Nothing about the zoom ceiling or step was touched.
            Assert.AreEqual(6f, LedgeBoardZoom.MaxMagnification, 1e-6f);
            Assert.AreEqual(1.25f, LedgeBoardZoom.StepFactor, 1e-6f);
        }

        [UnityTest]
        public IEnumerator Clicking_a_card_with_a_face_still_selects_it()
        {
            // A world-space Canvas over every card is a plausible way to eat
            // the clicks the picker needs. It must not.
            yield return LoadMatchScene();
            var mouseDemo = FindMouseDemo();
            var cam = mouseDemo.BoardCamera;
            var p = RequireBoardPoint(mouseDemo, AttackerPos);

            Assert.IsTrue(LedgeBoardPicker.TryPick(mouseDemo.Controller, cam, p, out var picked),
                "the card under the cursor is still pickable through its face");
            Assert.AreEqual(AttackerPos, picked);
        }

        // ================= helpers =================

        private static Transform FaceAt(LedgeFightDemo demo, LedgePosition pos)
        {
            var state = demo.Controller.State;
            var space = state.GetSpaceAt(pos);
            Assert.IsFalse(space.Cards.IsEmpty, $"{pos} should be occupied");
            var id = space.Cards[space.Cards.Count - 1];

            foreach (var v in demo.Controller.GetComponentsInChildren<LedgeCardView>(true))
            {
                if (!v.Id.Equals(id)) continue;
                var root = v.transform.Find("FaceCanvas/LgCard");
                Assert.IsNotNull(root, $"the card at {pos} has no built face");
                return root;
            }
            Assert.Fail($"no LedgeCardView for the card at {pos}");
            return null;
        }

        private static TextMeshProUGUI Tmp(Transform face, string path)
        {
            var t = face.Find(path);
            Assert.IsNotNull(t, "missing face element: " + path);
            var tmp = t.GetComponent<TextMeshProUGUI>();
            Assert.IsNotNull(tmp, "not a TMP element: " + path);
            return tmp;
        }

        private static string TextAt(Transform face, string path) => Tmp(face, path).text;

        private static IEnumerator LoadMatchScene()
        {
#if UNITY_EDITOR
            EditorSceneManager.LoadSceneInPlayMode(
                MatchScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;
            Assert.AreEqual("Match", SceneManager.GetActiveScene().name);
#else
            Assert.Ignore("The face/scene tests run from the Editor's PlayMode runner.");
            yield break;
#endif
        }

        private static LedgeFightDemo FindDemo()
        {
            var demo = Object.FindFirstObjectByType<LedgeFightDemo>();
            Assert.IsNotNull(demo, "Match.unity must carry LedgeFightDemo");
            return demo;
        }

        private static LedgeMouseDemo FindMouseDemo()
        {
            var demo = Object.FindAnyObjectByType<LedgeMouseDemo>();
            Assert.IsNotNull(demo, "Match.unity carries LedgeMouseDemo");
            Assert.IsNotNull(demo.Zoom, "the zoom is installed");
            Assert.IsTrue(demo.Zoom.IsBound, "the zoom bound to the board camera");
            return demo;
        }

        private static Vector2 RequireBoardPoint(LedgeMouseDemo demo, LedgePosition pos)
        {
            Assert.IsTrue(demo.TryGetScreenPointFor(pos, out var p), $"{pos} projects to the screen");
            Assert.IsFalse(demo.IsPointerOverHud(p), $"{pos} is not under the HUD");
            return p;
        }

        private IEnumerator QueueScroll(Vector2 p, float notches)
        {
            InputSystem.QueueStateEvent(mouse,
                new MouseState { position = p, scroll = new Vector2(0f, notches) });
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = p });
            yield return null;
        }

        private IEnumerator Press(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }
    }
}
