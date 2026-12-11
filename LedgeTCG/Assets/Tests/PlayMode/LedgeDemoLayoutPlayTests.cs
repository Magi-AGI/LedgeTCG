using System.Collections;
using System.Collections.Generic;
using Magi.LedgeTCG.Demo;
using NUnit.Framework;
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
    /// v10 (CP025) — the real Match scene driven by real queued input: the
    /// reversible layout keys (0 normal, 1 equal retreat, 2 screened Brute,
    /// 3 selected card range 1 <-> 2), the faint threat band over every
    /// in-range space, the attack brackets, the preferred-outcome cue, and the
    /// card's own counters travelling with it.
    public class LedgeDemoLayoutPlayTests
    {
        private const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";
        private const int W = LedgeFightDemo.ZoneWidth;
        private static LedgePosition Alice(int col, int row) => new(0, row * W + col);
        private static LedgePosition Bob(int col, int row) => new(1, row * W + col);

        private Mouse mouse;
        private Keyboard keyboard;
        private InputSettings.BackgroundBehavior savedBackground;
        private InputSettings.EditorInputBehaviorInPlayMode savedEditor;

        [SetUp]
        public void AddDevices()
        {
            var settings = InputSystem.settings;
            savedBackground = settings.backgroundBehavior;
            savedEditor = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode =
                InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            mouse = InputSystem.AddDevice<Mouse>();
            mouse.MakeCurrent();
            keyboard = InputSystem.AddDevice<Keyboard>();
            keyboard.MakeCurrent();
        }

        [TearDown]
        public void RemoveDevices()
        {
            if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            var settings = InputSystem.settings;
            settings.backgroundBehavior = savedBackground;
            settings.editorInputBehaviorInPlayMode = savedEditor;
        }

        // ---------------- layouts ----------------

        [UnityTest]
        public IEnumerator Key_1_equal_retreat_everyone_one_row_back_still_fights_with_a_two_row_band()
        {
            yield return LoadMatchScene();
            var (fight, demo) = FindDemos();
            yield return Press(Key.Digit1);
            Assert.AreEqual(LedgeDemoLayout.EqualRetreat, fight.Layout);
            var state = demo.Controller.State;
            foreach (var p in new[] { Alice(3, 5), Alice(4, 5), Bob(3, 5), Bob(4, 5) })
                Assert.IsTrue(state.GetSpaceAt(p).IsOccupied, $"{p} seated one row back");

            yield return Click(PointOf(demo, Alice(4, 5)), MouseButton.Left);   // Ashward Sentinel
            Assert.IsTrue(demo.HasSelection, demo.StatusLine);
            CollectionAssert.AreEquivalent(new[] { Bob(3, 5), Bob(4, 5) },
                Positions(demo.Controller.GetFightTargets(demo.SelectedId)),
                "both relative fronts moved back with their cards: still in range of each other");
            foreach (var p in new[] { Bob(3, 5), Bob(4, 5) })
            {
                var m = FindMarker(demo, p);
                Assert.IsTrue(m.HasValue && m.Value.IsAttack, $"{p} bracketed");
            }
            Assert.AreEqual(2 * W, demo.Overlay.VisibleBandCount,
                "band = Bob's front line (row 5) plus the empty row ahead of it");
            CollectionAssert.AreEquivalent(demo.CurrentBand(), demo.Overlay.BandPositions);
        }

        [UnityTest]
        public IEnumerator Key_2_screened_Brute_range_1_reaches_only_the_Brute_and_key_3_range_2_reaches_Cinderlink()
        {
            yield return LoadMatchScene();
            var (fight, demo) = FindDemos();
            yield return Press(Key.Digit2);
            Assert.AreEqual(LedgeDemoLayout.ScreenedBrute, fight.Layout);
            var brute = Bob(4, 6);
            var cinder = Bob(3, 5);

            yield return Click(PointOf(demo, Alice(4, 6)), MouseButton.Left);   // Ashward Sentinel
            CollectionAssert.AreEqual(new[] { brute }, Positions(demo.Controller.GetFightTargets(demo.SelectedId)));
            Assert.IsFalse(FindMarker(demo, cinder).HasValue && FindMarker(demo, cinder).Value.IsAttack,
                "no bracket on the screened Cinderlink");
            Assert.AreEqual(W, demo.Overlay.VisibleBandCount, "range 1: just Bob's front line");

            yield return Hover(PointOf(demo, cinder));
            Assert.AreEqual(LedgeReasonKind.OutOfRange, demo.HoverReason.Kind, demo.HoverReason.Text);
            StringAssert.Contains("behind Bob's front line", demo.HoverReason.Text);
            StringAssert.Contains("Ashfang Brute in front of it", demo.HoverReason.Text);

            yield return Press(Key.Digit3);   // range 1 -> 2
            Assert.AreEqual(2, demo.Controller.State.GetCardState(demo.SelectedId).Range);
            CollectionAssert.AreEquivalent(new[] { brute, cinder },
                Positions(demo.Controller.GetFightTargets(demo.SelectedId)), "range 2 reaches one row deeper");
            var cm = FindMarker(demo, cinder);
            Assert.IsTrue(cm.HasValue && cm.Value.IsAttack, "Cinderlink is bracketed at range 2");
            Assert.AreEqual(2 * W, demo.Overlay.VisibleBandCount, "range 2: one more row of band");
            StringAssert.Contains("range 1 -> 2", demo.StatusLine);

            yield return Press(Key.Digit3);   // and back
            Assert.AreEqual(1, demo.Controller.State.GetCardState(demo.SelectedId).Range);
            Assert.AreEqual(W, demo.Overlay.VisibleBandCount);
        }

        [UnityTest]
        public IEnumerator Key_0_returns_to_the_normal_board_after_any_layout_and_fight()
        {
            yield return LoadMatchScene();
            var (fight, demo) = FindDemos();
            int version = demo.Controller.BoardVersion;
            yield return Press(Key.Digit2);
            yield return Click(PointOf(demo, Alice(4, 6)), MouseButton.Left);
            yield return Click(PointOf(demo, Bob(4, 6)), MouseButton.Right);   // a real Fight
            Assert.IsNotNull(demo.Controller.State.LastFight);

            yield return Press(Key.Digit0);
            var state = demo.Controller.State;
            Assert.AreEqual(LedgeDemoLayout.Normal, fight.Layout);
            Assert.Greater(demo.Controller.BoardVersion, version);
            Assert.IsNull(state.LastFight, "a fresh board");
            Assert.AreEqual(4, state.CardStates.Count);
            foreach (var p in new[] { LedgeFightDemo.AttackerPosition, LedgeFightDemo.OwnAllyPosition,
                         LedgeFightDemo.SeamEnemyPosition, LedgeFightDemo.OffSeamEnemyPosition })
            {
                Assert.IsTrue(state.TryGetTopCard(p, out var c), $"{p} reseated");
                Assert.IsTrue(c.Energy.IsEmpty);
                Assert.AreEqual(LedgeOrientation.FaceUpUpright, c.Orientation);
                Assert.AreEqual(1, c.Range);
            }
            Assert.IsFalse(demo.HasSelection, "the selection was dropped with the old board");
            Assert.IsTrue(fight.DemoReady, fight.UnavailableReason);
        }

        // ---------------- outcome cue, counters ----------------

        [UnityTest]
        public IEnumerator The_outcome_cue_ranks_Cinderlink_first_and_the_counters_ride_on_the_card()
        {
            yield return LoadMatchScene();
            var (_, demo) = FindDemos();
            var state = demo.Controller.State;
            var sentinelPos = LedgeFightDemo.OwnAllyPosition;
            var cinder = LedgeFightDemo.SeamEnemyPosition;
            var brute = LedgeFightDemo.OffSeamEnemyPosition;

            yield return Click(PointOf(demo, sentinelPos), MouseButton.Left);
            var sentinel = demo.SelectedId;
            var cm = FindMarker(demo, cinder).Value;
            var bm = FindMarker(demo, brute).Value;
            Assert.AreEqual(1, cm.PreferencePlace);
            StringAssert.Contains("you survive, it's destroyed", cm.Label);
            Assert.AreEqual(2, bm.PreferencePlace);
            StringAssert.Contains("both destroyed", bm.Label);
            Assert.IsTrue(bm.IsAttack, "the losing fight is still bracketed and legal");
            Assert.AreEqual(W, demo.Overlay.VisibleBandCount);
            Assert.IsFalse(demo.Overlay.TryFindOcclusion(demo.Controller, out var detail), detail);

            yield return Click(PointOf(demo, cinder), MouseButton.Right);
            Assert.IsFalse(state.GetSpaceAt(cinder).IsOccupied, demo.StatusLine);
            StringAssert.Contains("Result:", demo.StatusLine);
            Assert.AreEqual(1, state.GetCardState(sentinel).Energy.DarkCount);

            Assert.IsTrue(demo.Controller.TryGetCardView(sentinel, out var view));
            Assert.IsTrue(view.Counters.IsShowing);
            Assert.AreEqual(1, view.Counters.DarkDiscs);
            Assert.AreSame(Magi.LedgeBoardGame.Board.LedgeSpriteFactory.Counter, view.Counters.ActiveDiscs[0].sprite);

            // The damaged Sentinel steps sideways; its counter goes with it.
            var to = Alice(5, 6);
            yield return Click(PointOf(demo, to), MouseButton.Right);
            Assert.AreEqual(to, state.GetCardState(sentinel).Position, demo.StatusLine);
            Assert.AreEqual(1, state.DarkCountAt(to));
            Assert.AreEqual(0, state.DarkCountAt(sentinelPos), "nothing left on the old hex");
            float t = 0f;
            Assert.IsTrue(demo.Controller.TryGetSpaceWorldPosition(to, out var target));
            while (t < 3f && Vector2.Distance(new Vector2(view.transform.position.x, view.transform.position.z),
                       new Vector2(target.x, target.z)) > 0.01f)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.AreEqual(1, view.Counters.DarkDiscs, "the same card view still draws the counter");
            Assert.AreSame(view.transform, view.Counters.transform.parent);
            Assert.Less(Vector2.Distance(new Vector2(view.transform.position.x, view.transform.position.z),
                new Vector2(target.x, target.z)), 0.02f, "the card (and its counters) arrived");
        }

        [UnityTest]
        public IEnumerator A_mutual_destruction_removes_both_cards_and_the_HUD_says_so()
        {
            yield return LoadMatchScene();
            var (fight, demo) = FindDemos();
            var state = demo.Controller.State;
            yield return Click(PointOf(demo, LedgeFightDemo.AttackerPosition), MouseButton.Left);   // Ember
            var ember = demo.SelectedId;
            yield return Click(PointOf(demo, LedgeFightDemo.OffSeamEnemyPosition), MouseButton.Right);   // Brute
            Assert.IsFalse(state.CardStates.ContainsKey(ember), "Ashfang Brute's 3 counters meet Ember's Light 2000");
            Assert.IsFalse(state.GetSpaceAt(LedgeFightDemo.OffSeamEnemyPosition).IsOccupied);
            StringAssert.Contains("DESTROYED", demo.StatusLine);
            yield return null;
            StringAssert.Contains("DESTROYED", fight.HudText, "the keyboard HUD survives its attacker's destruction");
        }

        // ---------------- helpers ----------------

        private static IEnumerator LoadMatchScene()
        {
#if UNITY_EDITOR
            EditorSceneManager.LoadSceneInPlayMode(MatchScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;
            Assert.AreEqual("Match", SceneManager.GetActiveScene().name);
#else
            Assert.Ignore("Runs from the Editor's PlayMode runner.");
            yield break;
#endif
        }

        private static (LedgeFightDemo, LedgeMouseDemo) FindDemos()
        {
            var fight = Object.FindAnyObjectByType<LedgeFightDemo>();
            var demo = Object.FindAnyObjectByType<LedgeMouseDemo>();
            Assert.IsNotNull(fight);
            Assert.IsNotNull(demo);
            Assert.IsTrue(fight.DemoReady, fight.UnavailableReason);
            return (fight, demo);
        }

        private static List<LedgePosition> Positions(IReadOnlyList<LedgeFightCandidate> candidates)
        {
            var list = new List<LedgePosition>();
            foreach (var c in candidates) list.Add(c.Position);
            return list;
        }

        private static LedgeBoardMarker? FindMarker(LedgeMouseDemo demo, LedgePosition pos)
        {
            foreach (var m in demo.Markers)
                if (m.Position == pos) return m;
            return null;
        }

        private static Vector2 PointOf(LedgeMouseDemo demo, LedgePosition pos)
        {
            Assert.IsTrue(demo.Controller.TryGetSpaceWorldPosition(pos, out var w), $"{pos} has a world position");
            var sp = demo.BoardCamera.WorldToScreenPoint(w);
            var p = new Vector2(sp.x, sp.y);
            Assert.IsTrue(LedgeBoardPicker.TryPick(demo.Controller, demo.BoardCamera, p, out var picked)
                          && picked == pos, $"{p} must pick {pos}");
            return p;
        }

        private IEnumerator Press(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            yield return null;
        }

        private IEnumerator Hover(Vector2 p)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = p });
            yield return null;
            yield return null;
        }

        private IEnumerator Click(Vector2 p, MouseButton button)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = p }.WithButton(button, true));
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = p });
            yield return null;
        }
    }
}
